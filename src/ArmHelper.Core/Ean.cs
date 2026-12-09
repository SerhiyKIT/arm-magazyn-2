namespace ArmHelper.Core;

/// <summary>Робота зі штрихкодами.</summary>
public static class Ean
{
    /// <summary>
    /// Чи схожий код на справжній штрихкод виробника (EAN-8, UPC-12, EAN-13, GTIN-14).
    /// Внутрішні коди магазину (вагові 2xxxxxxxxxxxx, коди з 000…) не рахуються —
    /// їх немає в інших мережах.
    /// </summary>
    public static bool IsRetailEan(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return false;
        code = code.Trim();
        if (!(code.Length == 8 || (code.Length >= 12 && code.Length <= 14))) return false;
        if (!code.All(char.IsAsciiDigit)) return false;
        if (code.Length == 13 && code[0] == '2') return false;
        if (code.StartsWith("000")) return false;
        return true;
    }

    /// <summary>Порівнювана форма: без провідних нулів (04820… == 4820…).</summary>
    public static string Normalize(string? code) => (code ?? "").Trim().TrimStart('0');

    public static bool Same(string? a, string? b)
    {
        var x = Normalize(a);
        return x.Length > 0 && x == Normalize(b);
    }
}
