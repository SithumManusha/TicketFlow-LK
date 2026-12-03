using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Application.Auth;
using TicketFlow.Application.Bookings;
using TicketFlow.Application.Common;
using TicketFlow.Domain.Enums;
using TicketFlow.Infrastructure.Identity;
using TicketFlow.IntegrationTests.Infrastructure;
using Xunit.Abstractions;

namespace TicketFlow.IntegrationTests.Bookings;

/// <summary>
/// THE important tests: many buyers at the same moment must never get more seats
/// than exist. They run against a real PostgreSQL (Docker) with real parallel
/// transactions, exactly like production.
/// </summary>
[Collection(ApiCollection.Name)]
public class OversellTests
{
    private readonly TicketFlowApiFactory _factory;
    private readonly ITestOutputHelper _output;

    public OversellTests(TicketFlowApiFactory factory, ITestOutputHelper output)
    {
        _factory = factory;
        _output = output;
    }

    [Fact]
    public async Task Reserve_50ParallelBuyers_5Seats_ExactlyFiveSucceed()
    {
        // Arrange: 5 seats, 50 different buyers.
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 5);
        var buyers = await _factory.CreateUsersAsync(50);

        // Act: all 50 call ReserveAsync at the same moment.
        var results = await RunInParallelAsync(buyers, userId => new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 1) }));

        // Assert: exactly 5 winners, everyone else gets a clean 409, nobody crashes.
        results.Count(r => r.Succeeded).Should().Be(5);
        results.Count(r => !r.Succeeded && r.ErrorType == ErrorType.Conflict).Should().Be(45);

        var row = await _factory.GetTicketTypeAsync(ticketTypeId);
        row.Held.Should().Be(5);
        (row.Sold + row.Held).Should().Be(5);
        row.Available.Should().Be(0);
        (await _factory.CountOrdersAsync(eventId)).Should().Be(5);

        _output.WriteLine($"Failure messages: {string.Join(" | ", results.Where(r => !r.Succeeded).Select(r => r.Errors[0]).Distinct())}");
    }

    [Fact]
    public async Task Reserve_BigRush_90Buyers30Seats_EveryoneGetsAFinalAnswer_NoTooBusy()
    {
        // The k6 spike test found that with hundreds of buyers on ONE ticket type, purely
        // optimistic retries kept losing and many buyers got "too busy, try again" while
        // seats were still left. Retries now lock the row and queue up instead, so every
        // buyer gets a real answer: a seat, or "sold out".
        var (eventId, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 30);
        var buyers = await _factory.CreateUsersAsync(90); // stays under the test Postgres limit of 100 connections

        var results = await RunInParallelAsync(buyers, _ => new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 1) }));

        results.Count(r => r.Succeeded).Should().Be(30);
        var failures = results.Where(r => !r.Succeeded).ToList();
        failures.Should().HaveCount(60).And.OnlyContain(r => r.ErrorType == ErrorType.Conflict);
        failures.Should().NotContain(r => r.Errors[0].Contains("try again"), "retries queue on a row lock instead of giving up");

        var row = await _factory.GetTicketTypeAsync(ticketTypeId);
        (row.Sold + row.Held).Should().Be(30);
        (await _factory.CountOrdersAsync(eventId)).Should().Be(30);
    }

    [Fact]
    public async Task Reserve_MixedQuantities_NeverExceedsCapacity()
    {
        // Arrange: 10 seats, 30 buyers who each want 1, 2 or 3 seats.
        var (_, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        var buyers = await _factory.CreateUsersAsync(30);
        var random = new Random(42); // fixed seed = same quantities every run
        var wanted = buyers.ToDictionary(id => id, _ => random.Next(1, 4));

        // Act
        var results = await RunInParallelAsync(buyers, userId => new ReserveRequest(new[] { new ReserveItem(ticketTypeId, wanted[userId]) }));

        // Assert
        var soldSeats = results.Where(r => r.Succeeded).Sum(r => r.Value!.Items.Sum(i => i.Quantity));
        soldSeats.Should().BeLessThanOrEqualTo(10);
        results.Where(r => !r.Succeeded).Should().OnlyContain(r => r.ErrorType == ErrorType.Conflict);

        var row = await _factory.GetTicketTypeAsync(ticketTypeId);
        row.Held.Should().Be(soldSeats);
        row.Available.Should().BeGreaterThanOrEqualTo(0);

        _output.WriteLine($"Seats held: {soldSeats}/10 by {results.Count(r => r.Succeeded)} buyers");
    }

    [Fact]
    public async Task Cancel_ReleasesSeats_ThenParallelBuyersCanTakeThem()
    {
        var (_, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 5);
        var firstBuyer = await _factory.CreateUserAsync();

        // Reserve 3 of 5, then cancel.
        using (var scope = _factory.Services.CreateScope())
        {
            var bookings = scope.ServiceProvider.GetRequiredService<IBookingService>();
            var reserved = await bookings.ReserveAsync(firstBuyer, new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 3) }));
            reserved.Succeeded.Should().BeTrue();
            (await _factory.GetTicketTypeAsync(ticketTypeId)).Available.Should().Be(2);

            var cancelled = await bookings.CancelAsync(firstBuyer, reserved.Value!.Id);
            cancelled.Succeeded.Should().BeTrue();
        }

        (await _factory.GetTicketTypeAsync(ticketTypeId)).Available.Should().Be(5);

        // 5 parallel buyers of 1 seat: all must succeed.
        var buyers = await _factory.CreateUsersAsync(5);
        var results = await RunInParallelAsync(buyers, _ => new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 1) }));

        results.Should().OnlyContain(r => r.Succeeded);
        var row = await _factory.GetTicketTypeAsync(ticketTypeId);
        row.Held.Should().Be(5);
        row.Available.Should().Be(0);
    }

    [Fact]
    public async Task Http_TwoUsersRaceForLastSeat_One201AndOne409()
    {
        var (_, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 1);
        var client1 = (await _factory.CreateLoggedInClientAsync()).Client;
        var client2 = (await _factory.CreateLoggedInClientAsync()).Client;
        var body = new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 1) });

        // Both POST /api/orders at the same moment.
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new[] { client1, client2 }.Select(async client =>
        {
            await gate.Task;
            return await client.PostAsJsonAsync("/api/orders", body);
        }).ToList();
        gate.SetResult();
        var responses = await Task.WhenAll(requests);

        responses.Select(r => r.StatusCode).Should().BeEquivalentTo(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict });
        var created = responses.Single(r => r.StatusCode == HttpStatusCode.Created);
        created.Headers.Location.Should().NotBeNull();
        var order = await created.Content.ReadFromJsonAsync<OrderDtoForTest>();
        order!.Status.Should().Be("Pending");

        var conflict = responses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        (await conflict.Content.ReadAsStringAsync()).Should().Contain("Only 0 tickets left");
    }

    [Fact]
    public async Task SameUser_SecondPendingOrderForSameEvent_Is409()
    {
        var (_, ticketTypeId) = await _factory.CreatePublishedEventAsync(capacity: 10);
        var buyer = await _factory.CreateUserAsync();

        using var scope = _factory.Services.CreateScope();
        var bookings = scope.ServiceProvider.GetRequiredService<IBookingService>();

        var first = await bookings.ReserveAsync(buyer, new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 1) }));
        var second = await bookings.ReserveAsync(buyer, new ReserveRequest(new[] { new ReserveItem(ticketTypeId, 1) }));

        first.Succeeded.Should().BeTrue();
        first.Value!.Status.Should().Be(OrderStatus.Pending);
        second.Succeeded.Should().BeFalse();
        second.ErrorType.Should().Be(ErrorType.Conflict);
        second.Errors[0].Should().Contain("already have a pending order");
        (await _factory.GetTicketTypeAsync(ticketTypeId)).Held.Should().Be(1);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Runs ReserveAsync for every buyer at (almost) exactly the same time.
    /// Each buyer gets its OWN DI scope = its own DbContext and DB connection,
    /// just like separate HTTP requests in production. A TaskCompletionSource acts
    /// as a starting gate: every task is created and waiting first, then we open
    /// the gate and they all run together.
    /// </summary>
    private async Task<Result<OrderDto>[]> RunInParallelAsync(IEnumerable<Guid> buyers, Func<Guid, ReserveRequest> requestFor)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = buyers.Select(userId => Task.Run(async () =>
        {
            using var scope = _factory.Services.CreateScope();
            var bookings = scope.ServiceProvider.GetRequiredService<IBookingService>();
            var request = requestFor(userId);
            await gate.Task;
            return await bookings.ReserveAsync(userId, request);
        })).ToList();

        await Task.Delay(100); // let every task reach the gate
        gate.SetResult();      // GO!
        return await Task.WhenAll(tasks); // any unexpected exception would fail the test here
    }

    /// <summary>Status comes back as text ("Pending") in JSON, so read it as a string here.</summary>
    private sealed record OrderDtoForTest(Guid Id, string Status, decimal TotalLkr);
}
