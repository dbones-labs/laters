namespace Laters.Tests.ServerSide.Election;

using Contexts.Simple;
using Infrastructure;
using Laters.ServerProcessing;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PowerAssert;

/// <summary>
/// the election is held up for longer than the leader acts on a lease, and the next check renews it: the leader did not lead in
/// between, and the logs say so (they used to be silent: it was only told when a check ended without a lease)
/// </summary>
[Tags("correctness")]
[Subject("election")]
class When_a_lease_lapses_between_two_checks
{
    static DefaultTestServer _testServer = null!;
    static readonly LeaseStore _store = new();
    static CapturingLogger<LeaderElectionService> _log = null!;
    static bool _leadsAgain;

    Establish context = async () =>
    {
        _log = new CapturingLogger<LeaderElectionService>();
        _testServer = new DefaultTestServer();
        _testServer.OverrideServices(services =>
        {
            _store.Apply(services);
            services.AddSingleton<ILogger<LeaderElectionService>>(_log);
        });
        await _testServer.Setup();
        await Rig.Wait(() => _testServer.Leader.IsLeader);
    };

    Because of = async () =>
    {
        //nothing is renewed for 5.5 s (the lease: 5 s, acting for 4 s)
        _store.StallAfterTheNextCheck(TimeSpan.FromSeconds(5.5));
        await Rig.TryWait(() => _log.Entries.Any(e => e.Message.StartsWith("No longer leader")), TimeSpan.FromSeconds(15));
        _leadsAgain = await Rig.TryWait(() => _testServer.Leader.IsLeader, TimeSpan.FromSeconds(15)) == null;
    };

    It should_log_that_it_stopped_leading = () =>
        PAssert.IsTrue(() => _log.Entries.Count(e => e.Level == LogLevel.Warning && e.Message.StartsWith("No longer leader")) == 1);

    It should_lead_again_when_the_next_check_renews_the_lease = () =>
        PAssert.IsTrue(() => _leadsAgain);

    It should_log_that_it_leads_again = () =>
        PAssert.IsTrue(() => _log.Entries.Count(e => e.Message == "Promoted to leader") == 2);

    Cleanup after = () => _testServer?.Dispose();
}
