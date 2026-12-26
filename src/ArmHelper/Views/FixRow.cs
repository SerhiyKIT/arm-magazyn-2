using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ArmHelper.Views;

/// <summary>Рядок списку виправлень («Назви», «Акцизи»): було → пропозиція, яку можна змінити.</summary>
public sealed class FixRow : INotifyPropertyChanged
{
    public required string Code { get; init; }
    public required string Name { get; init; }
    public required string Old { get; init; }
    public required string Reason { get; init; }
    /// <summary>Ключ фільтра-«таблетки».</summary>
    public required string Kind { get; init; }
    /// <summary>Додаткова колонка (напр. «Акцизна марка: Так»).</summary>
    public string Extra { get; init; } = "";

    string _new = "";
    public string New { get => _new; set { _new = value; On(); } }

    bool _selected = true;
    public bool Selected { get => _selected; set { _selected = value; On(); } }

    public event PropertyChangedEventHandler? PropertyChanged;
    void On([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new(n));
}
