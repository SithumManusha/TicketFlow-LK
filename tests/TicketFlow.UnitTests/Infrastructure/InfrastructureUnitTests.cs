using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using TicketFlow.Application.Abstractions;
using TicketFlow.Domain.Entities;
using TicketFlow.Infrastructure.Payments;
using TicketFlow.Infrastructure.Storage;

namespace TicketFlow.UnitTests.Infrastructure;

/// <summary>Small Infrastructure classes that can be tested without a database.</summary>
public class InfrastructureUnitTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "tf-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    // ------------------------------------------------------------------ Stripe gateway

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2500, 250000)]
    [InlineData(1234.5, 123450)]
    [InlineData(0.01, 1)]
    public void ToMinorUnits_ConvertsRupeesToCents(decimal lkr, long expected)
    {
        StripePaymentGateway.ToMinorUnits(lkr).Should().Be(expected);
    }

    [Fact]
    public async Task Gateway_WithoutSecretKey_IsNotConfigured_AndRefusesToCallStripe()
    {
        var gateway = new StripePaymentGateway(Options.Create(new StripeOptions()));
        var order = Order.CreatePending(Guid.NewGuid(), Guid.NewGuid(), new[] { (Guid.NewGuid(), 1, 100m) }, DateTime.UtcNow);

        gateway.IsConfigured.Should().BeFalse();
        await FluentActions.Awaiting(() => gateway.CreateCheckoutSessionAsync(order, Array.Empty<CheckoutLine>(), "a@b.lk", DateTime.UtcNow.AddMinutes(31)))
            .Should().ThrowAsync<PaymentsNotConfiguredException>();
        await FluentActions.Awaiting(() => gateway.ExpireCheckoutSessionAsync("cs_x")).Should().ThrowAsync<PaymentsNotConfiguredException>();
        await FluentActions.Awaiting(() => gateway.RefundPaymentAsync("pi_x", "test")).Should().ThrowAsync<PaymentsNotConfiguredException>();
    }

    // ------------------------------------------------------------------ local file storage

    [Fact]
    public async Task LocalFileStorage_SavesServesUrlAndDeletes()
    {
        var storage = new LocalFileStorage(new FakeEnvironment(_tempRoot));

        var url = await storage.SaveAsync(new MemoryStream(new byte[] { 1, 2, 3 }), "events", "photo.png");

        url.Should().Be("/uploads/events/photo.png");
        var path = Path.Combine(_tempRoot, "wwwroot", "uploads", "events", "photo.png");
        File.ReadAllBytes(path).Should().Equal(1, 2, 3);

        await storage.DeleteAsync(url);
        File.Exists(path).Should().BeFalse();
    }

    [Fact]
    public async Task LocalFileStorage_NeverOverwrites()
    {
        var storage = new LocalFileStorage(new FakeEnvironment(_tempRoot));
        await storage.SaveAsync(new MemoryStream(new byte[] { 1 }), "events", "same.png");

        var again = () => storage.SaveAsync(new MemoryStream(new byte[] { 2 }), "events", "same.png");

        await again.Should().ThrowAsync<IOException>();
    }

    [Theory]
    [InlineData("events", "../evil.png")]
    [InlineData("../outside", "x.png")]
    public async Task LocalFileStorage_RejectsPathTricks(string folder, string fileName)
    {
        var storage = new LocalFileStorage(new FakeEnvironment(_tempRoot));

        var act = () => storage.SaveAsync(new MemoryStream(new byte[] { 1 }), folder, fileName);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task LocalFileStorage_DeleteIgnoresUrlsOutsideUploads()
    {
        Directory.CreateDirectory(_tempRoot);
        var secret = Path.Combine(_tempRoot, "appsettings.json");
        await File.WriteAllTextAsync(secret, "{}");
        var storage = new LocalFileStorage(new FakeEnvironment(_tempRoot));

        await storage.DeleteAsync("/uploads/../../appsettings.json");
        await storage.DeleteAsync("https://example.com/image.png");
        await storage.DeleteAsync("");

        File.Exists(secret).Should().BeTrue();
    }

    /// <summary>Just enough of IWebHostEnvironment for LocalFileStorage.</summary>
    private sealed class FakeEnvironment : IWebHostEnvironment
    {
        public FakeEnvironment(string root)
        {
            ContentRootPath = root;
        }

        public string WebRootPath { get; set; } = null!; // null on purpose: storage falls back to ContentRoot/wwwroot
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "Tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; }
        public string EnvironmentName { get; set; } = "Testing";
    }
}
