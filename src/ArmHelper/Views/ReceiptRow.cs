using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using ArmHelper.Core.Services;

namespace ArmHelper.Views;

/// <summary>Рядок накладної на екрані «Прихід товару».</summary>
public sealed class ReceiptRow : INotifyPropertyChanged
{
    static readonly Brush Ok = Frozen("#0E7A0D"), Warn = Frozen("#8A4300"), New = Frozen("#0B4F8A");
    static Brush Frozen(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }

    InvoiceMatch _match;

    public ReceiptRow(InvoiceLine line, InvoiceMatch match)
    {
        Line = line;
        _match = match;
        Problem = string.Join("; ", InvoiceChecks.Problems(line));
    }

    public InvoiceLine Line { get; }

    /// <summary>Чи вибрав або підтвердив товар користувач на цьому екрані: такий вибір не перераховується.</summary>
    public bool ByUser { get; set; }

    public InvoiceMatch Match
    {
        get => _match;
        set { _match = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null)); }
    }

    public string Kind => Match.State switch { MatchState.Confirmed => "ok", MatchState.Check => "check", _ => "new" };
    public string SupplierName => Line.SupplierName.Length > 0 ? Line.SupplierName : "(без назви)";
    public string Problem { get; }
    public Visibility ProblemVisibility => Problem.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string ArmName => Match.Product?.Name ?? "Не вибрано";
    public string ArmCode => Match.Product?.Code ?? "";
    public string Quantity => $"{Line.Quantity:0.###} {Line.Unit}".Trim();
    public string Cost => $"{Line.Cost:0.00}";
    public string ArmCost => $"{Match.Product?.Cost:0.00}";
    public string ArmPrice => $"{Match.Product?.Price:0.00}";
    public string StateText => Match.State switch { MatchState.Confirmed => "Підтверджено", MatchState.Check => "Перевірте", _ => "Не знайдено" };
    public string Reason => Match.Reason;
    public Brush StateBrush => Match.State switch { MatchState.Confirmed => Ok, MatchState.Check => Warn, _ => New };
    public Visibility ConfirmVisibility => Match.State == MatchState.Check ? Visibility.Visible : Visibility.Collapsed;

    public event PropertyChangedEventHandler? PropertyChanged;
}
