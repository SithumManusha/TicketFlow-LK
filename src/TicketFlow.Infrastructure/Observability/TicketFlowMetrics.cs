using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace TicketFlow.Infrastructure.Observability;

/// <summary>
/// TicketFlow's own business metrics and traces, built on .NET's standard
/// System.Diagnostics APIs. OpenTelemetry (see Api/Observability/ObservabilitySetup.cs)
/// collects everything published under the name "TicketFlow" and sends it to the dashboard.
///
/// A Meter creates instruments; a Counter only ever goes up ("how many so far").
/// Tags (e.g. result=Valid) let the dashboard split one counter into groups.
/// If no OpenTelemetry listener is attached (tests, no OTLP endpoint), recording is
/// almost free, so the code can call these everywhere without checks.
/// </summary>
public static class TicketFlowMetrics
{
    /// <summary>Name of the Meter and ActivitySource; OpenTelemetry subscribes to it.</summary>
    public const string SourceName = "TicketFlow";

    /// <summary>Custom spans (e.g. "ReserveAsync") are started from here.</summary>
    public static readonly ActivitySource ActivitySource = new(SourceName);

    private static readonly Meter Meter = new(SourceName);

    public static readonly Counter<long> OrdersReserved = Meter.CreateCounter<long>(
        "ticketflow.orders.reserved", unit: "{order}", description: "Orders created (seats held), by source (checkout / waitlist).");

    public static readonly Counter<long> ReserveConcurrencyRetries = Meter.CreateCounter<long>(
        "ticketflow.reserve.concurrency_retries", unit: "{retry}", description: "Seat updates that lost an optimistic-concurrency race and were retried.");

    public static readonly Counter<long> ReserveSoldOut = Meter.CreateCounter<long>(
        "ticketflow.reserve.sold_out", unit: "{request}", description: "Reservations refused because not enough seats were left.");

    public static readonly Counter<long> PaymentsProcessed = Meter.CreateCounter<long>(
        "ticketflow.payments.processed", unit: "{payment}", description: "Payments handled, by outcome (paid / refunded / free).");

    public static readonly Counter<long> CheckIns = Meter.CreateCounter<long>(
        "ticketflow.checkins", unit: "{scan}", description: "Gate scans, by result (Valid, AlreadyUsed, Invalid, ...) and mode (online / offline-sync).");

    public static readonly Counter<long> CacheHits = Meter.CreateCounter<long>(
        "ticketflow.cache.hits", unit: "{lookup}", description: "Event catalogue reads answered from the cache.");

    public static readonly Counter<long> CacheMisses = Meter.CreateCounter<long>(
        "ticketflow.cache.misses", unit: "{lookup}", description: "Event catalogue reads that had to go to the database.");

    /// <summary>Shortcut for one tag.</summary>
    public static KeyValuePair<string, object?> Tag(string name, object? value) => new(name, value);
}
