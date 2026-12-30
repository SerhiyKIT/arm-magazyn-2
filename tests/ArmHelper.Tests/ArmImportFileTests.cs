using System.Data;
using ArmHelper.Core.Services;
using Xunit;

namespace ArmHelper.Tests;

public class ArmImportFileTests
{
    static DataTable Export()
    {
        var t = new DataTable();
        for (var i = 0; i < 7; i++) t.Columns.Add("F" + i);
        t.Rows.Add("Код_1", "Найменування_2", "С_врт_3", "Націнка_4", "Ціна_5", "Ш_В_С_6", "Кільк_7");
        t.Rows.Add("0007", "хек ваговий", "100", "50", "150,00", "1", "-94.611");
        t.Rows.Add("4820000000017", "ЧАЙ", "0", "0", "80", "3", "5");
        t.Rows.Add("55", "двічі", "1", "0", "1", "0", "1");
        t.Rows.Add("55", "двічі", "1", "0", "1", "0", "1");
        t.Rows.Add("Разом:", "", "", "", "", "", "1");
        return t;
    }

    [Fact]
    public void PriceChangesOnlyPriceAndMarkup()
    {
        var (rows, skipped) = ArmImportFile.Build(Export(), new[] { new ArmEdit("0007", "хек", "150.00", "130.00"), new ArmEdit("4820000000017", "чай", "80.00", "75.50") }, true);
        Assert.Empty(skipped);
        Assert.Equal(new ArmImportFile.Row("0007", "хек ваговий", 100, 30, 130, 1), rows[0]);
        Assert.Equal(new ArmImportFile.Row("4820000000017", "ЧАЙ", 0, 0, 75.5m, 3), rows[1]); // без закупки націнку не чіпаємо, ознаку ваги 3 зберігаємо
    }

    [Fact]
    public void NameChangesOnlyName()
    {
        var (rows, _) = ArmImportFile.Build(Export(), new[] { new ArmEdit("0007", "", "хек ваговий", " Хек ваговий ") }, false);
        Assert.Equal(new ArmImportFile.Row("0007", "Хек ваговий", 100, 50, 150, 1), Assert.Single(rows));
    }

    [Theory]
    [InlineData("0007", "149.00", "130.00")]  // в експорті вже інша ціна
    [InlineData("0007", "150.00", "0.00")]
    [InlineData("7", "150.00", "130.00")]      // нулі на початку коду важливі
    [InlineData("0007", "150.00", "150.00")]   // нічого не змінилося
    [InlineData("55", "1.00", "2.00")]         // код повторюється
    public void DoubtfulRowsAreSkipped(string code, string old, string @new)
    {
        var (rows, skipped) = ArmImportFile.Build(Export(), new[] { new ArmEdit(code, "", old, @new) }, true);
        Assert.Empty(rows);
        Assert.Single(skipped);
    }

    [Fact]
    public void ExportWithoutCostIsRefused()
    {
        var t = Export();
        t.Rows[0][2] = "Інше";
        Assert.Throws<InvalidOperationException>(() => ArmImportFile.Build(t, Array.Empty<ArmEdit>(), true));
    }

    [Fact]
    public void NeedsFreshExportAndNewOneBetweenPricesAndNames()
    {
        var now = new DateTime(2026, 12, 29, 12, 0, 0);
        var at = now.AddMinutes(-30);
        Assert.NotNull(ArmImportFile.Blocked(null, now, true, null, false));
        Assert.NotNull(ArmImportFile.Blocked(now.AddHours(-3), now, true, null, false));
        Assert.Null(ArmImportFile.Blocked(at, now, true, null, false));
        Assert.Null(ArmImportFile.Blocked(at, now, true, at, true));
        Assert.NotNull(ArmImportFile.Blocked(at, now, false, at, true));
        Assert.Null(ArmImportFile.Blocked(at, now, false, at.AddHours(-1), true));
    }

    [Fact]
    public void NoQuantityColumn() => Assert.DoesNotContain(ArmImportFile.Header, h => h.StartsWith("Кільк"));
}
