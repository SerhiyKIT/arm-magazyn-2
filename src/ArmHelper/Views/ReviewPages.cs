using System.Windows.Controls;
using ArmHelper.Core.Services;

namespace ArmHelper.Views;

/// <summary>Екрани «Назви товарів», «Акцизи (УКТ ЗЕД)» і «Мінусові залишки» на основі спільного списку виправлень.</summary>
public static class ReviewPages
{
    static string Waiting() => App.State.LoadError is { } e ? "Базу ARM не прочитано: " + e
        : App.State.Products.Count == 0 ? "Читаю базу ARM…" : "Нічого не знайдено — усе гаразд.";

    public static ReviewList Names()
    {
        var page = new ReviewList { WritesNames = true };
        page.Configure("Назви товарів",
            "Програма знайшла назви з ВЕЛИКИМИ ЛІТЕРАМИ, зайвими знаками, кодами в назві, різним записом одиниць виміру та російськими словами. Якщо назва коротка, без фасування чи не українською, а товар з тим самим штрихкодом є в Сільпо, Metro чи Novus, пропонується їхня назва. Виправте пропозицію, якщо потрібно.",
            "Пропозиції зроблено за простими правилами та за назвами мереж (лише точний збіг штрихкоду). Закон вимагає назву державною мовою, тому назви з російськими словами варто виправити в першу чергу.",
            new[] { ("all", "Усі"), ("caps", "ВЕЛИКІ"), ("mark", "Знак на початку"), ("junk", "Пробіли"), ("code", "Код у назві"), ("units", "Одиниці"), ("ru", "Російські"), ("chain", "Назва з мережі") },
            new[]
            {
                new Col("Зараз в ARM", nameof(FixRow.Old), ColKind.Mono, new DataGridLength(2, DataGridLengthUnitType.Star)),
                new Col("Нова назва (можна змінити)", nameof(FixRow.New), ColKind.Edit, new DataGridLength(2, DataGridLengthUnitType.Star)),
                new Col("Що не так", nameof(FixRow.Reason), ColKind.Muted, new DataGridLength(1, DataGridLengthUnitType.Star)),
            },
            "нові назви товарів", "Нові назви",
            new[] { "Код", "Зараз в ARM", "Нова назва", "Що не так" },
            r => new[] { r.Code, r.Old, r.New, r.Reason },
            Waiting);

        void Load() => page.SetRows(App.State.NameSuggestions.Select(s => new FixRow
        {
            Code = s.Product.Code, Name = s.Product.Name, Old = s.Product.Name, New = s.Suggested, Reason = s.Reason,
            Kind = string.Join(" ", new[]
            {
                s.Issues.HasFlag(NameIssue.Caps) ? "caps" : null, s.Issues.HasFlag(NameIssue.Junk) ? "junk" : null,
                s.Issues.HasFlag(NameIssue.LeadingMark) ? "mark" : null,
                s.Issues.HasFlag(NameIssue.CodeInName) ? "code" : null, s.Issues.HasFlag(NameIssue.Units) ? "units" : null,
                s.Issues.HasFlag(NameIssue.Russian) ? "ru" : null, s.Issues.HasFlag(NameIssue.FromChain) ? "chain" : null,
            }.Where(x => x is not null)),
        }));
        App.State.Changed += () => page.Dispatcher.Invoke(Load);
        Load();
        return page;
    }

    public static ReviewList Stock()
    {
        var page = new ReviewList();
        page.Configure("Мінусові залишки",
            "Товари, яких за даними ARM менше нуля. Зазвичай це означає, що прихід не внесли або продали не той код. Перерахуйте товар і впишіть справжній залишок.",
            " ",
            new[] { ("all", "Усі"), ("piece", "Штучні"), ("weight", "Вагові") },
            new[]
            {
                new Col("Товар", nameof(FixRow.Name), ColKind.Bold, new DataGridLength(3, DataGridLengthUnitType.Star)),
                new Col("Код", nameof(FixRow.Code), ColKind.Mono, DataGridLength.Auto),
                new Col("Залишок в ARM", nameof(FixRow.Old), ColKind.Text, DataGridLength.Auto),
                new Col("Новий залишок (можна змінити)", nameof(FixRow.New), ColKind.Edit, new DataGridLength(230)),
            },
            "нові залишки товарів", "Мінусові залишки",
            new[] { "Код", "Товар", "Залишок в ARM", "Новий залишок" },
            r => new[] { r.Code, r.Name, r.Old, r.New },
            Waiting);

        void Load()
        {
            page.Note.Text = App.State.ExportInfo is { } info
                ? $"{info}. Після нього залишки могли змінитися, тому перед перевіркою зробіть новий експорт."
                : "Увага: це залишки з копії бази каси, і вони часто неправильні. Щоб побачити справжні, зробіть в ARM «Сервіс → Експорт» номенклатури і вкажіть цей файл у Налаштуваннях.";
            page.SetRows(App.State.NegativeStock.Select(p => new FixRow
            {
                Code = p.Code, Name = p.Name, Old = p.Quantity.ToString("0.###"), New = "0", Reason = "", Kind = p.ByWeight ? "weight" : "piece",
            }));
        }
        App.State.Changed += () => page.Dispatcher.Invoke(Load);
        Load();
        return page;
    }

    public static ReviewList Excise()
    {
        var page = new ReviewList();
        page.Configure("Акцизи (УКТ ЗЕД)",
            "Для акцизних товарів (алкоголь, тютюн) у чеку потрібен правильний код УКТ ЗЕД. Програма знайшла товари, де коду немає або він не з тієї групи.",
            "Код пропонується той, що найчастіше стоїть у вашій базі ARM для такої самої групи товарів (для пива окремо скло/пет і банка). Перед внесенням перевірте його, особливо для алкоголю.",
            new[] { ("all", "Усі"), ("none", "Немає коду"), ("wrong", "Схоже, невірний") },
            new[]
            {
                new Col("Товар", nameof(FixRow.Name), ColKind.Bold, new DataGridLength(3, DataGridLengthUnitType.Star)),
                new Col("Код зараз", nameof(FixRow.Old), ColKind.Mono, DataGridLength.Auto),
                new Col("Новий код (можна змінити)", nameof(FixRow.New), ColKind.Edit, new DataGridLength(170)),
                new Col("Акцизна марка", nameof(FixRow.Extra), ColKind.Text, DataGridLength.Auto),
                new Col("Чому", nameof(FixRow.Reason), ColKind.Muted, new DataGridLength(2, DataGridLengthUnitType.Star)),
            },
            "коди УКТ ЗЕД", "Коди УКТ ЗЕД",
            new[] { "Код товару", "Товар", "Код зараз", "Новий код", "Акцизна марка", "Чому" },
            r => new[] { r.Code, r.Name, r.Old.Replace(" ", ""), r.New.Replace(" ", ""), r.Extra, r.Reason },
            Waiting);

        void Load() => page.SetRows(App.State.ExciseSuggestions.Select(s => new FixRow
        {
            Code = s.Product.Code, Name = s.Product.Name.Trim(), Old = ExciseAdvisor.Pretty(s.Current),
            New = ExciseAdvisor.Pretty(s.Suggested), Reason = s.Reason, Extra = s.Etax ? "Так" : "Ні",
            Kind = s.Issue == ExciseIssue.NoCode ? "none" : "wrong",
        }));
        App.State.Changed += () => page.Dispatcher.Invoke(Load);
        Load();
        return page;
    }
}
