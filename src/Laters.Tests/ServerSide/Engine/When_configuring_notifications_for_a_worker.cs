namespace Laters.Tests.ServerSide.Engine;

using Laters.Configuration;
using Laters.Data.InMemory;
using Laters.Data.Postgres.Notification;
using Machine.Specifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PowerAssert;

[Subject("postgres-notification")]
class When_configuring_notifications_for_a_worker
{
    static IHost _host = null!;
    static IServiceCollection _services = null!;

    Because of = () =>
    {
        _host = Host.CreateDefaultBuilder()
            .ConfigureLaters((_, setup) =>
            {
                setup.Configuration.Role = Roles.Worker;
                setup.UseStorage<UseMemory>();
                setup.UseNotification(notification =>
                    notification.ConnectionStringFactory = _ => "Host=localhost");
            })
            .ConfigureServices(services => _services = services)
            .Build();
    };

    It should_not_register_the_notification_listener = () =>
        PAssert.IsTrue(() => !_services.Any(descriptor =>
            descriptor.ServiceType == typeof(PostgresNotificationHostedService)));

    Cleanup after = () => _host?.Dispose();
}
