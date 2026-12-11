namespace Laters.Tests.Storage;

using Contexts.Simple;
using Laters.Tests.Infrastructure;
using Machine.Specifications;
using PowerAssert;

/// <summary>
/// an application can map its own documents as a Marten hierarchy (sub classes) and index a sub class's
/// members. Laters only registers the id strategy for its own documents and must leave the application's alone.
/// </summary>
[Tags("correctness")]
[Subject("marten")]
class When_the_application_maps_marten_sub_classes
{
    static DefaultTestServer _testServer = null!;
    static Exception? _startUpException;

    Establish context = () =>
    {
        _testServer = new DefaultTestServer();
        _testServer.ConfigureMarten(options =>
        {
            options.Schema.For<Animal>()
                .AddSubClass<Dog>()
                .AddSubClass<Cat>();

            // configuring a sub class directly (i.e. to index its members) registers it as a document type
            options.Schema.For<Dog>()
                .Index(x => x.Barks);
        });
    };

    Because of = async () =>
    {
        _startUpException = await Catch.ExceptionAsync(() => _testServer.Setup());
        if (_startUpException is null)
        {
            await _testServer.InScope(schedule => schedule.ForLater(new Hello { Name = "dave" }));
            await Rig.Wait(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() > 0);
        }
    };

    It should_start_the_host = () =>
        PAssert.IsTrue(() => _startUpException == null);

    It should_process_jobs = () =>
        PAssert.IsTrue(() => _testServer.Monitor.NumberOfCallTicksFor<HelloJobHandler>() == 1);

    Cleanup after = () =>
    {
        _testServer?.Dispose();
    };

    public class Animal
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
    }

    public class Dog : Animal
    {
        public bool Barks { get; set; }
    }

    public class Cat : Animal
    {
        public int Lives { get; set; } = 9;
    }
}
