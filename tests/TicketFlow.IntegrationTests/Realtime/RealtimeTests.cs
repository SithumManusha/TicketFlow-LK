using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using TicketFlow.Application.Bookings;
using TicketFlow.Domain.Constants;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Realtime;

/// <summary>
/// Real SignalR connections to the in-memory API: a browser on an event page gets
/// SeatsChanged after someone reserves, and an organizer gets live check-in counts.
/// </summary>
[Collection(ApiCollection.Name)]
public class RealtimeTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private readonly TicketFlowApiFactory _factory;

    public RealtimeTests(TicketFlowApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task EventsHub_ReceivesSeatsChanged_AfterReservation()
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        await using var hub = await ConnectAsync("/hubs/events");

        var received = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<Guid, Guid, int>("SeatsChanged", (evtId, ttId, available) =>
        {
            if (evtId == eventId && ttId == ticketTypeId) received.TrySetResult(available);
        });
        await hub.InvokeAsync("JoinEvent", eventId);

        var buyer = await _factory.CreateLoggedInClientAsync();
        var reserve = await buyer.Client.PostAsJsonAsync("/api/orders", new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 3) }));
        reserve.StatusCode.Should().Be(HttpStatusCode.Created);

        (await received.Task.WaitAsync(Wait)).Should().Be(7);
    }

    [Fact]
    public async Task EventsHub_OtherEventsGroup_DoesNotReceive()
    {
        var (watchedEventId, _) = await _factory.CreatePublishedEventAsync(capacity: 10);
        var (_, otherTicketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        await using var hub = await ConnectAsync("/hubs/events");

        var count = 0;
        hub.On<Guid, Guid, int>("SeatsChanged", (_, _, _) => Interlocked.Increment(ref count));
        await hub.InvokeAsync("JoinEvent", watchedEventId);

        var buyer = await _factory.CreateLoggedInClientAsync();
        await buyer.Client.PostAsJsonAsync("/api/orders", new ReserveRequest(new[] { new ReserveItem(otherTicketTypeId, 1) }));
        await Task.Delay(500);

        count.Should().Be(0);
    }

    [Fact]
    public async Task CheckInsHub_OrganizerSeesLiveCount_StrangerIsRejected()
    {
        var organizer = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventForAsync(organizer.UserId, capacity: 10);
        var tickets = await _factory.IssuePaidTicketsAsync(eventId, ticketTypeId, await _factory.CreateUserAsync(), count: 2);

        await using var hub = await ConnectAsync("/hubs/checkins", TokenOf(organizer));
        var received = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<Guid, int>("CheckInCountChanged", (evtId, count) =>
        {
            if (evtId == eventId) received.TrySetResult(count);
        });
        (await hub.InvokeAsync<int>("JoinEvent", eventId)).Should().Be(0); // current count on join

        var scan = await organizer.Client.PostAsJsonAsync("/api/checkin", new { qrPayload = tickets[0].Code, eventId });
        scan.StatusCode.Should().Be(HttpStatusCode.OK);
        (await received.Task.WaitAsync(Wait)).Should().Be(1);

        // Another organizer can connect, but not follow this event.
        var stranger = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        await using var strangerHub = await ConnectAsync("/hubs/checkins", TokenOf(stranger));
        var join = () => strangerHub.InvokeAsync<int>("JoinEvent", eventId);
        await join.Should().ThrowAsync<HubException>();
    }

    [Fact]
    public async Task CheckInsHub_WithoutToken_CannotConnect()
    {
        var connect = () => ConnectAsync("/hubs/checkins");

        await connect.Should().ThrowAsync<HttpRequestException>().Where(e => e.StatusCode == HttpStatusCode.Unauthorized);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Opens a SignalR connection to the in-memory test server. The test server has no
    /// real network, so we route SignalR's HTTP calls through its handler and use the
    /// long-polling transport (WebSockets need a real socket).
    /// </summary>
    private async Task<HubConnection> ConnectAsync(string path, string? accessToken = null)
    {
        _factory.CreateClient(); // make sure the test server is started
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, path), options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                if (accessToken is not null)
                {
                    options.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
                }
            })
            .Build();

        await connection.StartAsync();
        return connection;
    }

    private static string TokenOf(LoggedInClient client) => client.Client.DefaultRequestHeaders.Authorization!.Parameter!;
}
