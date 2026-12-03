using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace TicketFlow.Infrastructure.Observability;

/// <summary>
/// TicketFlow's own business metrics and traces, built on .NET's standard
/// System.Diagnostics APIs. OpenTelemetry (see Api/Observability) collects everything
/// published under the name "TicketFlow" and sends it to the dashboard.
///
/// A Meter creates instruments; a Counter only ever goes up ("how many so far").
/// Tags (e.g. result=Valid) let the dashboard split one counter into groups.
/// If no OpenTelemetry listener is attached, recording is almost free.
/// </summary>
public sealed class TicketFlowMetrics : IDisposable
{
    /// <summary>Name of the Meter and ActivitySource; OpenTelemetry subscribes to it.</summary>
    public const string SourceName = "TicketFlow";

    /// <summary>Custom spans (e.g. "ReserveAsync") are started from here.</summary>
    public static readonly ActivitySource ActivitySource = new(SourceName);

    private readonly Meter _meter;

    public TicketFlowMetrics(IMeterFactory meterFactory)
    {
        _meter = meterFactory.Create(SourceName);

        OrdersReserved = _meter.CreateCounter<long>("ticketflow.orders.reserved", unit: "{order}",
            description: "Orders created (seats held), including waitlist offers.");
        ReserveConcurrencyRetries = _meter.CreateCounter<long>("ticketflow.reserve.concurrency_retries", unit: "{retry}",
            description: "Times a seat update lost an optimistic-concurrency race and was retried.");
        ReserveSoldOut = _meter.CreateCounter<long>("ticketflow.reserve.sold_out", unit: "{request}",
            description: "Reservations refused because not enough seats were left.");
        PaymentsProcessed = _meter.CreateCounter<long>("ticketflow.payments.processed", unit: "{payment}",
            description: "Payments handled by the webhook, by outcome (paid / refunded / free).");
        CheckIns = _meter.CreateCounter<long>("ticketflow.checkins", unit: "{scan}",
            description: "Gate scans, by result (Valid, AlreadyUsed, Invalid, ...).");
        CacheHits = _meter.CreateCounter<long>("ticketflow.cache.hits", unit: "{lookup}",
            description: "Event catalogue reads answered from the cache.");
        CacheMisses = _meter.CreateCounter<long>("ticketflow.cache.misses", unit: "{lookup}",
            description: "Event catalogue reads that had to go to the database.");
    }

    public Counter<long> OrdersReserved { get; }

    public Counter<long> ReserveConcurrencyRetries { get; }

    public Counter<long> ReserveSoldOut { get; }

    public Counter<long> PaymentsProcessed { get; }

    public Counter<long> CheckIns { get; }

    public Counter<long> CacheHits { get; }

    public Counter<long> CacheMisses { get; }

    public void Dispose() => _meter.Dispose();
}
