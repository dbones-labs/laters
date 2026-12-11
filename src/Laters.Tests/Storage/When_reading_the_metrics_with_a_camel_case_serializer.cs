namespace Laters.Tests.Storage;

using Contexts.Simple;
using Laters.Configuration;
using Laters.Data;
using Laters.Models;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using PowerAssert;
using Weasel.Core;

/// <summary>
/// the names of the members in the json follow the serializer of the application (Hookd may well use camel case),
/// the query which reads the job table must not have them written into it
/// </summary>
[Tags("correctness")]
[Subject("telemetry")]
class When_reading_the_metrics_with_a_camel_case_serializer
{
    static DefaultTestServer _testServer = null!;
    static JobCounts _counts = null!;

    Establish context = async () =>
    {
        _testServer = new DefaultTestServer(role: Roles.Worker);
        _testServer.ConfigureMarten(options => options.UseSystemTextJsonForSerialization(casing: Casing.CamelCase));
        await _testServer.Setup();
    };

    Because of = async () =>
    {
        var name = typeof(Hello).FullName!;
        await _testServer.InScope(async services =>
        {
            var session = services.GetRequiredService<IDocumentSession>();
            session.Store(
                new Job { Id = "a", JobType = name, Payload = "{}", ScheduledFor = DateTime.UtcNow.AddHours(-1) },
                new Job { Id = "b", JobType = name, Payload = "{}", ScheduledFor = DateTime.UtcNow.AddDays(1) },
                new Job { Id = "c", JobType = name, Payload = "{}", ScheduledFor = DateTime.UtcNow.AddHours(-1), DeadLettered = true });
            await session.SaveChangesAsync();
        });

        await _testServer.InScope(async services =>
            _counts = await services.GetRequiredService<ITelemetrySession>().GetJobCounts());
    };

    It should_count_each_state = () =>
        PAssert.IsTrue(() =>
            _counts.Ready.Single().Count == 1 && _counts.Scheduled.Single().Count == 2 && _counts.Deadlettered.Single().Count == 1);

    Cleanup after = () => _testServer?.Dispose();
}
