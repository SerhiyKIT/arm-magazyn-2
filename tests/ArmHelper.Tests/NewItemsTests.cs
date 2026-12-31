using ArmHelper.Core.Services;
using Xunit;

namespace ArmHelper.Tests;

public class NewItemsTests
{
    static InvoiceLine L(string name, string? barcode, decimal? cost, string? code = null) => new(name, code, barcode, "шт", 1, cost, null, null, false);

    [Fact]
    public void SameBarcodeIsOneCardWithDearerCost()
    {
        var i = Assert.Single(NewItems.List(new[] { L("Печиво", "4820000000017", 10m), L("Печиво 200 г", "4820000000017", 10.05m) }, 20));
        Assert.Equal(new NewItem("Печиво 200 г", "4820000000017", "шт", 10.05m, 12.1m), i); // 12,06 → 12,10
    }

    [Fact]
    public void WrongBarcodeIsNotOffered() =>
        Assert.Equal("", Assert.Single(NewItems.List(new[] { L("Печиво", "4820000000018", 10m) }, 20)).Barcode);

    [Fact]
    public void DifferentItemsStaySeparateAndUnknownCostHasNoPrice()
    {
        var list = NewItems.List(new[] { L("Печиво", null, 10m, "1"), L("Печиво", null, 12m, "2"), L("Чай", null, null) }, 20);
        Assert.Equal(3, list.Count);
        Assert.Null(list[2].MinPrice);
    }
}
