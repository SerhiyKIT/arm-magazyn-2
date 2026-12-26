using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ArmHelper.Core.Models;
using Microsoft.Data.Sqlite;

namespace ArmHelper.Core.Services;

/// <summary>
/// Тестова база: окремий файл на цьому комп'ютері, що відповідає на запити так, як описано в документації API13.
/// Підставляється замість мережі, тому запити до справжнього ARM у тестовому режимі неможливі.
/// Це наша імітація за документацією, а не сервер ARM.
/// </summary>
public sealed class ArmTestBase : HttpMessageHandler
{
    /// <summary>Вигаданий ключ: діє лише тут, справжній ARM його не прийме.</summary>
    public const string TestKey = "a13k1.TEST-TEST-TEST-TEST-TE.TEST-TEST-TEST-TEST-TEST-TEST-TEST-TEST-TES";

    static readonly string[] CardFields =
    {
        "code", "name", "cost", "markup", "price", "unit_type", "quantity", "date_added", "no_discount", "critical_quantity",
        "supplier", "category", "parent_category", "shelf_life_days", "c2", "additional_info", "in_cloud",
    };

    readonly string _cs;
    readonly object _gate = new();

    public ArmTestBase(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        _cs = new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString();
        using var c = Open();
        Exec(c, $"CREATE TABLE IF NOT EXISTS card ({string.Join(", ", CardFields.Select(f => f + (f == "code" ? " TEXT PRIMARY KEY" : " TEXT NOT NULL DEFAULT ''")))})");
        Exec(c, "CREATE TABLE IF NOT EXISTS journal (key TEXT PRIMARY KEY, body TEXT NOT NULL, answer TEXT NOT NULL)");
    }

    public int Count { get { using var c = Open(); using var k = c.CreateCommand(); k.CommandText = "SELECT COUNT(*) FROM card"; return Convert.ToInt32(k.ExecuteScalar()); } }

    /// <summary>Заповнює базу заново копією товарів.</summary>
    public void Reset(IEnumerable<Product> products, IReadOnlyDictionary<string, ArmCard>? cards = null)
    {
        lock (_gate)
        {
            using var c = Open();
            using var t = c.BeginTransaction();
            Exec(c, "DELETE FROM card"); Exec(c, "DELETE FROM journal");
            foreach (var p in products.Where(p => p.Code.Length > 0).DistinctBy(p => p.Code))
            {
                var card = cards?.GetValueOrDefault(p.Code);
                Put(c, new()
                {
                    ["code"] = p.Code, ["name"] = p.Name, ["cost"] = D(p.Cost), ["price"] = D(p.Price), ["quantity"] = D(p.Quantity),
                    ["markup"] = D(p.Cost > 0 ? Math.Round((p.Price / p.Cost - 1) * 100, 2) : 0), ["unit_type"] = p.ByWeight ? "1" : "0",
                    ["no_discount"] = (card?.NoDiscount ?? 0).ToString(), ["category"] = (card?.Category ?? 0).ToString(), ["shelf_life_days"] = (card?.Storage ?? 0).ToString(),
                    ["critical_quantity"] = "0", ["parent_category"] = "0", ["c2"] = "0", ["additional_info"] = "0", ["in_cloud"] = "0",
                });
            }
            t.Commit();
        }
    }

    /// <summary>Змінює поля картки напряму (для перевірок).</summary>
    public void Set(string code, params (string field, string value)[] values)
    {
        lock (_gate)
        {
            using var c = Open();
            var card = Get(c, code) ?? new() { ["code"] = code };
            foreach (var (f, v) in values) card[f] = v;
            Put(c, card);
        }
    }

    public string Read(string code, string field) { using var c = Open(); return Get(c, code)?[field] ?? ""; }

    // ---------- Відповіді ----------

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var text = req.Content is null ? "" : await req.Content.ReadAsStringAsync(ct);
        if (req.RequestUri?.AbsolutePath != "/v1/rpc" || req.Method != HttpMethod.Post) return Error(404, "NOT_FOUND");
        if (req.Headers.Authorization is not { Scheme: "Bearer", Parameter: TestKey }) return Error(401, "UNAUTHORIZED");
        var body = JsonNode.Parse(text)!.AsObject();
        var method = body["method"]?.ToString() ?? "";
        if (body["params"] is not JsonObject p) return Error(422, "INVALID_PARAMETER");
        lock (_gate)
        {
            using var c = Open();
            using var t = c.BeginTransaction();
            string? key = null;
            if (method is "goods.save_card" or "product_batch.bulk_price_update")
            {
                key = req.Headers.TryGetValues("Idempotency-Key", out var v) ? v.First() : null;
                if (key is null || !Regex.IsMatch(key, "^[A-Za-z0-9][A-Za-z0-9._~:+/=-]{7,254}$")) return Error(422, "IDEMPOTENCY_KEY_REQUIRED");
                using var k = c.CreateCommand();
                k.CommandText = "SELECT body, answer FROM journal WHERE key = $k"; k.Parameters.AddWithValue("$k", key);
                using var r = k.ExecuteReader();
                if (r.Read()) return r.GetString(0) == text ? Ok(method, r.GetString(1)) : Error(409, "IDEMPOTENCY_KEY_CONFLICT");
            }
            string? answer;
            try
            {
                answer = method switch
                {
                    "service.ping" => Result("ping"),
                    "product_batch.selected_price_rows" => PriceRows(c, p),
                    "goods.card_main" => CardMain(c, p),
                    "product_batch.bulk_price_update" => BulkPrice(c, p),
                    "goods.save_card" => SaveCard(c, p),
                    _ => null,
                };
            }
            catch (Exception e) when (e is FormatException or InvalidOperationException or KeyNotFoundException) { return Error(422, "INVALID_PARAMETER"); }
            if (answer is null) return Error(404, "METHOD_NOT_FOUND");
            if (key is not null)
            {
                using var k = c.CreateCommand();
                k.CommandText = "INSERT INTO journal VALUES ($k, $b, $a)";
                k.Parameters.AddWithValue("$k", key); k.Parameters.AddWithValue("$b", text); k.Parameters.AddWithValue("$a", answer);
                k.ExecuteNonQuery();
            }
            t.Commit();
            return Ok(method, answer);
        }
    }

    static string PriceRows(SqliteConnection c, JsonObject p)
    {
        Only(p, "codes");
        var codes = p["codes"]!.AsArray();
        if (codes.Count is 0 or > ArmApiClient.MaxReadCodes) throw new FormatException();
        var rows = new JsonArray();
        foreach (var code in codes)
            if (Get(c, code!.GetValue<string>()) is { } k)
                rows.Add(new JsonObject
                {
                    ["code"] = k["code"], ["name"] = k["name"], ["cost"] = k["cost"], ["markup"] = k["markup"], ["price"] = k["price"],
                    ["price_copy"] = k["price"], ["unit_type"] = k["unit_type"], ["quantity"] = k["quantity"], ["price_sum"] = "0.00",
                });
        return Result("selected_price_rows", rows);
    }

    static string CardMain(SqliteConnection c, JsonObject p)
    {
        Only(p, "code");
        var rows = new JsonArray();
        if (Get(c, p["code"]!.GetValue<string>()) is { } k)
            rows.Add(new JsonObject(k.Select(x => KeyValuePair.Create(x.Key, (JsonNode?)x.Value))));
        return Result("card_main", rows);
    }

    static string BulkPrice(SqliteConnection c, JsonObject p)
    {
        Only(p, "tact", "update_main_sk", "update_nac", "update_price", "update_ss", "write_h_nakl_d", "rows");
        bool Flag(string n, bool def) => p[n]?.GetValue<bool>() ?? def;
        var rows = p["rows"]!.AsArray();
        if (rows.Count is 0 or > ArmApiClient.MaxPriceRows) throw new FormatException();
        var n = 0;
        foreach (var r in rows.Select(r => r!.AsObject()))
        {
            Only(r, "code", "old_price", "new_price", "cost", "markup", "currency_rate", "document_number", "currency");
            Num(r["old_price"]!);
            if (Get(c, r["code"]!.GetValue<string>()) is not { } k) continue;
            if (Flag("update_price", true)) k["price"] = Num(r["new_price"]!);
            if (Flag("update_nac", false)) k["markup"] = Num(r["markup"]!);
            if (Flag("update_ss", false)) k["cost"] = Num(r["cost"]!);
            Put(c, k); n++;
        }
        return Result("bulk_price_update", fields: ("affected", n.ToString()));
    }

    static string SaveCard(SqliteConnection c, JsonObject p)
    {
        Only(p, "cat_mode", "code", "has_dopinf", "mode", "nt", "post_name", "quant_reset", "ss", "nac", "price", "ei", "noskid", "incloud", "crit", "sh", "c2", "cat", "dopinf");
        if (p["mode"]?.ToString() != "edit" || p["cat_mode"]?.ToString() != "keep") throw new FormatException(); // решта режимів програмі не потрібна
        if (Get(c, p["code"]!.GetValue<string>()) is not { } k) return Result("save_card", fields: ("affected", "0"));
        // Як в ARM: чого не передали, те стає типовим, тому забуте поле тут теж «зіпсується».
        k["name"] = p["nt"]!.GetValue<string>();
        k["supplier"] = p["post_name"]?.GetValue<string>() ?? "";
        foreach (var (param, field) in new[] { ("ss", "cost"), ("nac", "markup"), ("price", "price"), ("crit", "critical_quantity") })
            k[field] = p[param] is { } v ? Num(v) : "0";
        foreach (var (param, field) in new[] { ("ei", "unit_type"), ("sh", "shelf_life_days"), ("c2", "c2") })
            k[field] = (p[param]?.GetValue<int>() ?? 0).ToString();
        k["no_discount"] = p["noskid"]?.GetValue<bool>() == true ? "1" : "0";
        k["in_cloud"] = p["incloud"]?.GetValue<bool>() == true ? "1" : "0";
        k["additional_info"] = p["has_dopinf"]?.GetValue<bool>() == true ? (p["dopinf"]?.GetValue<int>() ?? 0).ToString() : "0";
        if (p["quant_reset"]?.GetValue<bool>() == true) k["quantity"] = "0";
        Put(c, k);
        return Result("save_card", fields: ("affected", "1"));
    }

    static void Only(JsonObject p, params string[] names) { if (p.Any(x => !names.Contains(x.Key))) throw new FormatException(); }

    static string Num(JsonNode n)
    {
        var s = n.GetValue<string>();
        return Regex.IsMatch(s, @"^-?(0|[1-9][0-9]*)(\.[0-9]{1,8})?$") ? s : throw new FormatException();
    }

    static string Result(string operation, JsonArray? rows = null, params (string name, string value)[] fields)
    {
        var status = new JsonObject { ["code"] = "OK", ["operation"] = operation };
        foreach (var (n, v) in fields) status[n] = v;
        return new JsonObject
        {
            ["upstream"] = new JsonObject { ["name"] = "ТЕСТОВА БАЗА", ["version"] = "1", ["resource"] = "test" },
            ["status"] = status, ["rows"] = rows ?? new JsonArray(),
        }.ToJsonString();
    }

    static HttpResponseMessage Ok(string method, string result) => Json(200, new JsonObject
    {
        ["ok"] = true, ["request_id"] = "test",
        ["data"] = new JsonObject { ["method"] = method, ["result"] = JsonNode.Parse(result), ["id"] = null },
    });

    static HttpResponseMessage Error(int status, string code) => Json(status, new JsonObject
    {
        ["ok"] = false, ["request_id"] = "test",
        ["error"] = new JsonObject { ["code"] = code, ["message"] = code, ["details"] = new JsonObject() },
    });

    static HttpResponseMessage Json(int status, JsonObject o) =>
        new((HttpStatusCode)status) { Content = new StringContent(o.ToJsonString(), Encoding.UTF8, "application/json") };

    // ---------- Файл ----------

    SqliteConnection Open() { var c = new SqliteConnection(_cs); c.Open(); return c; }
    static void Exec(SqliteConnection c, string sql) { using var k = c.CreateCommand(); k.CommandText = sql; k.ExecuteNonQuery(); }
    static string D(decimal v) => v.ToString("0.00######", CultureInfo.InvariantCulture);

    static Dictionary<string, string>? Get(SqliteConnection c, string code)
    {
        using var k = c.CreateCommand();
        k.CommandText = $"SELECT {string.Join(", ", CardFields)} FROM card WHERE code = $c"; k.Parameters.AddWithValue("$c", code);
        using var r = k.ExecuteReader();
        return r.Read() ? CardFields.Select((f, i) => (f, v: r.GetString(i))).ToDictionary(x => x.f, x => x.v) : null;
    }

    static void Put(SqliteConnection c, Dictionary<string, string> card)
    {
        using var k = c.CreateCommand();
        k.CommandText = $"INSERT OR REPLACE INTO card ({string.Join(", ", CardFields)}) VALUES ({string.Join(", ", CardFields.Select(f => "$" + f))})";
        foreach (var f in CardFields) k.Parameters.AddWithValue("$" + f, card.GetValueOrDefault(f, ""));
        k.ExecuteNonQuery();
    }
}
