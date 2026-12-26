using ArmHelper.Core;
using ArmHelper.Core.Models;
using ArmHelper.Core.Services;
using Xunit;

namespace ArmHelper.Tests;

public class InvoiceFileTests
{
    const string Sample = """
        {"format":"arm-invoice","version":1,"supplier":"ТОВ Риба","number":"77","date":"2026-12-09","total":3687.15,
         "lines":[
          {"armCode":"0012345","armName":"хек ваговий","matchConfirmed":true,"supplierName":"7178 Хек тушка","supplierCode":"7178","barcode":null,"unit":"кг","quantity":15.0,"cost":180.77,"sum":2711.55},
          {"armCode":null,"armName":null,"matchConfirmed":false,"supplierName":"Мойва","supplierCode":null,"barcode":"4823097902189","unit":"шт","quantity":6,"cost":162.60,"sum":975.60}]}
        """;

    [Fact]
    public void ReadsAndroidFile()
    {
        var i = InvoiceFile.Parse(Sample);
        Assert.Equal(("ТОВ Риба", "77", new DateOnly(2026, 12, 9)), (i.Supplier, i.Number, i.Date!.Value));
        Assert.Equal("0012345", i.Lines[0].ArmCode); // нулі на початку не губляться
        Assert.Equal(180.77m, i.Lines[0].Cost);
        Assert.True(i.Lines[0].MatchConfirmed);
        Assert.Null(i.Lines[1].ArmCode);
        Assert.Equal(0m, InvoiceChecks.TotalDifference(i));
        Assert.All(i.Lines, l => Assert.Empty(InvoiceChecks.Problems(l)));
    }

    [Theory]
    [InlineData("не json")]
    [InlineData("[]")]
    [InlineData("{\"format\":\"other\",\"version\":1}")]
    [InlineData("{\"format\":\"arm-invoice\",\"version\":2,\"lines\":[{}]}")]
    [InlineData("{\"format\":\"arm-invoice\",\"version\":1,\"lines\":[]}")]
    [InlineData("{\"format\":\"arm-invoice\",\"version\":1,\"lines\":[5]}")]
    public void RejectsOtherFiles(string text) => Assert.Throws<InvalidDataException>(() => InvoiceFile.Parse(text));

    [Fact]
    public void FindsArithmeticAndMissingValues()
    {
        var l = InvoiceFile.Parse(Sample).Lines[0];
        Assert.Single(InvoiceChecks.Problems(l with { Quantity = 10 }));
        Assert.Equal(2, InvoiceChecks.Problems(l with { Quantity = null, Cost = null }).Count);
        // Округлення ціни до копійки не є помилкою.
        Assert.Empty(InvoiceChecks.Problems(l with { Quantity = 13, Cost = 50.99m, Sum = 662.92m }));
    }

    [Theory]
    [InlineData("4823097902189", true)]
    [InlineData("4823097902180", false)]
    [InlineData("96385074", true)]
    [InlineData("482309790218", false)] // обрізаний
    [InlineData(null, false)]
    public void CheckDigit(string? code, bool ok) => Assert.Equal(ok, Ean.IsValid(code));
}

public class InvoiceMatcherTests
{
    static Product P(string code, string name, decimal cost) => new(code, name, cost, cost * 1.25m, 0, false, "");
    static InvoiceLine L(string name, decimal cost = 0, string? barcode = null, string? supplierCode = null, string? arm = null, bool confirmed = false) =>
        new(name, supplierCode, barcode, "кг", 1, cost, null, arm, confirmed);

    static readonly Dictionary<string, string> None = new();
    readonly InvoiceMatcher _m = new(new[]
    {
        P("2716343006156", "хек ваговий", 180.77m), P("4823097902189", "Мойва 0,7", 162.6m),
        P("8733768779", "креветки в панцирі", 463.81m), P("4820171995143", "Вареники з картоплею", 90.54m),
        P("48200016109", "вареники з лівером", 115.26m), P("001", "Хліб білий", 20m),
    });

    [Fact]
    public void ExactBarcodeIsConfirmed()
    {
        var r = _m.Match("Риба", L("7044 Мойва з/г 6*0,7кг Veladis", 162.6m, "4823097902189"), None);
        Assert.Equal(("4823097902189", MatchState.Confirmed), (r.Product!.Code, r.State));
    }

    [Theory]
    [InlineData("Креветка в панцирі 90-120", 463.81, "8733768779")]
    [InlineData("Вареники з картоплею Пан-Вареник", 90.54, "4820171995143")]
    public void SimilarNameNeedsCheck(string name, double cost, string code)
    {
        var r = _m.Match("Риба", L(name, (decimal)cost), None);
        Assert.Equal((code, MatchState.Check), (r.Product!.Code, r.State));
    }

    [Fact]
    public void UnknownProductIsMissing()
    {
        var r = _m.Match("Риба", L("Шампунь дитячий", 55m), None);
        Assert.Null(r.Product);
        Assert.Equal(MatchState.Missing, r.State);
    }

    [Fact]
    public void UnconfirmedAppChoiceStaysProposal() =>
        Assert.Equal(MatchState.Check, _m.Match("Риба", L("щось", arm: "001"), None).State);

    [Fact]
    public void ConfirmedCodeMissingInArmIsNotReplacedSilently()
    {
        var r = _m.Match("Риба", L("Мойва", 162.6m, "4823097902189", arm: "999", confirmed: true), None);
        Assert.Equal((null, MatchState.Missing), (r.Product, r.State));
    }

    [Fact]
    public void RememberedPairWorksForSameSupplierOnly()
    {
        var line = L("7178 Хек тушка 300-500", 1m, supplierCode: "7178");
        var pairs = InvoiceMatcher.PairKeys("ТОВ «Риба»", line).ToDictionary(k => k, _ => "2716343006156");
        // Назву прочитано трохи інакше, але код постачальника той самий.
        var r = _m.Match("тов риба", line with { SupplierName = "7178 Хек тушк 300" }, pairs);
        Assert.Equal(("2716343006156", MatchState.Confirmed), (r.Product!.Code, r.State));
        Assert.NotEqual(MatchState.Confirmed, _m.Match("Інший", line, pairs).State);
    }

    [Fact]
    public void SearchByWordsAndCode()
    {
        Assert.Equal("48200016109", _m.Search("ВАРЕНИКИ лів").Single().Code);
        Assert.Equal("Хліб білий", _m.Search("001").First(p => p.Code == "001").Name);
        Assert.Empty(_m.Search("  "));
    }

    [Fact]
    public void PairsAreStored()
    {
        var file = Path.Combine(Path.GetTempPath(), "MiyMagazyn-test-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            var s = new AppStore(file);
            s.SavePairs(new[] { ("a", "1"), ("b", "002") });
            s.SavePairs(new[] { ("a", "3") });
            Assert.Equal(new Dictionary<string, string> { ["a"] = "3", ["b"] = "002" }, new AppStore(file).LoadPairs());
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(file); }
    }
}

public class SavedPairTests : IDisposable
{
    readonly string _file = Path.Combine(Path.GetTempPath(), "MiyMagazyn-test-" + Guid.NewGuid().ToString("N") + ".db");
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(_file); }

    static InvoiceLine L(string name, string? supplierCode = null, string? barcode = null) => new(name, supplierCode, barcode, "кг", 1, 1, null, null, false);
    static void Confirm(AppStore s, string? supplier, InvoiceLine l, string code) =>
        s.SavePairs(InvoiceMatcher.PairKeys(supplier, l).Select(k => (k, code)), supplier, l.SupplierName);

    [Fact]
    public void DeletingForgetsEveryKeyIncludingOldSpelling()
    {
        var s = new AppStore(_file);
        Confirm(s, "ТОВ «Риба»", L("Хек тушка", "7178", "4823097902189"), "1");
        Confirm(s, "тов риба", L("Хек тушк", "7178", "4823097902189"), "1");
        Confirm(s, "ТОВ «Риба»", L("Мойва"), "2");
        Confirm(s, "Інший", L("Хек тушка"), "1");

        var list = s.LoadPairList();
        Assert.Equal(3, list.Count);
        var hake = list.Single(p => p.ArmCode == "1" && p.Supplier != "Інший");
        Assert.Equal(new[] { "Хек тушк", "Хек тушка" }, hake.Names.Order());
        s.DeletePair(hake);
        Assert.Equal(new[] { "n:тов риба:мойва", "n:інший:хек тушка" }, s.LoadPairs().Keys.Order(StringComparer.Ordinal));

        s.RestorePair(hake);
        Assert.Equal(hake.Rows.Count + 2, s.LoadPairs().Count);
        Assert.Equal(hake.SavedAt, s.LoadPairList().Single(p => p.ArmCode == "1" && p.Supplier != "Інший").SavedAt);
    }

    [Fact]
    public void NewerChoiceSurvivesDeleteAndRestore()
    {
        var s = new AppStore(_file);
        Confirm(s, "Риба", L("Хек"), "1");
        var old = s.LoadPairList().Single();
        Confirm(s, "Риба", L("Хек"), "2");
        s.DeletePair(old);
        s.RestorePair(old);
        Assert.Equal("2", s.LoadPairs().Single().Value);
    }

    [Fact]
    public void OpensDatabaseWithoutNewColumns()
    {
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + _file))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE invoice_pair(key TEXT PRIMARY KEY, arm_code TEXT NOT NULL);
                INSERT INTO invoice_pair VALUES('b:4823097902189','1'),('c:тов риба:7178','1'),('n:тов риба:хек тушка','1'),('b:96385074','5');
                """;
            cmd.ExecuteNonQuery();
        }
        _ = new AppStore(_file);
        var s = new AppStore(_file); // повторне відкриття теж не ламається
        var list = s.LoadPairList();
        Assert.Equal(2, list.Count);
        var hake = list.Single(p => p.ArmCode == "1");
        Assert.Equal(("тов риба", "хек тушка", 3), (hake.Supplier, hake.Names.Single(), hake.Rows.Count));
        Assert.Equal("штрихкод 96385074", list.Single(p => p.ArmCode == "5").Names.Single());
        s.DeletePair(hake);
        Assert.Equal("b:96385074", s.LoadPairs().Keys.Single());
    }
}
