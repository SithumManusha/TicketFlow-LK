using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using TicketFlow.Domain.Constants;
using TicketFlow.Infrastructure.Observability;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Observability;

/// <summary>
/// The custom telemetry: our counters and the "ReserveAsync" span are really recorded.
/// The test app has NO OTLP endpoint (OpenTelemetry is switched off), so these tests
/// also prove the app works fine without a collector. Instead of a collector we attach
/// .NET's own MeterListener / ActivityListener, which see exactly what OpenTelemetry would.
///
/// The counters are global, so other tests could add to them at the same time; the
/// checks therefore use "at least" and filter spans by this test's own order ids.
/// </summary>
[Collection(ApiCollection.Name)]
public class TelemetryTests
{
    private readonly TicketFlowApiFactory _factory;

    public TelemetryTests(TicketFlowApiFactory factory) => _factory = factory;

    [Fact]
    public async Task ConcurrentReservations_RecordReservedAndSoldOutCounters_AndAReserveSpanPerOrder()
    {
        var organizer = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        var (_, ticketTypeId) = await _factory.CreatePublishedEventForAsync(organizer.UserId, capacity: 2);
        var buyers = new List<HttpClient>();
        for (var i = 0; i < 6; i++)
        {
            buyers.Add((await _factory.CreateLoggedInClientAsync()).Client);
        }

        using var counters = new CounterRecorder();
        var spans = new ConcurrentBag<Activity>();
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == TicketFlowMetrics.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Add,
        };
        ActivitySource.AddActivityListener(activityListener);

        // 6 people, 2 seats, all at once: exactly 2 get an order, 4 are told "sold out".
        var responses = await Task.WhenAll(buyers.Select(b =>
            b.PostAsJsonAsync("/api/orders", new { items = new[] { new { ticketTypeId, quantity = 1 } } })));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(2);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(4);

        counters.Total("ticketflow.orders.reserved", "source", "checkout").Should().BeGreaterThanOrEqualTo(2);
        counters.Total("ticketflow.reserve.sold_out").Should().BeGreaterThanOrEqualTo(4);

        var orderIds = new List<string>();
        foreach (var created in responses.Where(r => r.StatusCode == HttpStatusCode.Created))
        {
            orderIds.Add((await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!);
        }

        var reservedSpanOrderIds = spans
            .Where(s => s.DisplayName == "ReserveAsync" && Equals(s.GetTagItem("ticketflow.result"), "reserved"))
            .Select(s => s.GetTagItem("ticketflow.order_id")?.ToString()?.ToLowerInvariant())
            .ToList();
        reservedSpanOrderIds.Should().Contain(orderIds.Select(id => id.ToLowerInvariant()));
    }

    [Fact]
    public async Task OnlineCheckIn_IsCountedByResult()
    {
        using var counters = new CounterRecorder();
        var staff = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        var (eventId, _) = await _factory.CreatePublishedEventForAsync(staff.UserId, capacity: 5);

        var response = await staff.Client.PostAsJsonAsync("/api/checkin", new { eventId, qrPayload = "not-a-real-ticket" });
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        counters.Total("ticketflow.checkins", "result", "Invalid").Should().BeGreaterThanOrEqualTo(1);
    }

    /// <summary>Adds up every measurement of our "TicketFlow" meter while it is alive.</summary>
    private sealed class CounterRecorder : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly ConcurrentBag<(string Name, long Value, KeyValuePair<string, object?>[] Tags)> _measurements = new();

        public CounterRecorder()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == TicketFlowMetrics.SourceName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
                _measurements.Add((instrument.Name, value, tags.ToArray())));
            _listener.Start();
        }

        public long Total(string name, string? tag = null, string? tagValue = null) =>
            _measurements
                .Where(m => m.Name == name)
                .Where(m => tag is null || m.Tags.Any(t => t.Key == tag && Equals(t.Value?.ToString(), tagValue)))
                .Sum(m => m.Value);

        public void Dispose() => _listener.Dispose();
    }
}
