using System.Text.Json;
using ArmHelper.Core.Models;
using ArmHelper.Core.Services;
using Xunit;

namespace ArmHelper.Tests;

public class ForaTests
{
    static List<CatalogItem> Parse(string json) { using var d = JsonDocument.Parse(json); return ForaCatalog.Parse(d.RootElement); }

    [Fact]
    public void ReadsCatalogPage()
    {
        var items = Parse("""
            {"items":[
              {"name":"Вода мінеральна «Миргородська»","unit":"1,5л","price":28.5,"slug":"voda-208","isWeightedProduct":false},
              {"name":"Банан","unit":"1кг","price":70,"slug":"banan-1","isWeightedProduct":true},
              {"name":"Без ціни","unit":"1л","price":null,"slug":"x"},
              {"name":"Без адреси","unit":"1л","price":5}]}
            """);
        Assert.Equal(2, items.Count);
        Assert.Equal(new CatalogItem("Вода мінеральна «Миргородська» 1,5л", 28.5m, "https://fora.ua/product/voda-208", false), items[0]);
        Assert.True(items[1].ByWeight);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"items\":null}")]
    public void EmptyAnswerIsNotAnError(string json) => Assert.Empty(Parse(json));

    [Fact]
    public void OwnLabelIsNotComparedWithOtherBrands()
    {
        var ours = new Product("4820000000017", "Цукор білий кристалічний 1 кг", 20, 30, 1, false, "");
        var theirs = new[] { new CatalogItem("Цукор Премія білий кристалічний 1кг", 25, "u", false) };
        Assert.Empty(NameMatcher.MatchAll(new[] { ours }, theirs, Chains.Fora, DateTime.Now));
    }

    [Theory]
    [InlineData("Вода Карпатська Джерельна сл/газ 1,5л", "Вода мінеральна «Карпатська Джерельна» негазована 1,5л")]
    [InlineData("Пиво Карлсберг безалкогол 0.45 л", "Пиво Carlsberg світле 0,45л")]
    [InlineData("Вино Aznauri Алазанська долина черв. н/сол.0,75л", "Вино Aznauri «Алазанська долина» біле напівсолодке 0,75л")]
    [InlineData("Вино Артемівське ігристе напівсухе біле 0.75л", "Вино ігристе «Артемівське» біле напівсолодке 0,75л")]
    public void DifferentKindsAreNotMatched(string ours, string theirs) => Assert.Equal(0, NameMatcher.Score(ours, theirs));

    [Theory]
    [InlineData("Вода Трускавецька сильногаз 1,5л", "Вода мінеральна «Трускавецька» сильногазована 1,5л")]
    [InlineData("Вино AZNAURI SAPERAVI червоне сухе 0,75л", "Вино Aznauri «Сапераві» червоне сухе 0,75л")]
    [InlineData("Вино Азнаурі Алазанська долина черв. н/сол. 0,75л", "Вино Aznauri «Алазанська долина» червоне напівсолодке 0,75л")]
    [InlineData("Вода Оболонська лимон 1л", "Вода «Оболонська» лимон сильногазована 1л")]
    public void SameKindsStillMatch(string ours, string theirs) => Assert.True(NameMatcher.Score(ours, theirs) >= NameMatcher.MinScore);
}
