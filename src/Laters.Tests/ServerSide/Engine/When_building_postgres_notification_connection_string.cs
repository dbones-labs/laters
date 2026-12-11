namespace Laters.Tests.ServerSide.Engine;

using Laters.Data.Postgres.Notification;
using Machine.Specifications;
using PowerAssert;

[Subject(typeof(PostgresNotificationHostedService))]
class When_building_postgres_notification_connection_string
{
    static int _keepAlive;

    Because of = () =>
    {
        var connectionString = PostgresNotificationHostedService.BuildConnectionString(
            "Host=localhost;Database=laters", 30);
        _keepAlive = connectionString.KeepAlive;
    };

    It should_apply_the_default_keepalive = () => PAssert.IsTrue(() => _keepAlive == 30);
}
