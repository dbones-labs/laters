namespace Laters.Tests.ServerSide.Election;

using Infrastructure;
using Laters.ServerProcessing;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PowerAssert;

/// <summary>
/// a node which is stopped (a deploy, a restart) gives its lease up: that is not "no longer leader", which is the Warning an
/// operator alerts on (a node which LOST its lease). Every deploy would page. It is logged at Information with its own message
/// </summary>
[Tags("correctness")]
[Subject("election")]
class When_the_leader_is_stopped_on_purpose
{
    static DefaultTestServer _testServer = null!;
    static CapturingLogger<LeaderElectionService> _log = null!;

    Establish context = async () =>
    {
        _log = new CapturingLogger<LeaderElectionService>();
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(services => services.AddSingleton<ILogger<LeaderElectionService>>(_log));
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
    };

    Because of = async () =>
    {
        await _testServer.Stop();
        await Rig.Wait(() => !_testServer.Leader.IsLeader);
    };

    It should_not_log_a_warning = () =>
        PAssert.IsTrue(() => _log.Entries.All(e => e.Level < LogLevel.Warning));

    It should_log_that_it_gave_the_lease_up_at_information = () =>
        PAssert.IsTrue(() => _log.Entries.Count(e => e.Level == LogLevel.Information && e.Message.StartsWith("Gave up the lease")) == 1);

    It should_not_say_no_longer_leader = () =>
        PAssert.IsTrue(() => _log.Entries.All(e => !e.Message.StartsWith("No longer leader")));

    Cleanup after = () => _testServer?.Dispose();
}
