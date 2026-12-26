using System.Data;
using ArmHelper.Core.Services;
using Xunit;

namespace ArmHelper.Tests;

public class ArmExportTests
{
    [Fact]
    public void SkipsTotalsRow()
    {
        var t = new DataTable();
        for (var i = 0; i < 4; i++) t.Columns.Add("F" + i);
        t.Rows.Add("Код_1", "Найменування_2", "Ціна_5", "Кільк_7");
        t.Rows.Add("0007", "Хек", "225.00", "-94.611");
        t.Rows.Add("Разом:", "огірок", "135.00", "-104198.227");
        var p = Assert.Single(ArmExport.Parse(t));
        Assert.Equal(("0007", 225m, -94.611m), (p.Code, p.Price, p.Quantity));
    }
}
