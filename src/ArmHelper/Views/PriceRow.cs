using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using ArmHelper.Core.Models;
using ArmHelper.Core.Services;

namespace ArmHelper.Views;

/// <summary>Ціна однієї мережі в рядку таблиці.</summary>
public sealed record ChainCell(string Text, bool IsMin, string Hint)
{
    public FontWeight Weight => IsMin ? FontWeights.Bold : FontWeights.Normal;
    public Brush Brush => IsMin ? (Brush)Application.Current.FindResource("AccentDark") : (Brush)Application.Current.FindResource("Text");
}

/// <summary>Рядок таблиці «Ціни конкурентів».</summary>
public sealed class PriceRow : INotifyPropertyChanged
{
    public PriceSuggestion S { get; }
    public PriceRow(PriceSuggestion s)
    {
        S = s;
        _newPrice = Money(s.Suggested, false);
        var prices = s.Market.Values.Select(m => m.Price).ToList();
        var min = prices.Min();
        Cells = Chains.All.ToDictionary(c => c, c => s.Market.TryGetValue(c, out var m)
            ? new ChainCell(Money(m.Price), m.Price == min, m.Title)
            : new ChainCell("—", false, Chains.Title(c) + (Chains.ByName(c) ? ": не знайдено за назвою" : ": не знайдено за штрихкодом")));
    }

    public static string Money(decimal v, bool sign = true) =>
        v.ToString("0.00", CultureInfo.GetCultureInfo("uk-UA")) + (sign ? " ₴" : "");

    public IReadOnlyDictionary<string, ChainCell> Cells { get; }
    public ChainCell Atb => Cells[Chains.Atb];
    public ChainCell Fora => Cells[Chains.Fora];
    public ChainCell Silpo => Cells[Chains.Silpo];
    public ChainCell Metro => Cells[Chains.Metro];
    public ChainCell Novus => Cells[Chains.Novus];

    public string Name => S.Product.Name;
    public string Code => S.Product.Code;
    public string Reason => S.Reason;
    public string Our => Money(S.Product.Price);
    public SuggestionKind Kind => S.Kind;

    bool _selected = true;
    public bool Selected { get => _selected; set { _selected = value; On(); } }

    string _newPrice;
    /// <summary>Нову ціну можна виправити вручну прямо в таблиці.</summary>
    public string NewPrice
    {
        get => _newPrice;
        set { _newPrice = value; On(); On(nameof(Diff)); On(nameof(DiffBrush)); }
    }

    public decimal? NewPriceValue =>
        decimal.TryParse(_newPrice.Replace('.', ',').Replace("₴", "").Trim(), NumberStyles.Number,
            CultureInfo.GetCultureInfo("uk-UA"), out var v) && v > 0 ? Math.Round(v, 2) : null;

    public string Diff => NewPriceValue is { } v
        ? (v > S.Product.Price ? "+" : "") + Money(v - S.Product.Price)
        : "невірна ціна";

    public Brush DiffBrush => NewPriceValue is { } v && v < S.Product.Price
        ? (Brush)Application.Current.FindResource("AccentDark")
        : (Brush)Application.Current.FindResource("WarnText");

    public event PropertyChangedEventHandler? PropertyChanged;
    void On([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new(n));
}
