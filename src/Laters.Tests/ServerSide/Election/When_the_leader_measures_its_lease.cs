namespace Laters.Tests.ServerSide.Election;

using System.Diagnostics;
using Laters.Models;
using Laters.ServerProcessing;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the leader acts for 80% of its lease, on the clocks of its own node only: the monotonic clock, and the wall clock (which it never trusts to be shorter than the monotonic one)
/// </summary>
[Tags("correctness")]
[Subject("election")]
class When_the_leader_measures_its_lease
{
    static readonly TimeSpan _lease = TimeSpan.FromSeconds(5);

    static LeaderContext _context = null!;
    static bool _leadsJustInsideTheMargin;
    static bool _leadsJustOutsideTheMargin;
    static bool _leadsWhenTheWallClockWasStepped;
    static bool _leadsWhenTheWallClockWasSetBack;
    static bool _leadsWhenTheMonotonicClockStood;
    static bool _leadsWithoutALeaseTime;
    static bool _leadsWhenAnotherServerLeads;

    static long Ago(TimeSpan time) => Stopwatch.GetTimestamp() - (long)(time.TotalSeconds * Stopwatch.Frequency);

    static bool Leads(TimeSpan monotonicAge, TimeSpan wallAge)
    {
        var context = new LeaderContext { LeaseTimeToLive = _lease };
        context.Confirm(new Leader { Id = "leader", ServerId = context.ServerId }, Ago(monotonicAge), DateTime.UtcNow - wallAge);
        return context.IsLeader;
    }

    Because of = () =>
    {
        //(the margin is 20% of 5 seconds: it acts for 4)
        _leadsJustInsideTheMargin = Leads(TimeSpan.FromSeconds(3.8), TimeSpan.FromSeconds(3.8));
        _leadsJustOutsideTheMargin = Leads(TimeSpan.FromSeconds(4.2), TimeSpan.FromSeconds(4.2));

        //the wall clock was stepped forward (a time sync, a machine which was resumed): the monotonic clock says 1 second
        _leadsWhenTheWallClockWasStepped = Leads(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4.5));

        //the wall clock was set back (NTP): it says less time has passed than has
        _leadsWhenTheWallClockWasSetBack = Leads(TimeSpan.FromSeconds(4.5), TimeSpan.FromSeconds(-30));

        //the monotonic clock stood still (a paused machine): the wall clock knows
        _leadsWhenTheMonotonicClockStood = Leads(TimeSpan.Zero, TimeSpan.FromSeconds(6));

        //a context which was never given a lease time does not expire (as before)
        var unlimited = new LeaderContext();
        unlimited.Confirm(new Leader { Id = "leader", ServerId = unlimited.ServerId }, Ago(TimeSpan.FromMinutes(5)), DateTime.UtcNow.AddMinutes(-5));
        _leadsWithoutALeaseTime = unlimited.IsLeader;

        var other = new LeaderContext { LeaseTimeToLive = _lease };
        other.Confirm(new Leader { Id = "leader", ServerId = "somebody else" }, Stopwatch.GetTimestamp(), DateTime.UtcNow);
        _leadsWhenAnotherServerLeads = other.IsLeader;

        _context = new LeaderContext { LeaseTimeToLive = _lease };
        _context.Leader = new Leader { Id = "leader", ServerId = _context.ServerId };
    };

    It should_lead_for_80_percent_of_the_lease = () =>
        PAssert.IsTrue(() => _leadsJustInsideTheMargin);

    It should_not_lead_for_longer = () =>
        PAssert.IsTrue(() => !_leadsJustOutsideTheMargin);

    It should_not_lead_when_the_wall_clock_was_stepped_forward = () =>
        PAssert.IsTrue(() => !_leadsWhenTheWallClockWasStepped);

    It should_not_lead_when_the_wall_clock_was_set_back = () =>
        PAssert.IsTrue(() => !_leadsWhenTheWallClockWasSetBack);

    It should_not_lead_when_the_monotonic_clock_stood_still = () =>
        PAssert.IsTrue(() => !_leadsWhenTheMonotonicClockStood);

    It should_not_expire_without_a_lease_time = () =>
        PAssert.IsTrue(() => _leadsWithoutALeaseTime);

    It should_not_lead_when_the_record_is_of_another_server = () =>
        PAssert.IsTrue(() => !_leadsWhenAnotherServerLeads);

    It should_count_a_record_which_is_set_directly_from_now = () =>
        PAssert.IsTrue(() => _context.IsLeader);
}
