namespace Laters.Tests.Configuration;

using Laters.Configuration;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the leader acts for 80% of its lease and renews it on every check, so a check which is not shorter than that (or a lease of
/// nothing) stops or starves the processing without an error: it is refused when the application starts
/// </summary>
[Tags("correctness")]
[Subject(typeof(LatersConfiguration))]
class When_validating_the_leader_settings
{
    static Exception? _defaults;
    static List<(int Ttl, int Check, Exception? Exception)> _accepted = null!;
    static List<(int Ttl, int Check, InvalidLeaderConfigurationException? Exception)> _refused = null!;

    Because of = () =>
    {
        _defaults = Catch.Exception(() => new LatersConfiguration().ValidateLeader());

        Exception? Validate(int ttl, int check) =>
            Catch.Exception(() => new LatersConfiguration { LeaderTimeToLiveInSeconds = ttl, CheckLeaderInSeconds = check }.ValidateLeader());

        //(ttl, check): the settings of Hookd, the old defaults, the shortest which can work, a long lease
        _accepted = new[] { (5, 1), (5, 3), (10, 7), (2, 1), (30, 1), (600, 479) }
            .Select(pair => (pair.Item1, pair.Item2, Validate(pair.Item1, pair.Item2))).ToList();

        //(ttl, check): ttl 0 never leads, 5/30 leads 14% of the time, 5/4 and 10/9 flap, 5/0 and a negative are nonsense
        _refused = new[] { (0, 3), (-5, 3), (5, 30), (5, 4), (10, 9), (10, 8), (1, 1), (5, 0), (5, -1), (0, 0) }
            .Select(pair => (pair.Item1, pair.Item2, Validate(pair.Item1, pair.Item2) as InvalidLeaderConfigurationException)).ToList();
    };

    It should_accept_the_defaults = () =>
        PAssert.IsTrue(() => _defaults == null);

    It should_have_a_check_of_one_second_by_default = () =>
        PAssert.IsTrue(() => new LatersConfiguration().CheckLeaderInSeconds == 1 && new LatersConfiguration().LeaderTimeToLiveInSeconds == 5);

    It should_accept_a_check_shorter_than_80_percent_of_the_lease = () =>
        PAssert.IsTrue(() => _accepted.All(x => x.Exception == null));

    It should_refuse_every_other_pair = () =>
        PAssert.IsTrue(() => _refused.All(x => x.Exception != null));

    It should_name_both_settings_and_their_values_and_a_valid_pair = () =>
    {
        var message = _refused.Single(x => x.Ttl == 5 && x.Check == 30).Exception!.Message;
        PAssert.IsTrue(() =>
            message.Contains("CheckLeaderInSeconds") && message.Contains("LeaderTimeToLiveInSeconds")
            && message.Contains("(30)") && message.Contains("(5,")
            && message.Contains("between 1 and 3") && message.Contains("LeaderTimeToLiveInSeconds 5 and CheckLeaderInSeconds 1"));
    };

    It should_say_what_is_wrong_with_a_lease_of_nothing = () =>
    {
        var message = _refused.Single(x => x.Ttl == 0 && x.Check == 3).Exception!.Message;
        PAssert.IsTrue(() => message.Contains("LeaderTimeToLiveInSeconds must be more than 0 (was 0, with CheckLeaderInSeconds 3)"));
    };

    It should_list_each_problem_of_settings_which_are_both_wrong = () =>
        PAssert.IsTrue(() => _refused.Single(x => x.Ttl == 0 && x.Check == 0).Exception!.Problems.Count == 2);
}
