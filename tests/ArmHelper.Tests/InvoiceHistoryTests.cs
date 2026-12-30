using ArmHelper.Core.Models;
using ArmHelper.Core.Services;
using Xunit;

namespace ArmHelper.Tests;

public sealed class InvoiceHistoryTests : IDisposable
{
    readonly string _file = Path.Combine(Path.GetTempPath(), $"made-{Guid.NewGuid():N}.db");
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(_file); }

    static readonly DateOnly Day = new(2026, 1, 15);
    static Invoice I(string? supplier, string? number, decimal? total = 100m, DateOnly? date = null) => new(supplier, number, date ?? Day, total, Array.Empty<InvoiceLine>());
    static readonly MadeInvoice Made = new("ТОВ «Приклад»", "ШТ-000123", Day, 100m, "a.UPM", new(2026, 1, 16, 9, 30, 0));

    [Theory]
    [InlineData("тов приклад", "шт 000123", 999)]   // інший запис тих самих назви й номера
    [InlineData(null, "ШТ-000123", 999)]
    [InlineData("Прклад", "ШТ-000123", 100)]        // назву прочитано з помилкою, підсумок той самий
    [InlineData("ТОВ Приклад", "WT000123", 100)]    // літери номера прочитано інакше
    [InlineData("ТОВ Приклад", null, 100)]          // номера немає: дата й підсумок
    public void FindsRepeat(string? supplier, string? number, int total) =>
        Assert.Equal(Made, InvoiceHistory.FindRepeat(I(supplier, number, total), new[] { Made }));

    [Theory]
    [InlineData("ТОВ Приклад", "ШТ-000124", 100)]
    [InlineData("Інший", "ШТ-000123", 999)]         // той самий номер в іншого постачальника
    [InlineData("ТОВ Приклад", "WT000123", 999)]
    [InlineData("ТОВ Приклад", null, 999)]
    public void DifferentInvoiceIsNotRepeat(string? supplier, string? number, int total) =>
        Assert.Null(InvoiceHistory.FindRepeat(I(supplier, number, total), new[] { Made }));

    [Fact]
    public void HistorySurvivesReopening()
    {
        new AppStore(_file).SaveMadeInvoice(Made);
        var empty = new MadeInvoice(null, null, null, null, "b.UPM", Made.MadeAt.AddDays(1));
        new AppStore(_file).SaveMadeInvoice(empty);
        Assert.Equal(new[] { Made, empty }, new AppStore(_file).LoadMadeInvoices());
    }

    static Product P(decimal cost, decimal price, string code = "1") => new(code, "чай", cost, price, 0, false, "");

    [Fact]
    public void FallenMarkupKeepsOldOne()
    {
        var d = Assert.Single(MarkupCheck.Find(new[] { (P(100, 135), 111m) }, 10));
        Assert.Equal((35m, 149.9m), (d.OldMarkup, d.SuggestedPrice)); // 111 × 1,35 = 149,85
        Assert.InRange(d.NewMarkup, 21.6m, 21.7m);
    }

    [Fact]
    public void BelowMinimumIsRaisedToMinimum() =>
        Assert.Equal(110m, Assert.Single(MarkupCheck.Find(new[] { (P(0, 105), 100m) }, 10)).SuggestedPrice);

    [Fact]
    public void QuietWhenNothingToDo()
    {
        Assert.Empty(MarkupCheck.Find(new[] { (P(100, 135), 102m) }, 10));  // впала лише трохи
        Assert.Empty(MarkupCheck.Find(new[] { (P(100, 135), 90m) }, 10));   // подешевшало
        Assert.Empty(MarkupCheck.Find(new[] { (P(100, 0), 100m), (P(100, 135), 0m) }, 10));
    }

    [Fact]
    public void SameProductTwiceIsShownOnceByHigherCost() =>
        Assert.Equal(120m, Assert.Single(MarkupCheck.Find(new[] { (P(100, 135), 100m), (P(100, 135), 120m) }, 10)).NewCost);
}
