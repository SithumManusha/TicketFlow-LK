using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Application.Abstractions;
using TicketFlow.Application.Tickets;
using TicketFlow.Domain.Constants;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Persistence;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Tickets;

/// <summary>Giving a ticket to someone else: rules, the dead old QR, and the double-transfer race.</summary>
[Collection(ApiCollection.Name)]
public class TicketTransferTests
{
    private readonly TicketFlowApiFactory _factory;

    public TicketTransferTests(TicketFlowApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Transfer_OldQrIsRejectedAtTheGate_NewOwnerGetsWorkingTicket()
    {
        var (owner, eventId, ticket) = await OwnerWithTicketAsync();
        var friend = await _factory.CreateLoggedInClientAsync();

        var response = await owner.Client.PostAsJsonAsync($"/api/me/tickets/{ticket.Id}/transfer", new TransferTicketRequest(friend.Email.ToUpperInvariant()));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<TransferResultDto>();

        // The friend now owns a new ticket with a different, valid code.
        var friendTickets = await friend.Client.GetFromJsonAsync<List<JsonElement>>("/api/me/tickets");
        friendTickets.Should().ContainSingle(t => t.GetProperty("id").GetGuid() == result!.NewTicketId);
        var newTicket = await LoadTicketAsync(result!.NewTicketId);
        newTicket.Code.Should().NotBe(ticket.Code);
        newTicket.TransferredFromTicketId.Should().Be(ticket.Id);
        newTicket.TransferCount.Should().Be(1);
        _factory.Services.GetRequiredService<IQrSigner>().TryVerify(newTicket.Code, out var verified).Should().BeTrue();
        verified.Should().Be(newTicket.Id);

        // At the gate: old QR -> Invalid "Ticket was transferred"; new QR -> Valid.
        var staff = await _factory.CreateLoggedInClientAsync(Roles.GateStaff);
        await _factory.AssignStaffAsync(eventId, staff.UserId);
        var oldScan = await ScanAsync(staff, ticket.Code, eventId);
        oldScan.GetProperty("result").GetString().Should().Be("Invalid");
        oldScan.GetProperty("message").GetString().Should().Be("Ticket was transferred");
        (await ScanAsync(staff, newTicket.Code, eventId)).GetProperty("result").GetString().Should().Be("Valid");

        // Both people got an email.
        _factory.Emails.Sent.Should().Contain(m => m.To == friend.Email && m.Subject.Contains("You received a ticket"));
        _factory.Emails.Sent.Should().Contain(m => m.To == owner.Email && m.Subject.Contains("was transferred"));
    }

    [Fact]
    public async Task TwoTransfersAtTheSameTime_OnlyOneSucceeds()
    {
        var (owner, _, ticket) = await OwnerWithTicketAsync();
        var a = await _factory.CreateLoggedInClientAsync();
        var b = await _factory.CreateLoggedInClientAsync();

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new[] { a.Email, b.Email, a.Email, b.Email }.Select(async email =>
        {
            await start.Task;
            using var scope = _factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ITicketService>()
                .TransferAsync(owner.UserId, ticket.Id, new TransferTicketRequest(email));
        }).ToList();
        start.SetResult();
        var results = await Task.WhenAll(calls);

        results.Count(r => r.Succeeded).Should().Be(1);
        using var check = _factory.Services.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Tickets.CountAsync(t => t.TransferredFromTicketId == ticket.Id)).Should().Be(1, "only one new ticket may exist");
    }

    [Fact]
    public async Task UnknownOrUnconfirmedRecipient_IsGeneric404()
    {
        var (owner, _, ticket) = await OwnerWithTicketAsync();
        var unconfirmed = await _factory.CreateUserAsync();
        string unconfirmedEmail;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == unconfirmed);
            user.EmailConfirmed = false;
            await db.SaveChangesAsync();
            unconfirmedEmail = user.Email!;
        }

        var unknown = await owner.Client.PostAsJsonAsync($"/api/me/tickets/{ticket.Id}/transfer", new TransferTicketRequest("nobody-here@test.lk"));
        var notConfirmed = await owner.Client.PostAsJsonAsync($"/api/me/tickets/{ticket.Id}/transfer", new TransferTicketRequest(unconfirmedEmail));

        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
        notConfirmed.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var detailA = (await unknown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        var detailB = (await notConfirmed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString();
        detailA.Should().Be(detailB, "both cases must look the same");
    }

    [Fact]
    public async Task ATicket_CanBeTransferredAtMostTwice()
    {
        var (owner, _, ticket) = await OwnerWithTicketAsync();
        var b = await _factory.CreateLoggedInClientAsync();
        var c = await _factory.CreateLoggedInClientAsync();
        var d = await _factory.CreateLoggedInClientAsync();

        var first = await (await owner.Client.PostAsJsonAsync($"/api/me/tickets/{ticket.Id}/transfer", new TransferTicketRequest(b.Email))).Content.ReadFromJsonAsync<TransferResultDto>();
        var second = await (await b.Client.PostAsJsonAsync($"/api/me/tickets/{first!.NewTicketId}/transfer", new TransferTicketRequest(c.Email))).Content.ReadFromJsonAsync<TransferResultDto>();
        var third = await c.Client.PostAsJsonAsync($"/api/me/tickets/{second!.NewTicketId}/transfer", new TransferTicketRequest(d.Email));

        third.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await third.Content.ReadAsStringAsync()).Should().Contain("at most 2 times");
    }

    [Fact]
    public async Task UsedTicket_OrSomeoneElsesTicket_CannotBeTransferred()
    {
        var (owner, _, ticket) = await OwnerWithTicketAsync();
        var stranger = await _factory.CreateLoggedInClientAsync();

        (await stranger.Client.PostAsJsonAsync($"/api/me/tickets/{ticket.Id}/transfer", new TransferTicketRequest(owner.Email)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Tickets.Where(t => t.Id == ticket.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TicketStatus.Used));
        }

        (await owner.Client.PostAsJsonAsync($"/api/me/tickets/{ticket.Id}/transfer", new TransferTicketRequest(stranger.Email)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task StartedEvent_CannotTransfer()
    {
        var owner = await _factory.CreateLoggedInClientAsync();
        var organizer = await _factory.CreateUserAsync();
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventForAsync(organizer, capacity: 5, startsAt: DateTime.UtcNow.AddDays(1));
        var ticket = (await _factory.IssuePaidTicketsAsync(eventId, ticketTypeId, owner.UserId, 1))[0];
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Events.Where(e => e.Id == eventId).ExecuteUpdateAsync(s => s.SetProperty(e => e.StartsAt, DateTime.UtcNow.AddMinutes(-5)));
        }
        var friend = await _factory.CreateLoggedInClientAsync();

        var response = await owner.Client.PostAsJsonAsync($"/api/me/tickets/{ticket.Id}/transfer", new TransferTicketRequest(friend.Email));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<(LoggedInClient Owner, Guid EventId, TicketFlow.Domain.Entities.Ticket Ticket)> OwnerWithTicketAsync()
    {
        var owner = await _factory.CreateLoggedInClientAsync();
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        var ticket = (await _factory.IssuePaidTicketsAsync(eventId, ticketTypeId, owner.UserId, 1))[0];
        return (owner, eventId, ticket);
    }

    private async Task<TicketFlow.Domain.Entities.Ticket> LoadTicketAsync(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Tickets.AsNoTracking().SingleAsync(t => t.Id == id);
    }

    private static async Task<JsonElement> ScanAsync(LoggedInClient staff, string code, Guid eventId)
    {
        var response = await staff.Client.PostAsJsonAsync("/api/checkin", new { qrPayload = code, eventId });
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
