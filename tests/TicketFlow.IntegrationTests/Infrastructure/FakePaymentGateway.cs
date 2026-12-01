using System.Collections.Concurrent;
using TicketFlow.Application.Abstractions;
using TicketFlow.Domain.Entities;

namespace TicketFlow.IntegrationTests.Infrastructure;

/// <summary>
/// Stands in for Stripe during tests: never touches the network, and RECORDS every
/// call so tests can check "a session was created once", "a refund was requested".
/// Thread-safe (ConcurrentBag) because tests call the API in parallel.
/// </summary>
public sealed class FakePaymentGateway : IPaymentGateway
{
    public sealed record CreatedSession(Guid OrderId, string SessionId, IReadOnlyList<CheckoutLine> Lines, string Email, DateTime ExpiresAtUtc);

    public ConcurrentBag<CreatedSession> CreatedSessions { get; } = new();
    public ConcurrentBag<string> ExpiredSessions { get; } = new();
    public ConcurrentBag<(string PaymentIntentId, string Reason)> Refunds { get; } = new();

    /// <summary>Tests can flip this to simulate "no Stripe key configured".</summary>
    public bool IsConfigured { get; set; } = true;

    public Task<CheckoutSession> CreateCheckoutSessionAsync(
        Order order, IReadOnlyList<CheckoutLine> lines, string customerEmail, DateTime expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            throw new PaymentsNotConfiguredException();
        }

        var sessionId = $"cs_test_{Guid.NewGuid():N}";
        CreatedSessions.Add(new CreatedSession(order.Id, sessionId, lines, customerEmail, expiresAtUtc));
        return Task.FromResult(new CheckoutSession(sessionId, $"https://checkout.stripe.test/pay/{sessionId}", expiresAtUtc));
    }

    public Task ExpireCheckoutSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        ExpiredSessions.Add(sessionId);
        return Task.CompletedTask;
    }

    public Task RefundPaymentAsync(string paymentIntentId, string reason, CancellationToken cancellationToken = default)
    {
        Refunds.Add((paymentIntentId, reason));
        return Task.CompletedTask;
    }
}
