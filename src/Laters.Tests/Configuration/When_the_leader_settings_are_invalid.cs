namespace Laters.Tests.Configuration;

using Laters.Configuration;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// a lease which is 0 (nothing is ever processed) or which is renewed later than it is used (it leads a fraction of the time)
/// worked on the 0017 package: the application does not start with it, it does not just warn
/// </summary>
[Tags("correctness")]
[Subject("election")]
class When_the_leader_settings_are_invalid
{
    static DefaultTestServer _zero = null!;
    static DefaultTestServer _slowCheck = null!;
    static Exception? _zeroException;
    static Exception? _slowCheckException;

    Establish context = () =>
    {
        _zero = new DefaultTestServer();
        _zero.AdditionalOverrideLaters((_, setup) => setup.Configuration.LeaderTimeToLiveInSeconds = 0);
        _slowCheck = new DefaultTestServer();
        _slowCheck.AdditionalOverrideLaters((_, setup) =>
        {
            setup.Configuration.LeaderTimeToLiveInSeconds = 5;
            setup.Configuration.CheckLeaderInSeconds = 30;
        });
    };

    Because of = async () =>
    {
        _zeroException = await Try(_zero);
        _slowCheckException = await Try(_slowCheck);
    };

    static async Task<Exception?> Try(DefaultTestServer server)
    {
        try
        {
            await server.Setup();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    It should_not_start_with_a_lease_of_nothing = () =>
        PAssert.IsTrue(() => _zeroException is InvalidLeaderConfigurationException);

    It should_not_start_with_a_check_which_cannot_renew_in_time = () =>
        PAssert.IsTrue(() => _slowCheckException is InvalidLeaderConfigurationException);

    Cleanup after = () =>
    {
        _zero?.Dispose();
        _slowCheck?.Dispose();
    };
}
