namespace ArmHelper.Core.Models;

/// <summary>Товар з таблиці Main бази ARM.</summary>
public sealed record Product(
    string Code,      // Main.Code — штрихкод або внутрішній код
    string Name,      // Main.Nt
    decimal Cost,     // Main.Ss — закупівельна ціна
    decimal Price,    // Main.Price — роздрібна ціна
    decimal Quantity, // Main.Quant — залишок
    bool ByWeight,    // Main.Ei = 1 — ваговий товар
    string Category)  // Cat1.Cat1 за Main.Cat
{
    public bool HasEan => Ean.IsRetailEan(Code);
}

/// <summary>Ціна товару в мережі-конкуренті.</summary>
public sealed record MarketPrice(
    string Code,
    string Chain,     // див. Chains
    string Title,
    decimal Price,
    string Url,
    DateTime CheckedAt);

public static class Chains
{
    public const string Atb = "atb";
    public const string Silpo = "silpo";
    public const string Metro = "metro";
    public const string Novus = "novus";

    public static readonly string[] All = { Atb, Silpo, Metro, Novus };

    public static string Title(string chain) => chain switch
    {
        Atb => "АТБ",
        Silpo => "Сільпо",
        Metro => "Metro",
        Novus => "Novus",
        _ => chain,
    };
}
