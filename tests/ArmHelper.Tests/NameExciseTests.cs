using ArmHelper.Core.Models;
using ArmHelper.Core.Services;
using Xunit;

namespace ArmHelper.Tests;

public class NameAdvisorTests
{
    static Product P(string name, string code = "4820000000001") => new(code, name, 10, 20, 1, false, "");

    [Theory]
    [InlineData("МОЛОКО 2.5% 900ГР", "Молоко 2,5% 900 г")]
    [InlineData("-Вафельний кошик 38г", "Вафельний кошик 38 г")]
    [InlineData("Шоколад молочний  90 г", "Шоколад молочний 90 г")]
    [InlineData("Пиво львівське 1715 0.5 л.", "Пиво львівське 1715 0,5 л")]
    [InlineData("2203000900 /84 Пиво марочне 0,5 л", "Пиво марочне 0,5 л")]
    [InlineData("ЧАЙ GREENFIELD ЧОРНИЙ 25 шт", "Чай GREENFIELD чорний 25 шт")]
    public void Suggests(string name, string expected) => Assert.Equal(expected, NameAdvisor.Check(P(name))!.Suggested);

    [Fact]
    public void CleanNameIsNotListed() => Assert.Null(NameAdvisor.Check(P("Молоко 2,5% 900 г")));

    [Fact]
    public void RussianIsFlaggedOnly()
    {
        var s = NameAdvisor.Check(P("Икра мойвы 160 г"))!;
        Assert.True(s.Issues.HasFlag(NameIssue.Russian));
        Assert.Equal("Икра мойвы 160 г", s.Suggested);
    }

    [Fact]
    public void ShortBrandInCapsIsNotShouting() => Assert.False(NameAdvisor.IsShouting("Вода ТМ Моршинська"));
}

public class ExciseAdvisorTests
{
    static Product P(string code, string name) => new(code, name, 10, 20, 1, false, "");

    [Theory]
    [InlineData("Пиво Бердичів скл.0,5л", "Пиво")]
    [InlineData("Коньяк України 3* 0.5л", "Міцний алкоголь")]
    [InlineData("Цигарки West Blue XL 25", "Тютюн")]
    [InlineData("Пиво безалкогольне 0,5 л", null)]
    [InlineData("Сік виноградний 1 л", null)]
    [InlineData("Громадський хліб", null)]
    [InlineData("Стікери дитячі", null)]
    public void Groups(string name, string? group) => Assert.Equal(group, ExciseAdvisor.GroupOf(name));

    [Fact]
    public void FindsMissingAndWrongCodes()
    {
        var products = new[]
        {
            P("1", "Пиво світле 0,5 л скло"), P("2", "Пиво темне 0,5 л скло"),
            P("3", "Пиво нове 0,5 л скло"),      // без коду
            P("4", "Горілка Хлібна 0,5 л"),      // код пива
            P("5", "Хліб білий"),
        };
        var d = new ExciseData();
        d.Uktzed["1"] = "2203000100"; d.Uktzed["2"] = "2203000100"; d.Uktzed["4"] = "2203000100";
        var r = ExciseAdvisor.CheckAll(products, d);
        Assert.Equal(2, r.Count);
        var none = r.Single(x => x.Product.Code == "3");
        Assert.Equal(ExciseIssue.NoCode, none.Issue);
        Assert.Equal("2203000100", none.Suggested);
        Assert.Equal(ExciseIssue.WrongCode, r.Single(x => x.Product.Code == "4").Issue);
    }

    [Fact]
    public void PrettyCode() => Assert.Equal("2203 00 01 00", ExciseAdvisor.Pretty("2203000100"));
}
