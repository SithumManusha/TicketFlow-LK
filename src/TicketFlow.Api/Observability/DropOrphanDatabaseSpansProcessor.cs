using System.Diagnostics;
using OpenTelemetry;

namespace TicketFlow.Api.Observability;

/// <summary>
/// Hides SQL spans that don't belong to anything.
///
/// Hangfire checks its PostgreSQL queue for new jobs every few seconds. Each of those
/// queries would show up in the dashboard as its own one-span "trace", hundreds per
/// minute, burying the traces you actually want (HTTP requests, jobs, webhooks).
///
/// A SQL command run INSIDE a request or a job has a parent span and is kept. A SQL
/// command with no parent at all (queue polling, startup migrations) is marked "not
/// recorded" here, so the exporter skips it. Nothing else changes.
/// </summary>
public sealed class DropOrphanDatabaseSpansProcessor : BaseProcessor<Activity>
{
    public override void OnStart(Activity activity)
    {
        if (activity.Source.Name == "Npgsql" && activity.Parent is null && activity.ParentSpanId == default)
        {
            activity.IsAllDataRequested = false;
            activity.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
        }
    }
}
