namespace Laters.ServerProcessing;

using System.Diagnostics;
using Models;

/// <summary>
/// what this instance knows about who leads
/// </summary>
public class LeaderContext
{
    /// <summary>
    /// the part of the lease time (<see cref="LeaseTimeToLive"/>) this instance acts as the leader for, once it last
    /// confirmed its lease. The rest is the margin which keeps this instance from dispatching while another one may already
    /// have taken the lease over (a dispatch takes time, a pause of this process, the clocks run at slightly different rates).
    /// </summary>
    public const double ActingFractionOfTheLease = 0.8;

    sealed record Lease(Leader? Leader, long ConfirmedAt, DateTime ConfirmedAtUtc);

    //the record and the moment it was confirmed are replaced together
    volatile Lease _lease = new(null, 0, DateTime.MinValue);

    /// <summary>
    /// the last leader record this instance wrote (or, when it is not the leader, the one it saw). Setting it counts as
    /// confirming the lease now (the election uses <see cref="Confirm"/>, which counts from before the write was sent).
    /// </summary>
    public Leader? Leader
    {
        get => _lease.Leader;
        set => _lease = new Lease(value, Stopwatch.GetTimestamp(), DateTime.UtcNow);
    }

    /// <summary>
    /// this instance has written its lease to the storage
    /// </summary>
    /// <param name="leader">the leader record which was written</param>
    /// <param name="startedAt">the monotonic time (<see cref="Stopwatch.GetTimestamp"/>) taken BEFORE the round trips of the
    /// renewal were sent: the lease cannot have been written earlier than this, so the time this instance acts for is never
    /// counted from later than the lease, however long the renewal took.</param>
    /// <param name="startedAtUtc">the wall clock of this node (<see cref="DateTime.UtcNow"/>) taken at the same moment. It is
    /// only ever compared with the wall clock of this node, never with another clock, see <see cref="IsLeader"/>.</param>
    public void Confirm(Leader leader, long startedAt, DateTime startedAtUtc)
    {
        _lease = new Lease(leader, startedAt, startedAtUtc);
    }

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
    /// <see cref="ActingFractionOfTheLease"/> of the lease time ago, measured from before the renewal was sent, on this node's
    /// own clocks only (never against the clock of another node or of the storage): the age is the larger of the time which
    /// passed on the monotonic clock and on the wall clock. The monotonic clock is right when the wall clock is set or stepped
    /// back; the wall clock is right when the monotonic clock stops or runs behind it (a suspended or paused machine, and the
    /// time synchronisation of some virtual machines, which stepped the wall clock forward by 0.7 to 1.5 seconds every 30 seconds
    /// on the machine these specs were run on). Taking the larger can only make this instance stop acting earlier, never later.
    /// An instance which cannot reach the storage to renew its lease stops being the leader by itself, before another instance
    /// can take the lease over.
    /// </summary>
    public bool IsLeader
    {
        get
        {
            var current = _lease;
            var leader = current.Leader;
            if (leader is null || !ServerId.Equals(leader.ServerId)) return false;
            if (LeaseTimeToLive is not { } lease) return true;

            var monotonic = Stopwatch.GetElapsedTime(current.ConfirmedAt);
            var wall = DateTime.UtcNow - current.ConfirmedAtUtc;
            return (monotonic > wall ? monotonic : wall) < lease * ActingFractionOfTheLease;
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
