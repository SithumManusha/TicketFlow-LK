using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Application.CheckIns;
using TicketFlow.Domain.Constants;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.CheckIns;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.CheckIns;

/// <summary>Offline gate scanning: the hash manifest (auth + ETag) and uploading offline scans.</summary>
[Collection(ApiCollection.Name)]
public class OfflineCheckInTests
{
    private readonly TicketFlowApiFactory _factory;

    public OfflineCheckInTests(TicketFlowApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Manifest_OnlyForStaffOfTheEvent_HashesNotCodes_AndETag304()
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        var buyer = await _factory.CreateLoggedInClientAsync();
        await _factory.SetNameAndEmailAsync(buyer.UserId, "Nimal Perera", buyer.Email);
        var tickets = await _factory.IssuePaidTicketsAsync(eventId, ticketTypeId, buyer.UserId, 2);
        var url = $"/api/checkin/events/{eventId}/manifest";

        // A buyer has no scanner role at all; staff of ANOTHER event can't see this one.
        (await buyer.Client.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var otherStaff = await _factory.CreateLoggedInClientAsync(Roles.GateStaff);
        (await otherStaff.Client.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var staff = await StaffForAsync(eventId);
        var first = await staff.Client.GetAsync(url);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var etag = first.Headers.ETag;
        etag.Should().NotBeNull();
        var body = await first.Content.ReadAsStringAsync();
        var manifest = JsonSerializer.Deserialize<JsonElement>(body);

        // Each ticket appears as the SHA-256 of its code; the code itself is never sent.
        var hashes = manifest.GetProperty("tickets").EnumerateArray().Select(t => t.GetProperty("codeHash").GetString()).ToList();
        hashes.Should().BeEquivalentTo(tickets.Select(t => OfflineCheckInService.Sha256Hex(t.Code)));
        foreach (var t in tickets)
        {
            body.Should().NotContain(t.Code);
        }
        manifest.GetProperty("tickets")[0].GetProperty("holderInitials").GetString().Should().Be("N.P.");

        // Same content -> 304 with no body.
        var again = new HttpRequestMessage(HttpMethod.Get, url);
        again.Headers.IfNoneMatch.Add(etag!);
        var notModified = await staff.Client.SendAsync(again);
        notModified.StatusCode.Should().Be(HttpStatusCode.NotModified);

        // A check-in changes a status -> new version, full body.
        await ScanOnlineAsync(staff, tickets[0].Code, eventId);
        var afterScan = new HttpRequestMessage(HttpMethod.Get, url);
        afterScan.Headers.IfNoneMatch.Add(etag!);
        var changed = await staff.Client.SendAsync(afterScan);
        changed.StatusCode.Should().Be(HttpStatusCode.OK);
        changed.Headers.ETag.Should().NotBe(etag);
    }

    [Fact]
    public async Task Sync_IsIdempotent()
    {
        var (eventId, ticket, staff) = await EventWithTicketAsync();
        var scannedAt = DateTime.UtcNow.AddMinutes(-20);
        var request = new CheckInSyncRequest(eventId, new[] { new OfflineScanDto(ticket.Code, scannedAt, "gate-a") });

        var first = await SyncAsync(staff, request);
        var second = await SyncAsync(staff, request);

        first.Accepted.Should().Be(1);
        second.AlreadySynced.Should().Be(1);
        second.Accepted.Should().Be(0);
        second.Conflicts.Should().Be(0);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.CheckIns.CountAsync(c => c.TicketId == ticket.Id)).Should().Be(1);
        var saved = await db.Tickets.AsNoTracking().SingleAsync(t => t.Id == ticket.Id);
        saved.Status.Should().Be(TicketStatus.Used);
        saved.UsedAt.Should().BeCloseTo(scannedAt, TimeSpan.FromMilliseconds(1), "the device's scan time is kept, not the upload time");
    }

    [Fact]
    public async Task TwoOfflineGates_EarliestScanWins_OtherIsReportedAsConflict()
    {
        var (eventId, ticket, staff) = await EventWithTicketAsync();
        var early = DateTime.UtcNow.AddMinutes(-30);
        var late = DateTime.UtcNow.AddMinutes(-10);

        // Gate B (later scan) happens to upload FIRST.
        var fromB = await SyncAsync(staff, new CheckInSyncRequest(eventId, new[] { new OfflineScanDto(ticket.Code, late, "gate-b") }));
        fromB.Accepted.Should().Be(1);

        // Gate A uploads its EARLIER scan of the same ticket: it wins, and it's a conflict.
        var fromA = await SyncAsync(staff, new CheckInSyncRequest(eventId, new[] { new OfflineScanDto(ticket.Code, early, "gate-a") }));
        fromA.Conflicts.Should().Be(1);
        var itemA = fromA.Items.Single();
        itemA.ThisScanWon.Should().BeTrue();
        itemA.OtherDeviceId.Should().Be("gate-b");

        // B uploads again (retry): still a conflict, and B lost.
        var retryB = await SyncAsync(staff, new CheckInSyncRequest(eventId, new[] { new OfflineScanDto(ticket.Code, late, "gate-b") }));
        retryB.Items.Single().Result.Should().Be(SyncResult.Conflict);
        retryB.Items.Single().ThisScanWon.Should().BeFalse();
        retryB.Items.Single().OtherDeviceId.Should().Be("gate-a");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var checkIn = await db.CheckIns.AsNoTracking().SingleAsync(c => c.TicketId == ticket.Id);
        checkIn.DeviceId.Should().Be("gate-a");
        checkIn.ScannedAt.Should().BeCloseTo(early, TimeSpan.FromMilliseconds(1));
        (await db.Tickets.AsNoTracking().SingleAsync(t => t.Id == ticket.Id)).UsedAt.Should().BeCloseTo(early, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task OfflineScanOfTicketAlreadyScannedOnline_LaterOffline_IsConflictThatLoses()
    {
        var (eventId, ticket, staff) = await EventWithTicketAsync();
        (await ScanOnlineAsync(staff, ticket.Code, eventId)).Should().Be("Valid");

        var result = await SyncAsync(staff, new CheckInSyncRequest(eventId, new[] { new OfflineScanDto(ticket.Code, DateTime.UtcNow.AddSeconds(5), "gate-c") }));

        var item = result.Items.Single();
        item.Result.Should().Be(SyncResult.Conflict);
        item.ThisScanWon.Should().BeFalse();
        item.OtherDeviceId.Should().BeNull("the first scan came from an online gate");
    }

    [Fact]
    public async Task Sync_RejectsForgedAndWrongEventCodes_AndChecksPermission()
    {
        var (eventId, ticket, staff) = await EventWithTicketAsync();
        var (otherEventId, _, _) = await EventWithTicketAsync();

        var result = await SyncAsync(staff, new CheckInSyncRequest(eventId, new[]
        {
            new OfflineScanDto("TF1.not-a-real-ticket.sig", DateTime.UtcNow, "gate-a"),
            new OfflineScanDto(ticket.Code, DateTime.UtcNow, "gate-a"),
        }));
        result.Rejected.Should().Be(1);
        result.Accepted.Should().Be(1);
        result.Items[0].Result.Should().Be(SyncResult.Rejected);

        // This staff member isn't assigned to the other event.
        var forbidden = await staff.Client.PostAsJsonAsync("/api/checkin/sync",
            new CheckInSyncRequest(otherEventId, new[] { new OfflineScanDto(ticket.Code, DateTime.UtcNow, "gate-a") }));
        forbidden.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<LoggedInClient> StaffForAsync(Guid eventId)
    {
        var staff = await _factory.CreateLoggedInClientAsync(Roles.GateStaff);
        await _factory.AssignStaffAsync(eventId, staff.UserId);
        return staff;
    }

    private async Task<(Guid EventId, Ticket Ticket, LoggedInClient Staff)> EventWithTicketAsync()
    {
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        var buyer = await _factory.CreateUserAsync();
        var ticket = (await _factory.IssuePaidTicketsAsync(eventId, ticketTypeId, buyer, 1))[0];
        return (eventId, ticket, await StaffForAsync(eventId));
    }

    private static async Task<CheckInSyncResponse> SyncAsync(LoggedInClient staff, CheckInSyncRequest request)
    {
        var response = await staff.Client.PostAsJsonAsync("/api/checkin/sync", request);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CheckInSyncResponse>(JsonOptions))!;
    }

    private static async Task<string?> ScanOnlineAsync(LoggedInClient staff, string code, Guid eventId)
    {
        var response = await staff.Client.PostAsJsonAsync("/api/checkin", new { qrPayload = code, eventId });
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetString();
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };
}
