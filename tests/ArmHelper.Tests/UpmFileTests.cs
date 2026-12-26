using ArmHelper.Core.Models;
using ArmHelper.Core.Services;
using Xunit;

namespace ArmHelper.Tests;

public class UpmFileTests
{
    static Product P(string code, decimal price, decimal quantity = 0) => new(code, "хек ваговий", 170m, price, quantity, true, "");
    static InvoiceLine L(decimal? quantity, decimal? cost) => new("Хек", null, null, "кг", quantity, cost, null, null, false);
    static readonly Dictionary<string, ArmCard> Cards = new() { ["007"] = new(0, 73, 1) };

    [Fact]
    public void KeepsCurrentSalePrice()
    {
        var row = Assert.Single(UpmFile.Lines(new[] { (L(15m, 180.77m), P("007", 260m, -3.5m)) }, Cards));
        Assert.Equal(new[] { "007", "хек ваговий", "180.77", "43.83", "260.00", "1", "15.000", "0", "73", "1", "0", "-3.500" }, row);
        Assert.Equal(UpmFile.LineFields, row.Length);
    }

    [Fact]
    public void JoinsSameProduct()
    {
        var row = Assert.Single(UpmFile.Lines(new[] { (L(1m, 10m), P("007", 26m)), (L(3m, 20m), P("007", 26m)) }, Cards));
        Assert.Equal(("17.50", "4.000"), (row[2], row[6]));
    }

    [Fact]
    public void RefusesIncompleteRows()
    {
        Assert.Throws<InvalidDataException>(() => UpmFile.Lines(new[] { (L(null, 10m), P("007", 26m)) }, Cards));
        Assert.Throws<InvalidDataException>(() => UpmFile.Lines(new[] { (L(1m, 10m), P("007", 0m)) }, Cards));
    }

    [Fact]
    public void WritesArmLayout()
    {
        // Так починається справжній експорт: кількість полів, позначка FF FE FF, довжина, UTF-16.
        Assert.Equal(new byte[] { 1, 0, 0xFF, 0xFE, 0xFF, 2, 0x34, 0, 0x16, 0x04, 0, 0 }, UpmFile.Write(new List<string[]> { new[] { "4Ж" } }));
        var data = new[] { new[] { "", "а", new string('я', 254), new string('я', 255), new string('я', 300) }, Array.Empty<string>() };
        Assert.Equal(data, UpmFile.Read(UpmFile.WriteArrays(data)));
        Assert.Throws<InvalidDataException>(() => UpmFile.Read(new byte[] { 1, 0, 0xFF, 0xFE, 0xFF, 2, 0x34 }));
    }
}
