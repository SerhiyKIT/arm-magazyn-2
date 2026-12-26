using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ArmHelper.Core.Services;

/// <summary>Помилка API ARM зі зрозумілим текстом. <see cref="Code"/> — код з документації API13.</summary>
public sealed class ArmApiException(string code, string message, bool outcomeUnknown = false) : Exception(message)
{
    public string Code { get; } = code;
    /// <summary>Запис міг виконатися: треба перечитати дані, а не надсилати його заново.</summary>
    public bool OutcomeUnknown { get; } = outcomeUnknown;
}

/// <summary>Поточні ціни товару в ARM (product_batch.selected_price_rows).</summary>
public sealed record ArmPriceRow(string Code, string Name, decimal Cost, decimal Markup, decimal Price);

/// <summary>Одна зміна ціни. Собівартість і націнку беремо з ARM, а не з копії каси.</summary>
public sealed record ArmPriceChange(string Code, decimal OldPrice, decimal NewPrice, decimal Cost, decimal Markup);

/// <summary>Картка товару (goods.card_main): усі поля рядками, як їх віддає ARM.</summary>
public sealed record ArmProductCard(IReadOnlyDictionary<string, string> Fields)
{
    public string this[string field] => Fields.GetValueOrDefault(field, "");
    public string Name => this["name"];
}

/// <summary>
/// Клієнт офіційного API ARM («API13», https://api13.arm20.com/manual/).
/// Ключ передається лише в заголовку Authorization і ніде не записується.
/// </summary>
public sealed class ArmApiClient : IDisposable
{
    public const string RealUrl = "https://api13.arm20.com";
    public const int MaxPriceRows = 100, MaxReadCodes = 300;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    readonly HttpClient _http;
    readonly string _key;

    /// <summary>Скільки чекати, якщо сервер просить повторити пізніше (у тестах 0).</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    public ArmApiClient(string key, HttpMessageHandler? handler = null)
    {
        _key = key.Trim();
        // Без переадресацій: ключ не повинен піти на іншу адресу.
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false }, handler is null)
        {
            BaseAddress = new Uri(RealUrl), Timeout = TimeSpan.FromSeconds(60),
        };
    }

    public void Dispose() => _http.Dispose();

    /// <summary>Чи схоже це на постійний ключ з «Інформація про ліцензію».</summary>
    public static bool LooksLikeKey(string key) =>
        System.Text.RegularExpressions.Regex.IsMatch(key.Trim(), @"^a13k1\.[A-Za-z0-9_-]{22}\.[A-Za-z0-9_-]{43}$");

    public static string NewOperationKey(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    // ---------- Методи ----------

    /// <summary>Перевіряє ключ і зв'язок з базою. Нічого не змінює.</summary>
    public Task PingAsync(CancellationToken ct = default) => CallAsync("service.ping", new JsonObject(), null, ct);

    public async Task<List<ArmPriceRow>> GetPricesAsync(IEnumerable<string> codes, CancellationToken ct = default)
    {
        var list = new List<ArmPriceRow>();
        foreach (var part in codes.Distinct().Chunk(MaxReadCodes))
        {
            var r = await CallAsync("product_batch.selected_price_rows",
                new JsonObject { ["codes"] = new JsonArray(part.Select(c => (JsonNode)c).ToArray()) }, null, ct);
            foreach (var row in Rows(r))
                list.Add(new(row["code"], row["name"], Num(row["cost"]), Num(row["markup"]), Num(row["price"])));
        }
        return list;
    }

    /// <summary>Картка товару або null, якщо такого коду немає.</summary>
    public async Task<ArmProductCard?> GetCardAsync(string code, CancellationToken ct = default)
    {
        var r = await CallAsync("goods.card_main", new JsonObject { ["code"] = code }, null, ct);
        return Rows(r).FirstOrDefault() is { } f ? new ArmProductCard(f) : null;
    }

    /// <summary>Змінює ціни продажу (до 100 товарів). Собівартість не змінюється.</summary>
    public Task UpdatePricesAsync(IReadOnlyCollection<ArmPriceChange> changes, bool updateMarkup, string operationKey, CancellationToken ct = default)
    {
        if (changes.Count is 0 or > MaxPriceRows) throw new ArgumentException("За один раз від 1 до 100 товарів.");
        var rows = new JsonArray(changes.Select(c => (JsonNode)new JsonObject
        {
            ["code"] = c.Code, ["old_price"] = Money(c.OldPrice), ["new_price"] = Money(c.NewPrice),
            ["cost"] = c.Cost.ToString("0.########", Inv), ["markup"] = Money(c.Markup),
        }).ToArray());
        return CallAsync("product_batch.bulk_price_update", new JsonObject
        {
            ["update_price"] = true, ["update_nac"] = updateMarkup, ["update_ss"] = false,
            ["update_main_sk"] = false, ["write_h_nakl_d"] = false, ["rows"] = rows,
        }, operationKey, ct);
    }

    /// <summary>
    /// Змінює лише назву. ARM зберігає картку цілком, тому решту полів повертаємо такими, як щойно прочитали.
    /// Якщо якесь поле має незнайомий вигляд, запис не надсилаємо.
    /// </summary>
    public Task RenameAsync(string code, ArmProductCard card, string newName, string operationKey, CancellationToken ct = default)
    {
        var extra = Int(card, "additional_info");
        return CallAsync("goods.save_card", new JsonObject
        {
            ["mode"] = "edit", ["code"] = code, ["nt"] = newName,
            ["cat_mode"] = "keep", ["quant_reset"] = false,
            ["post_name"] = card["supplier"],
            ["ss"] = Dec(card, "cost"), ["nac"] = Dec(card, "markup"), ["price"] = Dec(card, "price"),
            ["crit"] = Dec(card, "critical_quantity"),
            ["ei"] = Int(card, "unit_type"), ["sh"] = Int(card, "shelf_life_days"), ["c2"] = Int(card, "c2"),
            ["noskid"] = Int(card, "no_discount") != 0, ["incloud"] = Int(card, "in_cloud") != 0,
            ["has_dopinf"] = extra != 0, ["dopinf"] = extra,
        }, operationKey, ct);
    }

    static ArmApiException Odd(string field) => new("CARD_FORMAT", $"Незнайоме значення поля «{field}» у картці товару, тому запис не надіслано.");

    static int Int(ArmProductCard c, string field)
    {
        if (!c.Fields.ContainsKey(field)) throw Odd(field);
        var s = c[field].Trim();
        if (s.Length == 0) return 0;
        return decimal.TryParse(s, NumberStyles.Number, Inv, out var v) && v == Math.Truncate(v) && Math.Abs(v) <= int.MaxValue
            ? (int)v : throw Odd(field);
    }

    static string Dec(ArmProductCard c, string field)
    {
        if (!c.Fields.ContainsKey(field)) throw Odd(field);
        var s = c[field].Trim();
        if (s.Length == 0) return "0";
        return decimal.TryParse(s, NumberStyles.Number, Inv, out var v) ? v.ToString("0.########", Inv) : throw Odd(field);
    }

    // ---------- Запит ----------

    async Task<JsonObject> CallAsync(string method, JsonObject prms, string? operationKey, CancellationToken ct)
    {
        var body = new JsonObject { ["method"] = method, ["params"] = prms }.ToJsonString();
        for (var attempt = 1; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/v1/rpc") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
            // Повтор з тим самим ключем операції ARM не виконує двічі.
            if (operationKey is not null) req.Headers.Add("Idempotency-Key", operationKey);

            HttpStatusCode status; string text; TimeSpan? retryAfter;
            try
            {
                using var r = await _http.SendAsync(req, ct);
                status = r.StatusCode;
                text = await r.Content.ReadAsStringAsync(ct);
                retryAfter = r.Headers.RetryAfter?.Delta;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                if (attempt < 3) { await Delay(TimeSpan.FromSeconds(2 * attempt), ct); continue; }
                throw new ArmApiException("NETWORK", "Немає зв'язку із сервером ARM. Перевірте інтернет.", operationKey is not null);
            }

            JsonObject? json = null;
            try { json = JsonNode.Parse(text) as JsonObject; } catch (JsonException) { }
            if (status == HttpStatusCode.OK && json?["ok"] is JsonValue ok && ok.TryGetValue(out bool yes) && yes
                && json["data"]?["result"] is JsonObject result)
                return result;

            var code = json?["error"]?["code"]?.ToString() ?? "HTTP_" + (int)status;
            if ((status == HttpStatusCode.TooManyRequests || code == "IDEMPOTENCY_IN_PROGRESS") && attempt < 6)
            {
                await Delay(retryAfter is { } t && t <= TimeSpan.FromMinutes(2) ? t : TimeSpan.FromSeconds(5 * attempt), ct);
                continue;
            }
            if (operationKey is null && (int)status >= 500 && attempt < 3) { await Delay(TimeSpan.FromSeconds(2 * attempt), ct); continue; }
            throw Explain(status, code, operationKey is not null);
        }
    }

    static ArmApiException Explain(HttpStatusCode status, string code, bool write)
    {
        var unknown = write && (status == HttpStatusCode.OK || (int)status >= 500 || code is "IDEMPOTENCY_RESULT_UNKNOWN" or "IDEMPOTENCY_IN_PROGRESS");
        return new(code, status switch
        {
            HttpStatusCode.Unauthorized => "ARM не прийняв ключ. Перевірте, чи скопійовано його повністю.",
            HttpStatusCode.Forbidden => "Ключ не дає права на цю дію.",
            HttpStatusCode.TooManyRequests => "ARM просить зачекати: забагато запитів. Спробуйте за кілька хвилин.",
            _ when unknown => $"ARM не підтвердив запис ({code}).",
            _ when (int)status >= 500 => $"Сервер ARM тимчасово недоступний ({code}).",
            _ => $"ARM відхилив запит ({code}).",
        }, unknown);
    }

    static IEnumerable<Dictionary<string, string>> Rows(JsonObject result) =>
        (result["rows"] as JsonArray ?? new()).OfType<JsonObject>()
            .Select(o => o.ToDictionary(p => p.Key, p => p.Value?.ToString() ?? ""));

    static decimal Num(string s) => decimal.TryParse(s, NumberStyles.Number, Inv, out var v) ? v
        : throw new ArmApiException("PRICE_FORMAT", "ARM повернув ціну в незнайомому вигляді.");

    static string Money(decimal v) => v.ToString("0.00", Inv);
}
