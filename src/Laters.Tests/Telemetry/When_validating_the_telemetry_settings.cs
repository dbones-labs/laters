namespace Laters.Tests.Telemetry;

using Laters.Configuration;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the metrics read the whole job table: an interval which would run them back to back (0) is refused when the
/// application starts, unless the gauges are turned off
/// </summary>
[Tags("correctness")]
[Subject(typeof(LatersConfiguration))]
class When_validating_the_telemetry_settings
{
    static Exception? _defaults;
    static Exception? _minimum;
    static Exception? _off;
    static List<InvalidTelemetryConfigurationException?> _tooShort = null!;

    Because of = () =>
    {
        _defaults = Catch.Exception(() => new LatersConfiguration().ValidateTelemetry());

        _minimum = Catch.Exception(() => new LatersConfiguration { CheckTelemetryInSeconds = 5 }.ValidateTelemetry());

        //nothing runs, so the interval does not matter
        _off = Catch.Exception(() => new LatersConfiguration { EnableStorageMetrics = false, CheckTelemetryInSeconds = 0 }.ValidateTelemetry());

        _tooShort = new[] { 0, 1, 4, -1 }
            .Select(seconds => Catch.Exception(() => new LatersConfiguration { CheckTelemetryInSeconds = seconds }.ValidateTelemetry()) as InvalidTelemetryConfigurationException)
            .ToList();
    };

    It should_accept_the_defaults = () =>
        PAssert.IsTrue(() => _defaults == null);

    It should_accept_the_minimum = () =>
        PAssert.IsTrue(() => _minimum == null);

    It should_accept_any_interval_when_the_gauges_are_off = () =>
        PAssert.IsTrue(() => _off == null);

    It should_refuse_an_interval_below_the_minimum = () =>
        PAssert.IsTrue(() => _tooShort.All(exception => exception != null));

    It should_say_which_setting_and_what_it_was = () =>
        PAssert.IsTrue(() => _tooShort[0]!.Message.Contains("CheckTelemetryInSeconds") && _tooShort[0]!.Message.Contains("(was 0)"));
}
