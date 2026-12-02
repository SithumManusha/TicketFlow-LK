using FluentAssertions;
using TicketFlow.Application.Promotions;
using TicketFlow.Domain.Entities;
using TicketFlow.Domain.Exceptions;

namespace TicketFlow.UnitTests.Promotions;

/// <summary>Rules of PromoCode (discount maths, limits, date window) and Order.ApplyPromo.</summary>
public class PromoCodeTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    private static PromoCode Percent(int pct, int? maxUses = null, DateTime? from = null, DateTime? to = null, bool active = true) =>
        PromoCode.Create(Guid.NewGuid(), "save", pct, null, maxUses, from, to, active, Now);

    private static PromoCode Amount(decimal lkr) =>
        PromoCode.Create(Guid.NewGuid(), "flat", null, lkr, null, null, null, true, Now);

    [Theory]
    [InlineData("  earlyBird ", "EARLYBIRD")]
    [InlineData("vesak-25", "VESAK-25")]
    public void Create_NormalizesCodeToUpperCase(string input, string stored)
    {
        PromoCode.Create(Guid.NewGuid(), input, 10, null, null, null, null, true, Now).Code.Should().Be(stored);
    }

    [Fact]
    public void Create_RejectsBothOrNeitherDiscount()
    {
        var both = () => PromoCode.Create(Guid.NewGuid(), "X", 10, 100m, null, null, null, true, Now);
        var neither = () => PromoCode.Create(Guid.NewGuid(), "X", null, null, null, null, null, true, Now);
        both.Should().Throw<ArgumentException>();
        neither.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void Create_RejectsPercentOutOfRange(int pct)
    {
        var act = () => Percent(pct);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(10, 3000, 300)]
    [InlineData(15, 3333.33, 500)]     // 499.9995 rounds to 500.00
    [InlineData(100, 2500, 2500)]
    [InlineData(33, 1000.10, 330.03)]  // 330.033 -> 330.03
    public void DiscountFor_Percent_RoundsToCents(int pct, decimal subtotal, decimal expected)
    {
        Percent(pct).DiscountFor(subtotal).Should().Be(expected);
    }

    [Fact]
    public void DiscountFor_Amount_NeverMoreThanSubtotal()
    {
        Amount(500m).DiscountFor(3000m).Should().Be(500m);
        Amount(5000m).DiscountFor(3000m).Should().Be(3000m);
    }

    [Fact]
    public void Redeem_StopsAtMaxUses_AndReleaseGivesUseBack()
    {
        var promo = Percent(10, maxUses: 2);
        promo.Redeem();
        promo.Redeem();
        promo.IsUsedUp.Should().BeTrue();

        var third = () => promo.Redeem();
        third.Should().Throw<InvalidStateException>().WithMessage("*fully used*");

        promo.ReleaseUse();
        promo.UsedCount.Should().Be(1);
        promo.Redeem(); // usable again
        promo.UsedCount.Should().Be(2);
    }

    [Fact]
    public void ReleaseUse_NeverGoesBelowZero()
    {
        var promo = Percent(10);
        promo.ReleaseUse();
        promo.UsedCount.Should().Be(0);
    }

    [Fact]
    public void WhyNotUsable_ChecksActiveAndDateWindow()
    {
        Percent(10).WhyNotUsable(Now).Should().BeNull();
        Percent(10, active: false).WhyNotUsable(Now).Should().Contain("not active");
        Percent(10, from: Now.AddDays(1)).WhyNotUsable(Now).Should().Contain("not valid yet");
        Percent(10, to: Now.AddMinutes(-1)).WhyNotUsable(Now).Should().Contain("expired");
    }

    [Fact]
    public void Update_CannotLowerMaxUsesBelowUsedCount()
    {
        var promo = Percent(10, maxUses: 5);
        promo.Redeem();
        promo.Redeem();

        var act = () => promo.Update(10, null, maxUses: 1, null, null, true);
        act.Should().Throw<InvalidStateException>();
    }

    [Fact]
    public void Order_ApplyPromo_KeepsSubtotalDiscountAndTotal()
    {
        var order = Order.CreatePending(Guid.NewGuid(), Guid.NewGuid(), new[] { (Guid.NewGuid(), 2, 1500m) }, Now);
        var promo = Percent(20);

        order.ApplyPromo(promo);

        order.SubtotalLkr.Should().Be(3000m);
        order.DiscountLkr.Should().Be(600m);
        order.TotalLkr.Should().Be(2400m);
        order.PromoCode.Should().Be("SAVE");
        order.PromoCodeId.Should().Be(promo.Id);
        order.IsFree.Should().BeFalse();

        var twice = () => order.ApplyPromo(promo);
        twice.Should().Throw<InvalidStateException>();
    }

    [Fact]
    public void Order_HundredPercent_IsFree()
    {
        var order = Order.CreatePending(Guid.NewGuid(), Guid.NewGuid(), new[] { (Guid.NewGuid(), 1, 1500m) }, Now);
        order.ApplyPromo(Percent(100));
        order.IsFree.Should().BeTrue();
        order.TotalLkr.Should().Be(0m);
    }

    [Theory]
    [InlineData("SAVE10", 10, null, true)]
    [InlineData("has space", 10, null, false)]
    [InlineData("SAVE", 10, 100.0, false)]   // both discounts
    [InlineData("SAVE", null, null, false)]  // neither
    [InlineData("", 10, null, false)]
    public void Validator_ChecksCodeAndDiscount(string code, int? pct, double? amount, bool valid)
    {
        var request = new PromoCodeRequest(code, pct, (decimal?)amount, null, null, null);
        new PromoCodeRequestValidator().Validate(request).IsValid.Should().Be(valid);
    }
}
