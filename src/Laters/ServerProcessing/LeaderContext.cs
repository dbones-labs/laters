namespace Laters.ServerProcessing;

using Infrastructure;
using Models;

/// <summary>
/// what this instance knows about who leads
/// </summary>
public class LeaderContext
{
    /// <summary>
    /// the part of the lease time (<see cref="LeaseTimeToLive"/>) this instance acts as the leader for, once it last
    /// confirmed its lease. The rest is the margin which keeps this instance from dispatching while another one may already
    /// have taken the lease over (the clocks are not exactly the same, a dispatch takes time).
    /// </summary>
    public const double ActingFractionOfTheLease = 0.8;

    /// <summary>
    /// the last leader record this instance wrote (or, when it is not the leader, the one it saw)
    /// </summary>
    public Leader? Leader { get; set; }

    /// <summary>
    /// the id of this instance
    /// </summary>
    public string ServerId { get; set; } = Guid.NewGuid().ToString("D");

    /// <summary>
    /// how long a lease lasts after it was confirmed (set by the election, <c>LeaderTimeToLiveInSeconds</c>). When it is not set,
    /// the lease does not expire.
    /// </summary>
    public TimeSpan? LeaseTimeToLive { get; set; }

    /// <summary>
    /// if this instance is the leader, and may act as it: its lease was confirmed (written to the storage) less than
    /// <see cref="ActingFractionOfTheLease"/> of the lease time ago. An instance which cannot reach the storage to renew
    /// its lease stops being the leader by itself, before another instance can take the lease over.
    /// </summary>
    public bool IsLeader
    {
        get
        {
            var leader = Leader;
            if (leader is null || !ServerId.Equals(leader.ServerId)) return false;
            if (LeaseTimeToLive is not { } lease) return true;

            return SystemDateTime.UtcNow < leader.Updated + lease * ActingFractionOfTheLease;
        }
    }

    /// <summary>
    /// if the leader record is of this instance
    /// </summary>
    public bool IsThisServer(Leader currentLeader)
    {
        return ServerId.Equals(currentLeader?.ServerId);
    }
}
