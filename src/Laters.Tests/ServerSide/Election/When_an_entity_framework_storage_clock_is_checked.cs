namespace Laters.Tests.ServerSide.Election;

using Laters.Data;
using Laters.Data.EntityFrameworkCore;
using Laters.Models;
using Laters.ServerProcessing;
using Machine.Specifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using PowerAssert;

/// <summary>
/// the start-up check which the Entity Framework setup registers, with a provider whose clock Laters cannot read (the provider is only
/// named: no connection is opened)
/// </summary>
static class EntityFrameworkClockSetup
{
    public const string ProviderName = "Example.Unsupported";

    class Setup : UseEntityFramework
    {
        public void Register(IServiceCollection services) => Apply(services);
    }

    class UnknownProviderContext : LatersDbContext
    {
        public UnknownProviderContext() : base(new DbContextOptionsBuilder<LatersDbContext>().Options) { }
        public override DatabaseFacade Database => new UnknownDatabase(this);
    }

    class UnknownDatabase : DatabaseFacade
    {
        public UnknownDatabase(DbContext context) : base(context) { }
        public override string ProviderName => EntityFrameworkClockSetup.ProviderName;
    }

    public static ServiceProvider Services(bool customSession)
    {
        var services = new ServiceCollection();
        var setup = new Setup
        {
            ConnectionFactory = _ => new NpgsqlConnection(),
            ApplyOptions = (_, _, _) => { }
        };
        setup.ApplicationDbContext<DbContext>();
        setup.Register(services);
        services.AddScoped<LatersDbContext, UnknownProviderContext>();
        services.AddScoped<DbContext>(provider => provider.GetRequiredService<LatersDbContext>()); //(the application's context)
        if (customSession) services.AddScoped<ISession, CustomSession>();
        return services.BuildServiceProvider();
    }

    public static async Task Start(ServiceProvider services)
    {
        foreach (var service in services.GetServices<IHostedService>()) await service.StartAsync(CancellationToken.None);
    }

    class CustomSession : ISession
    {
        public Task<DateTime> GetStorageTime(CancellationToken cancellationToken = default) => Task.FromResult(DateTime.UtcNow);
        public Task<T?> GetById<T>(string id, CancellationToken cancellationToken = default) where T : Entity => throw new NotSupportedException();
        public Task<IEnumerable<CronJob>> GetGlobalCronJobs(int skip = 0, int take = 50, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IEnumerable<CronJob>> GetGlobalCronJobsWithOutJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IEnumerable<CronJob>> GetCronJobsWithoutLiveJob(int skip = 0, int take = 50, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<List<Candidate>> GetJobsToProcess(List<string> rateLimitNames, int skip = 0, int take = 50, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Store<T>(T entity) where T : Entity => throw new NotSupportedException();
        public void Delete<T>(string id) where T : Entity => throw new NotSupportedException();
        public void DeleteOrphan(string cronName) => throw new NotSupportedException();
        public Task SaveChanges(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

[Tags("correctness")]
[Subject("leader")]
class When_an_entity_framework_storage_clock_is_checked_with_a_custom_session
{
    static ServiceProvider _services = null!;
    static Exception? _failure;

    Establish context = () => _services = EntityFrameworkClockSetup.Services(customSession: true);
    Because of = async () => _failure = await Catch.ExceptionAsync(() => EntityFrameworkClockSetup.Start(_services));

    It should_allow_the_application_to_start = () => PAssert.IsTrue(() => _failure == null);
    Cleanup after = () => _services?.Dispose();
}

[Tags("correctness")]
[Subject("leader")]
class When_an_entity_framework_storage_clock_is_checked_with_the_default_session
{
    static ServiceProvider _services = null!;
    static Exception? _failure;

    Establish context = () => _services = EntityFrameworkClockSetup.Services(customSession: false);
    Because of = async () => _failure = await Catch.ExceptionAsync(() => EntityFrameworkClockSetup.Start(_services));

    It should_refuse_an_unsupported_provider = () => PAssert.IsTrue(() => _failure is NotSupportedException);
    It should_name_the_provider_and_the_custom_session_remedy = () =>
        PAssert.IsTrue(() => _failure!.Message.Contains(EntityFrameworkClockSetup.ProviderName) && _failure.Message.Contains("register an ISession"));
    Cleanup after = () => _services?.Dispose();
}
