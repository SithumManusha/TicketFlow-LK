using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using TicketFlow.Domain.Constants;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.CheckIns;

/// <summary>
/// POST /api/checkin: a ticket gets in exactly once, fakes and wrong events are
/// rejected, and only staff assigned to the event (or its organizer / an admin) can scan.
/// </summary>
[Collection(ApiCollection.Name)]
public class CheckInTests
{
    private readonly TicketFlowApiFactory _factory;

    public CheckInTests(TicketFlowApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ValidTicket_ThenSameQrAgain_IsAlreadyUsed()
    {
        var gate = await GateAsync(ticketCount: 1);

        var first = await ScanAsync(gate.Staff, gate.Codes[0], gate.EventId);
        var second = await ScanAsync(gate.Staff, gate.Codes[0], gate.EventId);

        first.Result.Should().Be("Valid");
        first.TicketType.Should().Be("General");
        first.HolderName.Should().Be("Test User");
        second.Result.Should().Be("AlreadyUsed");
        second.UsedAt.Should().BeCloseTo(first.UsedAt!.Value, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task TenParallelScansOfOneTicket_ExactlyOneIsValid()
    {
        var gate = await GateAsync(ticketCount: 1);

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scans = Enumerable.Range(0, 10).Select(async _ =>
        {
            await start.Task;
            return await ScanAsync(gate.Staff, gate.Codes[0], gate.EventId);
        }).ToList();
        start.SetResult();
        var results = await Task.WhenAll(scans);

        results.Count(r => r.Result == "Valid").Should().Be(1);
        results.Count(r => r.Result == "AlreadyUsed").Should().Be(9);
    }

    [Fact]
    public async Task ForgedOrTamperedQr_IsInvalid()
    {
        var gate = await GateAsync(ticketCount: 1);
        var real = gate.Codes[0];
        var parts = real.Split('.');

        var forgedId = $"{parts[0]}.{Guid.NewGuid():N}.{parts[2]}";          // someone else's id, our signature
        var badSignature = $"{parts[0]}.{parts[1]}.AAAAAAAAAAAAAAAAAAAAAA";  // right id, made-up signature

        foreach (var code in new[] { forgedId, badSignature, "hello world", "" })
        {
            (await ScanAsync(gate.Staff, code, gate.EventId)).Result.Should().Be("Invalid");
        }

        // The real ticket was not touched by the attempts above.
        (await ScanAsync(gate.Staff, real, gate.EventId)).Result.Should().Be("Valid");
    }

    [Fact]
    public async Task TicketForAnotherEvent_IsWrongEvent()
    {
        var gate = await GateAsync(ticketCount: 1);
        var (otherEventId, _) = await _factory.CreatePublishedEventForAsync(gate.OrganizerId, capacity: 10);
        await _factory.AssignStaffAsync(otherEventId, gate.Staff.UserId);

        var response = await ScanAsync(gate.Staff, gate.Codes[0], otherEventId);

        response.Result.Should().Be("WrongEvent");
    }

    [Fact]
    public async Task StaffNotAssignedToEvent_IsNotAllowed()
    {
        var gate = await GateAsync(ticketCount: 1);
        var otherStaff = await _factory.CreateLoggedInClientAsync(Roles.GateStaff); // GateStaff, but not for this event

        var response = await ScanAsync(otherStaff, gate.Codes[0], gate.EventId);

        response.Result.Should().Be("NotAllowed");
        (await ScanAsync(gate.Staff, gate.Codes[0], gate.EventId)).Result.Should().Be("Valid"); // still unused
    }

    [Fact]
    public async Task Attendee_Is403()
    {
        var gate = await GateAsync(ticketCount: 1);
        var attendee = await _factory.CreateLoggedInClientAsync();

        var response = await attendee.Client.PostAsJsonAsync("/api/checkin", new { qrPayload = gate.Codes[0], eventId = gate.EventId });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task EventOrganizer_CanScan_AndSeesCount()
    {
        var organizer = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventForAsync(organizer.UserId, capacity: 10);
        var buyer = await _factory.CreateUserAsync();
        var tickets = await _factory.IssuePaidTicketsAsync(eventId, ticketTypeId, buyer, count: 3);

        (await ScanAsync(organizer, tickets[0].Code, eventId)).Result.Should().Be("Valid");
        (await ScanAsync(organizer, tickets[1].Code, eventId)).Result.Should().Be("Valid");

        var count = await organizer.Client.GetFromJsonAsync<CountForTest>($"/api/organizer/events/{eventId}/checkins/count");
        count!.CheckedIn.Should().Be(2);
        count.TicketsIssued.Should().Be(3);

        // Another organizer can't see this event's count.
        var otherOrganizer = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        (await otherOrganizer.Client.GetAsync($"/api/organizer/events/{eventId}/checkins/count")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ScannableEvents_ListsOnlyAssignedEvents()
    {
        var gate = await GateAsync(ticketCount: 1);

        var events = await gate.Staff.Client.GetFromJsonAsync<List<ScannableForTest>>("/api/checkin/events");

        events.Should().ContainSingle(e => e.Id == gate.EventId);
    }

    // ------------------------------------------------------------------ helpers

    private sealed record Gate(LoggedInClient Staff, Guid OrganizerId, Guid EventId, List<string> Codes);

    /// <summary>An event with paid tickets, and a gate-staff user assigned to it.</summary>
    private async Task<Gate> GateAsync(int ticketCount)
    {
        var organizerId = await _factory.CreateUserAsync();
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventForAsync(organizerId, capacity: 20);
        var buyer = await _factory.CreateUserAsync();
        var tickets = await _factory.IssuePaidTicketsAsync(eventId, ticketTypeId, buyer, ticketCount);

        var staff = await _factory.CreateLoggedInClientAsync(Roles.GateStaff);
        await _factory.AssignStaffAsync(eventId, staff.UserId);

        return new Gate(staff, organizerId, eventId, tickets.Select(t => t.Code).ToList());
    }

    private static async Task<ResponseForTest> ScanAsync(LoggedInClient scanner, string code, Guid eventId)
    {
        var response = await scanner.Client.PostAsJsonAsync("/api/checkin", new { qrPayload = code, eventId });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ResponseForTest>())!;
    }

    private sealed record ResponseForTest(string Result, string Message, string? TicketType, string? HolderName, DateTime? UsedAt);

    private sealed record CountForTest(Guid EventId, int CheckedIn, int TicketsIssued);

    private sealed record ScannableForTest(Guid Id, string Title);
}
