namespace Laters.Tests.ServerSide.Engine;

using Laters.Data.Postgres.Notification;
using Machine.Specifications;
using PowerAssert;

[Subject(typeof(PostgresNotificationHostedService))]
class When_building_postgres_notification_trigger
{
    static string _sql = null!;

    Because of = () =>
    {
        _sql = PostgresNotificationHostedService.BuildCreateTriggerSql(
            "\"laters\".\"laters_notification_job\"", "\"laters\".\"laters_notify_job_inserted\"");
    };

    It should_only_notify_for_rows_that_were_inserted = () =>
        PAssert.IsTrue(() => _sql.Contains("FOR EACH ROW"));

    It should_not_use_a_statement_level_trigger = () =>
        PAssert.IsTrue(() => !_sql.Contains("FOR EACH STATEMENT"));
}
