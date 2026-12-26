using ArmHelper.Core.Services;
using Xunit;

namespace ArmHelper.Tests;

public class PostingTests
{
    static readonly Invoice Paper = new("ТОВ Приклад", "ТЕСТ-1", new DateOnly(2026, 1, 15), 100m, Array.Empty<InvoiceLine>());

    [Theory]
    [InlineData(PaymentMethod.Debt, "У борг постачальнику")]
    [InlineData(PaymentMethod.Till, "Оплата із загальної каси")]
    [InlineData(PaymentMethod.Other, "Інші способи оплати")]
    [InlineData(PaymentMethod.BankOrder, "Платіжне доручення")]
    public void Steps_name_the_choice_as_ARM_does(PaymentMethod method, string name)
    {
        var last = new Posting(method, new DateOnly(2026, 1, 16), CostUpdate.FromInvoice).Steps(Paper, 100m).Last();
        Assert.Contains($"«{name}»", last);
        Assert.Contains("16.01.2026", last);
        Assert.Contains("«Як у накладній»", last);
    }

    [Fact]
    public void Steps_work_without_supplier_number_and_date()
    {
        var steps = new Posting(PaymentMethod.Debt, new DateOnly(2026, 1, 16), CostUpdate.Keep).Steps(new Invoice(null, null, null, null, Array.Empty<InvoiceLine>()), 0m);
        Assert.Contains("номер з паперу і дату з паперу", steps[1]);
        Assert.DoesNotContain("()", steps[1]);
    }

    [Fact]
    public void Till_warns_that_ARM_needs_enough_money() =>
        Assert.Contains("не дасть провести", Posting.Explain(PaymentMethod.Till, 100m));
}