using ArmHelper.Core;
using ArmHelper.Core.Models;
using ArmHelper.Core.Services;
using Xunit;

namespace ArmHelper.Tests;

public class EanTests
{
    [Theory]
    [InlineData("4820045706899", true)]
    [InlineData("96012345", true)]
    [InlineData("2999300048752", false)] // внутрішній ваговий код магазину
    [InlineData("0001234567890", false)]
    [InlineData("12345", false)]
    [InlineData("48200457068AB", false)]
    [InlineData("", false)]
    public void RetailEan(string code, bool expected) => Assert.Equal(expected, Ean.IsRetailEan(code));

    [Fact]
    public void LeadingZerosAreIgnored() => Assert.True(Ean.Same("04820045706899", "4820045706899"));
}

public class PriceAdvisorTests
{
    static Product P(decimal price, decimal cost = 0, bool weight = false) =>
        new("4820000000001", "Тест", cost, price, 1, weight, "");

    static Dictionary<string, MarketPrice> M(params (string chain, decimal price)[] xs) =>
        xs.ToDictionary(x => x.chain, x => new MarketPrice("4820000000001", x.chain, "", x.price, "", DateTime.Now));

    [Theory]
    [InlineData(42.37, 41.90)]
    [InlineData(42.95, 42.90)]
    [InlineData(42.90, 42.90)]
    [InlineData(100.00, 99.90)]
    public void Round90(decimal x, decimal expected) => Assert.Equal(expected, PriceAdvisor.Round90(x));

    [Fact]
    public void SuggestsLowerWhenWeAreMoreExpensive()
    {
        // середня 42,375 → −1 ₴ → 41,375 → 40,90
        var s = new PriceAdvisor().Suggest(P(46.90m, 30m),
            M((Chains.Silpo, 44.50m), (Chains.Metro, 41.20m), (Chains.Novus, 43.90m), (Chains.Atb, 39.90m)));
        Assert.NotNull(s);
        Assert.Equal(SuggestionKind.WeAreHigher, s!.Kind);
        Assert.Equal(40.90m, s.Suggested);
        Assert.StartsWith("Дорожче за всі мережі", s.Reason);
    }

    [Fact]
    public void NeverBelowCostPlusMarkup()
    {
        // середня 41 → 39,90, але закупка 38 + 10% = 41,80
        var s = new PriceAdvisor().Suggest(P(46.90m, 38m), M((Chains.Silpo, 41m)));
        Assert.Equal(41.80m, s!.Suggested);
        Assert.Contains("закупка", s.Reason);
    }

    [Fact]
    public void SuggestsRaiseWhenAllChainsAreMoreExpensive()
    {
        var s = new PriceAdvisor().Suggest(P(31.90m, 20m), M((Chains.Silpo, 36.50m), (Chains.Metro, 34.80m)));
        Assert.Equal(SuggestionKind.CanRaise, s!.Kind);
        Assert.Equal(33.90m, s.Suggested); // середня 35,65 → 34,65 → 33,90
    }

    [Fact]
    public void RaiseNeverAboveCheapestChain()
    {
        var s = new PriceAdvisor().Suggest(P(20m, 10m), M((Chains.Silpo, 22.50m), (Chains.Metro, 60m)));
        Assert.Equal(21.90m, s!.Suggested);
    }

    [Fact]
    public void WarnsWhenFoundOnlyByName()
    {
        Assert.Contains("лише за назвою", new PriceAdvisor().Suggest(P(50m, 20m), M((Chains.Fora, 40m), (Chains.Atb, 41m)))!.Reason);
        Assert.DoesNotContain("лише за назвою", new PriceAdvisor().Suggest(P(50m, 20m), M((Chains.Fora, 40m), (Chains.Silpo, 41m)))!.Reason);
    }

    [Fact]
    public void NoSuggestionForSmallDifference() =>
        Assert.Null(new PriceAdvisor().Suggest(P(41.90m, 20m), M((Chains.Silpo, 43m))));

    [Fact]
    public void NoSuggestionForWeightGoods() =>
        Assert.Null(new PriceAdvisor().Suggest(P(99m, 20m, weight: true), M((Chains.Silpo, 50m))));

    [Fact]
    public void NoSuggestionWhenBetweenMinAndAverage() =>
        Assert.Null(new PriceAdvisor().Suggest(P(40m, 20m), M((Chains.Silpo, 39m), (Chains.Metro, 50m))));
}
