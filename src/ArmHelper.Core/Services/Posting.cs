namespace ArmHelper.Core.Services;

/// <summary>Способи оплати з вікна ARM «Проведення накладної», у тому самому порядку.</summary>
public enum PaymentMethod { Debt, Till, Other, BankOrder }

/// <summary>Що ARM робить із закупкою в картці товару під час проведення.</summary>
public enum CostUpdate { Keep, Average, FromInvoice }

/// <summary>
/// Вибір людини для проведення накладної. Файл .UPM цих полів не містить,
/// тому програма перетворює вибір на підказку, що саме натиснути в ARM.
/// </summary>
public sealed record Posting(PaymentMethod Payment, DateOnly PaidOn, CostUpdate Cost)
{
    public static string Name(PaymentMethod m) => m switch
    {
        PaymentMethod.Debt => "У борг постачальнику",
        PaymentMethod.Till => "Оплата із загальної каси",
        PaymentMethod.Other => "Інші способи оплати",
        _ => "Платіжне доручення",
    };

    public static string Name(CostUpdate c) => c switch
    {
        CostUpdate.Keep => "Не оновлювати",
        CostUpdate.Average => "Обчислювати середню",
        _ => "Як у накладній",
    };

    public static string Explain(PaymentMethod m, decimal sum) => m switch
    {
        PaymentMethod.Debt => $"ARM запише борг постачальнику: {sum:N2} грн.",
        PaymentMethod.Till => $"У загальній касі ARM має бути щонайменше {sum:N2} грн, інакше ARM не дасть провести накладну.",
        PaymentMethod.Other => "Накладну оплачено грошима, яких ARM не обліковує. Каса в ARM не зміниться.",
        _ => "Оплата з рахунку в банку. Програма цей спосіб ще не перевіряла, тож прочитайте підказку в ARM.",
    };

    /// <summary>Що зробити в ARM, по кроках.</summary>
    public IReadOnlyList<string> Steps(Invoice i, decimal sum) => new[]
    {
        "У складі відкрийте Накладні → Сервіс → Імпорт накладної і виберіть цей файл.",
        $"Укажіть постачальника{(i.Supplier is { } s ? $" ({s})" : "")}, номер {i.Number ?? "з паперу"} і дату {(i.Date is { } d ? $"{d:dd.MM.yyyy}" : "з паперу")}.",
        $"Перевірте суму: {sum:N2} грн.",
        "Натисніть «Провести / скасувати». Якщо ARM покаже різницю в цінах, спершу перевірте її.",
        $"Спосіб оплати: «{Name(Payment)}». Дата оплати: {PaidOn:dd.MM.yyyy}. Оновлення собівартості: «{Name(Cost)}».",
    };
}