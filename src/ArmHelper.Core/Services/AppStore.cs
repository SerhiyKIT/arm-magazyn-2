using ArmHelper.Core.Models;
using Microsoft.Data.Sqlite;

namespace ArmHelper.Core.Services;

/// <summary>Власна база програми (SQLite): зібрані ціни мереж. Не база ARM.</summary>
public sealed class AppStore
{
    readonly string _cs;

    public AppStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _cs = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
        using var c = Open();
        Exec(c, """
            CREATE TABLE IF NOT EXISTS market_price(
              code TEXT NOT NULL, chain TEXT NOT NULL, title TEXT, price REAL NOT NULL,
              url TEXT, checked_at TEXT NOT NULL, PRIMARY KEY(code, chain));
            CREATE TABLE IF NOT EXISTS market_check(
              id INTEGER PRIMARY KEY AUTOINCREMENT, finished_at TEXT NOT NULL, products INTEGER, found INTEGER);
            """);
    }

    SqliteConnection Open() { var c = new SqliteConnection(_cs); c.Open(); return c; }

    static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
    }

    public void SavePrices(IEnumerable<MarketPrice> prices)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO market_price(code, chain, title, price, url, checked_at) VALUES($c,$ch,$t,$p,$u,$at)
            ON CONFLICT(code, chain) DO UPDATE SET title=$t, price=$p, url=$u, checked_at=$at
            """;
        var pc = cmd.Parameters.Add("$c", SqliteType.Text);
        var pch = cmd.Parameters.Add("$ch", SqliteType.Text);
        var pt = cmd.Parameters.Add("$t", SqliteType.Text);
        var pp = cmd.Parameters.Add("$p", SqliteType.Real);
        var pu = cmd.Parameters.Add("$u", SqliteType.Text);
        var pat = cmd.Parameters.Add("$at", SqliteType.Text);
        foreach (var m in prices)
        {
            pc.Value = m.Code; pch.Value = m.Chain; pt.Value = m.Title; pp.Value = (double)m.Price;
            pu.Value = m.Url; pat.Value = m.CheckedAt.ToString("o");
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Перед новою перевіркою прибираємо старі ціни перевірених товарів, щоб не показувати застарілі.</summary>
    public void ClearPrices(IEnumerable<string> codes)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM market_price WHERE code=$c";
        var p = cmd.Parameters.Add("$c", SqliteType.Text);
        foreach (var code in codes) { p.Value = code; cmd.ExecuteNonQuery(); }
        tx.Commit();
    }

    public void LogCheck(int products, int found)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO market_check(finished_at, products, found) VALUES($at,$n,$f)";
        cmd.Parameters.AddWithValue("$at", DateTime.Now.ToString("o"));
        cmd.Parameters.AddWithValue("$n", products);
        cmd.Parameters.AddWithValue("$f", found);
        cmd.ExecuteNonQuery();
    }

    public DateTime? LastCheck()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT finished_at FROM market_check ORDER BY id DESC LIMIT 1";
        return cmd.ExecuteScalar() is string s ? DateTime.Parse(s) : null;
    }

    public List<MarketPrice> LoadPrices()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT code, chain, title, price, url, checked_at FROM market_price";
        using var r = cmd.ExecuteReader();
        var list = new List<MarketPrice>();
        while (r.Read())
            list.Add(new MarketPrice(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? "" : r.GetString(2),
                (decimal)r.GetDouble(3), r.IsDBNull(4) ? "" : r.GetString(4), DateTime.Parse(r.GetString(5))));
        return list;
    }
}
