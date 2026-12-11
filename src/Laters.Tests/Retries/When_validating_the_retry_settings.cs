namespace Laters.Tests.Retries;

using Laters.Configuration;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// the settings which cannot be used are named, with their value, all at once (not one per start-up)
/// </summary>
[Tags("correctness")]
[Subject(typeof(RetryConfiguration))]
class When_validating_the_retry_settings
{
    static Exception? _defaults;
    static Exception? _edge;
    static List<InvalidRetryConfigurationException> _invalid = null!;

    Because of = () =>
    {
        _defaults = Catch.Exception(() => new RetryConfiguration().Validate());

        // the limits themselves are fine
        _edge = Catch.Exception(() => new RetryConfiguration
        {
            InitialDelayInSeconds = 0,
            Multiplier = 1,
            MinDelayInSeconds = 0,
            MaxDelayInSeconds = 1,
            JitterFactor = 0
        }.Validate());

        var configurations = new[]
        {
            new RetryConfiguration { InitialDelayInSeconds = -1 },
            new RetryConfiguration { InitialDelayInSeconds = double.NaN },
            new RetryConfiguration { MaxDelayInSeconds = 0 },
            new RetryConfiguration { MaxDelayInSeconds = -5 },
            new RetryConfiguration { MaxDelayInSeconds = double.PositiveInfinity },
            new RetryConfiguration { MinDelayInSeconds = -1 },
            new RetryConfiguration { MinDelayInSeconds = 100, MaxDelayInSeconds = 10 },
            new RetryConfiguration { Multiplier = 0.5 },
            new RetryConfiguration { Multiplier = double.NaN },
            new RetryConfiguration { JitterFactor = -0.1 },
            new RetryConfiguration { JitterFactor = 1.1 }
        };

        _invalid = configurations
            .Select(configuration => (InvalidRetryConfigurationException)Catch.Exception(() => configuration.Validate())!)
            .ToList();
    };

    It should_accept_the_defaults = () =>
        PAssert.IsTrue(() => _defaults == null);

    It should_accept_the_limits = () =>
        PAssert.IsTrue(() => _edge == null);

    It should_reject_each_invalid_setting = () =>
        PAssert.IsTrue(() => _invalid.All(exception => exception != null && exception.Problems.Count >= 1));

    It should_name_the_setting_in_each_problem = () =>
        PAssert.IsTrue(() =>
            _invalid[0].Message.Contains("InitialDelayInSeconds")
            && _invalid[2].Message.Contains("MaxDelayInSeconds")
            && _invalid[5].Message.Contains("MinDelayInSeconds")
            && _invalid[6].Message.Contains("MinDelayInSeconds") && _invalid[6].Message.Contains("MaxDelayInSeconds")
            && _invalid[7].Message.Contains("Multiplier")
            && _invalid[9].Message.Contains("JitterFactor"));
}
