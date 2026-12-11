namespace Laters.ServerProcessing;

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Configuration;
using Data;
using Infrastructure;
using Laters.Infrastructure.Telemetry;
using Models;
using Triggers;

/// <summary>
/// Leader election is where we signal the leader
/// </summary>
public class LeaderElectionService : INotifyPropertyChanged, IAsyncDisposable, IDisposable
{
    readonly LeaderContext _leaderContext;
    readonly LatersConfiguration _configuration;
    readonly IServiceProvider _scope;
    readonly ILogger<LeaderElectionService> _logger;
    
    ContinuousLambda _heartbeat;
    ContinuousLambda _electServer;
    
    const string _electedLeaderName = "leader";

    /// <summary>the node is stopping on purpose and gives its lease up (see <see cref="CleanUp"/>)</summary>
    volatile bool _steppingDown;

    public LeaderElectionService(
        LeaderContext leaderContext,
        LatersConfiguration configuration,
        IServiceProvider scope, 
        ILogger<LeaderElectionService> logger)
    {
        _leaderContext = leaderContext;
        _configuration = configuration;
        _scope = scope;
        _logger = logger;

        _leaderContext.LeaseTimeToLive = TimeSpan.FromSeconds(configuration.LeaderTimeToLiveInSeconds);
        //(settings which cannot work are refused when the application starts: LatersConfiguration.ValidateLeader)

        var timeTrigger = new TimeTrigger(TimeSpan.FromSeconds(configuration.CheckLeaderInSeconds));
        
        //a check which fails is tried again at the next check (not after a back off: the lease must be renewed as soon as the
        //storage is back), its failures are logged as those of every other loop (the first with its exception, then a line a minute)
        var check = TimeSpan.FromSeconds(configuration.CheckLeaderInSeconds);
        _electServer = new ContinuousLambda(nameof(ElectLeader), async () => await ElectLeader(), timeTrigger, logger: _logger,
            errorDelay: check, maxErrorDelay: check, summaryInterval: configuration.FailureSummaryInterval);
    }
    
    /// <summary>
    /// if this running service/application instance is the leader
    /// </summary>
    public bool IsLeader { get; set; } = false;


    public void Initialize(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Initialize the Election component");
        _steppingDown = false; //(the node was stopped and is started again)
        _electServer.Start(cancellationToken);
    }

    public async Task CleanUp(CancellationToken cancellationToken = default)
    {
        try
        {
            _logger.LogInformation("CleanUp the Election component");

            //stop electing (a check which is running must not take the lease again after we gave it up)
            await _electServer.StopAsync(cancellationToken);
            _leaderContext.Leader = null;
            _steppingDown = true; //(a deploy is not a lost lease: it is logged as what it is)
            SetIsLeader();

            using var workingScope = _scope.CreateScope();
            var session = workingScope.ServiceProvider.GetRequiredService<ISession>();

            //check leader
            var leader = await session.GetById<Leader>(_electedLeaderName);
            var isCurrentLeader = leader is not null && _leaderContext.IsThisServer(leader);
            if (isCurrentLeader)
            {
                session.Delete<Leader>(_electedLeaderName);
            }

            await session.SaveChanges();
        }
        catch (Exception e)
        {
            //the ioc container may be disposed already.
        }
        
    }

    /// <summary>
    /// see if we need to promote this instance to leader, and confirm the lease when it is the leader
    /// </summary>
    /// <remarks>
    /// the first one to succeed will become the leader. The leader writes its lease on every check, and may act as the leader
    /// only while the last write which worked is recent (see <see cref="LeaderContext.IsLeader"/>): when the storage cannot
    /// be reached it stops being the leader by itself, before another instance can take the lease. Once it can reach the
    /// storage again it is elected as any other instance (it renews its own lease if nobody else took it).
    /// </remarks>
    protected virtual async Task ElectLeader()
    {
        try
        {
            using var _ = _logger.BeginScope(new Dictionary<string, string>
            {
                { Telemetry.ServerId, _leaderContext.ServerId },
                { Telemetry.Action , nameof(ElectLeader) }
            });

            //a lease which lapsed since the last check (a renewal which took too long) is told now, whether or not this check
            //renews it: it was not leading in between
            SetIsLeader();

            using var workingScope = _scope.CreateScope();
            var session = workingScope.ServiceProvider.GetRequiredService<ISession>();

            //the time of the lease is the time of the DATABASE, never of this node (nodes whose clocks differ must not disagree on
            //whether a lease has run out). This instance counts the time it acts for from here, before the first round trip.
            var startedAt = Stopwatch.GetTimestamp();
            var startedAtUtc = DateTime.UtcNow;
            var now = await session.GetStorageTime();
            var leader = await session.GetById<Leader>(_electedLeaderName);
            if (leader is null)
            {
                _logger.LogInformation("no leader found, trying to promote this server");
                //first time run! we have no leader, lets provide us
                leader = new Leader()
                {
                    Id = _electedLeaderName,
                    ServerId = _leaderContext.ServerId,
                    Updated = now
                };

                session.Store(leader);
            }
            else if (_leaderContext.IsThisServer(leader))
            {
                //our own lease: confirm it
                _logger.LogInformation("updating our leader registration");
                leader.Updated = now;
            }
            else if (leader.Updated.AddSeconds(_configuration.LeaderTimeToLiveInSeconds) > now)
            {
                //another server holds a lease which has not run out
                _leaderContext.Leader = new Leader { Id = leader.Id, ServerId = leader.ServerId, Updated = leader.Updated };
                SetIsLeader();
                return;
            }
            else
            {
                //leader is old, lets try and promote us
                _logger.LogInformation("the lease of {Leader} has run out, trying to promote this server", leader.ServerId);
                leader.ServerId = _leaderContext.ServerId;
                leader.Updated = now;
            }

            try
            {
                _logger.LogInformation("up for Leader (re)-election");
                await session.SaveChanges();

                //(counted from before the round trips: the lease is never taken to be longer than it is)
                _leaderContext.Confirm(new Leader { Id = leader.Id, ServerId = _leaderContext.ServerId, Updated = now }, startedAt, startedAtUtc);
                _logger.LogInformation("updated leader info in store");
            }
            catch (ConcurrencyException)
            {
                //someone else was first, this server does not lead (it did not write its lease)
                _logger.LogWarning("Unable to promote to leader, check to see if there is another leader");
                _leaderContext.Leader = null;
            }

            SetIsLeader();
        }
        catch (Exception)
        {
            //the lease could not be confirmed (the storage is not there, or not for this instance). The leader record is kept as
            //it is, it stops being the leader when its last confirmed lease is too old (LeaderContext.IsLeader). The failure goes
            //to the loop which runs the election: it logs the first one with its exception, then one line a minute, then that it
            //works again (it does not log each one, an outage of the storage would be a stack trace every few seconds)
            SetIsLeader();
            throw;
        }
    }

    /// <summary>
    /// the state of the lease has changed (or not): tell it
    /// </summary>
    void SetIsLeader()
    {
        var isLeader = _leaderContext.IsLeader;
        if (isLeader == IsLeader) return;

        if (isLeader)
        {
            _logger.LogInformation("Promoted to leader");
        }
        else if (_steppingDown)
        {
            //the node was stopped (a deploy, a restart): intended, nothing to alert on
            _logger.LogInformation("Gave up the lease: this node is stopping and no longer leads");
        }
        else
        {
            _logger.LogWarning("No longer leader (its lease was not confirmed within {Seconds} seconds)",
                _configuration.LeaderTimeToLiveInSeconds * LeaderContext.ActingFractionOfTheLease);
        }

        IsLeader = isLeader;
        OnPropertyChanged(nameof(IsLeader));
    }

    public async ValueTask DisposeAsync()
    {
        await CleanUp();
        _heartbeat?.Dispose();
        _electServer?.Dispose();
    }

    public void Dispose()
    {
        DisposeAsync().AsTask().Wait(200);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}