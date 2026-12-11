namespace Laters.Tests.Telemetry;

using Laters.Configuration;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// 0 used to mean "read the whole job table back to back" (it was harmless while the read threw): the application
/// does not start with it
/// </summary>
[Tags("correctness")]
[Subject("telemetry")]
class When_the_telemetry_interval_is_too_short
{
    static DefaultTestServer _testServer = null!;
    static Exception? _exception;

    Establish context = () =>
    {
        _testServer = new DefaultTestServer();
        _testServer.AdditionalOverrideLaters((_, setup) => setup.Configuration.CheckTelemetryInSeconds = 0);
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
        PAssert.IsTrue(() => _exception is InvalidTelemetryConfigurationException);

    Cleanup after = () => _testServer?.Dispose();
}
