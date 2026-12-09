using ArmHelper.Core.Services;
using ArmHelper.Core.Models;
using Xunit;

namespace ArmHelper.Tests;

public class NameMatcherTests
{
    static readonly CatalogItem[] Atb =
    {
        new("Напій 0,5 л Coca-Cola безалкoгoльний сильнoгазoваний", 35.30m, "u1", false),
        new("Напій 0,5 л Coca-Cola Zero безалкoгoльний сильнoгазoваний", 35.30m, "u2", false),
        new("Напій 1,5 л Coca-Cola безалкoгoльний сильнoгазoваний", 62.90m, "u3", false),
        new("Молоко 2,5% 900 г Яготинське ультрапастеризоване", 44.90m, "u4", false),
        new("Молоко 2,5% 900 г Галичина пастеризоване", 42.10m, "u5", false),
        new("Банани ваг.", 59.90m, "u6", true),
    };

    [Fact]
    public void CyrillicBrandMatchesLatin()
    {
        var m = new NameMatcher.Index(Atb).Find("-Напій сильногаз.*Кока-кола* 0.5л.");
        Assert.Equal("u1", m!.Value.item.Url);
    }

    [Fact]
    public void DifferentSizeNeverMatches() =>
        Assert.Null(new NameMatcher.Index(Atb).Find("Напій Кока-кола 2 л"));

    [Fact]
    public void BrandDecides()
    {
        var m = new NameMatcher.Index(Atb).Find("Молоко Яготинське 2.5% 900г");
        Assert.Equal("u4", m!.Value.item.Url);
    }

    [Fact]
    public void AmbiguousIsSkipped() =>
        Assert.Null(new NameMatcher.Index(Atb).Find("Молоко 2,5% 900 г"));

    [Fact]
    public void WeightGoodsAreIgnored() => Assert.Null(new NameMatcher.Index(Atb).Find("Банани ваг."));

    static readonly CatalogItem[] More =
    {
        new("Чай (25 ф/п х 2г) Batik Gold чорний байховий цейлонський", 46.8m, "b1", false),
        new("Пивo 4х0,48л Staropramen НАБІР з/б", 212.9m, "b2", false),
        new("Йогурт 300г Галичина Полуниця 2,2%", 37.3m, "b3", false),
        new("Консерви 240 г Ризьке золото Шпроти в олії", 158.3m, "b4", false),
        new("Напій 0,5л NON STOP безалкогольний енергетичний сильногазований", 45.3m, "b5", false),
        new("Молоко 900 г Простоквашино 2,5%", 40m, "b6", false),
        new("Молоко 900 г Ферма 2,5%", 41m, "b7", false),
        new("Сік 1 л Сандора апельсиновий", 60m, "b8", false),
        new("Борошно 2 кг Розумний вибір пшеничне", 41.9m, "b9", false),
    };

    [Fact]
    public void ChainOwnLabelNeedsSameLabel()
    {
        Assert.Null(new NameMatcher.Index(More).Find("Борошно пшеничне ТМ Літа 2 кг"));
        Assert.Equal("b9", new NameMatcher.Index(More).Find("Борошно Розумний вибір пшеничне 2кг")!.Value.item.Url);
    }

    [Theory]
    [InlineData("йогурт галичина")]                                   // немає фасування
    [InlineData("Чай Greenfield 25х2г Golden Ceylon Цейлонський")]    // інша марка
    [InlineData("Пиво Старопрамен 0,48 л")]                           // одна банка проти набору з 4
    [InlineData("Йогурт Галичина полуниця 1,5% 300г")]                // інша жирність
    [InlineData("Консерва Ризьке Золото Сардіна в олії ж/б 240гр")]   // інша риба
    [InlineData("Напій безалкогольний енергетичний DRAGON 0.5л.")]    // інша марка
    public void WrongPairsAreRejected(string ours) => Assert.Null(new NameMatcher.Index(More).Find(ours));

    [Fact]
    public void RightPairStillMatches()
    {
        var m = new NameMatcher.Index(More).Find("Напій безалкогольний  енергетичний газ Non Stop Original 0.5л ж/б");
        Assert.Equal("b5", m!.Value.item.Url);
    }

    [Fact]
    public void Sizes()
    {
        Assert.Equal((500m, "ml"), NameMatcher.Size("Пиво 0.5л."));
        Assert.Equal((500m, "ml"), NameMatcher.Size("Напій 0,5 л Coca-Cola"));
        Assert.Equal((1000m, "g"), NameMatcher.Size("Цукор 1 кг"));
    }

    [Fact]
    public void Skeleton() => Assert.Equal(NameMatcher.Skeleton("Кока"), NameMatcher.Skeleton("Coca"));
}

public class SecretStoreTests
{
    [Fact]
    public void RoundTripInWindowsCredentialManager()
    {
        const string name = "unit-test-roundtrip";
        SecretStore.Save(name, "ключ-123");
        Assert.Equal("ключ-123", SecretStore.Load(name));
        SecretStore.Delete(name);
        Assert.Null(SecretStore.Load(name));
    }
}

public class ChainNameTests
{
    static Product P(string name) => new("4820000000017", name, 10, 20, 1, false, "");
    static MarketPrice M(string chain, string title) => new("4820000000017", chain, title, 20, "", DateTime.Now);

    [Fact]
    public void ShortNameGetsChainName()
    {
        var s = NameAdvisor.CheckAll(new[] { P("йогурт галичина") }, new[] { M(Chains.Silpo, "Йогурт Галичина полуниця 2,2% 300г") }).Single();
        Assert.Equal("Йогурт Галичина полуниця 2,2% 300 г", s.Suggested);
        Assert.True(s.Issues.HasFlag(NameIssue.FromChain));
    }

    [Fact]
    public void RussianNameGetsChainName()
    {
        var s = NameAdvisor.CheckAll(new[] { P("Напиток безалкогольный сильногазированный Фанта 0,5 л") },
            new[] { M(Chains.Novus, "Напій Fanta Апельсин безалкогольний сильногазований 0,5л") }).Single();
        Assert.StartsWith("Напій Fanta", s.Suggested);
    }

    [Fact]
    public void GoodNameIsKept() =>
        Assert.Empty(NameAdvisor.CheckAll(new[] { P("Йогурт Галичина полуниця 2,2% 300 г") },
            new[] { M(Chains.Silpo, "Йогурт «Галичина» з полуницею 2,2% 300 г") }));

    [Fact]
    public void AtbIsNotUsedForNames() =>
        Assert.Empty(NameAdvisor.CheckAll(new[] { P("йогурт галичина") }, new[] { M(Chains.Atb, "Йогурт 300г Галичина Полуниця 2,2%") }));
}
