namespace Laters.Tests.Retries;

using Laters.Configuration;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// a retry which waits something other than what is written in the configuration (a negative max delay silently
/// became "retry at once") must be found when the application starts, not in production
/// </summary>
[Tags("correctness")]
[Subject("retry")]
class When_the_retry_settings_are_invalid
{
    static DefaultTestServer _testServer = null!;
    static Exception? _exception;

    Establish context = () =>
    {
        _testServer = new DefaultTestServer();
        _testServer.AdditionalOverrideLaters((_, setup) =>
        {
            setup.Configuration.Retry.MaxDelayInSeconds = -1;
            setup.Configuration.Retry.JitterFactor = 3;
        });
    };

    Because of = async () =>
    {
        try
        {
            await _testServer.Setup();
        }
        catch (Exception exception)
        {
            _exception = exception;
        }
    };

    It should_not_start = () =>
        PAssert.IsTrue(() => _exception is InvalidRetryConfigurationException);

    It should_say_which_settings_and_what_they_were = () =>
        PAssert.IsTrue(() =>
            _exception!.Message.Contains("MaxDelayInSeconds") && _exception.Message.Contains("-1")
            && _exception.Message.Contains("JitterFactor") && _exception.Message.Contains("3"));

    Cleanup after = () => _testServer?.Dispose();
}
