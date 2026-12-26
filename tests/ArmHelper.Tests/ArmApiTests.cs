using System.Net;
using System.Text;
using ArmHelper.Core.Models;
using ArmHelper.Core.Services;
using Xunit;

namespace ArmHelper.Tests;

public sealed class ArmApiTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "arm-api-" + Guid.NewGuid().ToString("N"));
    readonly ArmTestBase _base;
    readonly Spy _spy;
    readonly ArmApiClient _api;
    readonly ArmWriter _writer;

    /// <summary>Стоїть між клієнтом і тестовою базою: рахує запити й може зіпсувати відповідь.</summary>
    sealed class Spy(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public readonly List<(string body, string? key)> Writes = new();
        public Func<string, HttpResponseMessage?> Before = _ => null;
        public Func<string, HttpResponseMessage, HttpResponseMessage> After = (_, r) => r;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var body = await req.Content!.ReadAsStringAsync(ct);
            if (body.Contains("bulk_price_update") || body.Contains("save_card"))
                Writes.Add((body, req.Headers.TryGetValues("Idempotency-Key", out var v) ? v.First() : null));
            return Before(body) ?? After(body, await base.SendAsync(req, ct));
        }
    }

    public ArmApiTests()
    {
        _base = new ArmTestBase(Path.Combine(_dir, "test.db"));
        _base.Reset(Enumerable.Range(1, 250).Select(i => new Product("10" + i, "Товар " + i, 10m, 15m, 3m, i % 2 == 0, "")));
        _spy = new Spy(_base);
        _api = Client(ArmTestBase.TestKey);
        _writer = new ArmWriter(_api, Path.Combine(_dir, "log"));
    }

    ArmApiClient Client(string key) => new(key, _spy) { Delay = (_, _) => Task.CompletedTask };

    public void Dispose() { _api.Dispose(); try { Directory.Delete(_dir, true); } catch (IOException) { } }

    static ArmEdit Price(string code, string old = "15.00", string @new = "17.90") => new(code, code, old, @new);
    static HttpResponseMessage Status(int code, string error) =>
        new((HttpStatusCode)code) { Content = new StringContent("{\"ok\":false,\"error\":{\"code\":\"" + error + "\"}}", Encoding.UTF8, "application/json") };

    [Fact]
    public void Test_key_has_the_documented_shape()
    {
        Assert.True(ArmApiClient.LooksLikeKey(ArmTestBase.TestKey));
        Assert.False(ArmApiClient.LooksLikeKey("a13s1.abc"));
    }

    [Fact]
    public async Task Wrong_key_is_rejected_with_clear_text()
    {
        await _api.PingAsync();
        var e = await Assert.ThrowsAsync<ArmApiException>(() => Client("a13k1.x").PingAsync());
        Assert.Contains("не прийняв ключ", e.Message);
    }

    [Fact]
    public async Task Prices_change_one_first_then_batches_and_keep_cost()
    {
        var edits = Enumerable.Range(1, 250).Select(i => Price("10" + i)).ToList();
        var r = await _writer.ChangePricesAsync(edits);
        Assert.All(r, x => Assert.Equal(ArmEditState.Done, x.State));
        Assert.Equal(250, r.Count);
        Assert.Equal(4, _spy.Writes.Count); // 1 + 100 + 100 + 49
        Assert.Equal(4, _spy.Writes.Select(w => w.key).Distinct().Count());
        Assert.Equal("17.90", _base.Read("10250", "price"));
        Assert.Equal("79.00", _base.Read("10250", "markup"));
        Assert.Equal("10.00", _base.Read("10250", "cost"));
        Assert.Equal(251, File.ReadAllLines(_writer.LogFile!).Length);
    }

    [Fact]
    public async Task Price_that_differs_in_ARM_is_left_alone()
    {
        _base.Set("101", ("price", "20.00"));
        _base.Set("102", ("price", "17.90"));
        var r = (await _writer.ChangePricesAsync(new[] { Price("101"), Price("102"), Price("немає") })).ToDictionary(x => x.Edit.Code, x => x.State);
        Assert.Equal(ArmEditState.Skipped, r["101"]);
        Assert.Equal(ArmEditState.Already, r["102"]);
        Assert.Equal(ArmEditState.Skipped, r["немає"]);
        Assert.Empty(_spy.Writes);
        Assert.Equal("20.00", _base.Read("101", "price"));
    }

    [Fact]
    public async Task Without_cost_markup_is_not_touched()
    {
        _base.Set("101", ("cost", "0.00"), ("markup", "33.00"));
        Assert.Equal(ArmEditState.Done, (await _writer.ChangePricesAsync(new[] { Price("101") }))[0].State);
        Assert.Equal("33.00", _base.Read("101", "markup"));
    }

    [Fact]
    public async Task Lost_answer_is_retried_with_the_same_operation_key()
    {
        var lost = false;
        _spy.After = (body, r) => { if (!lost && body.Contains("bulk_price_update")) { lost = true; throw new HttpRequestException("обрив"); } return r; };
        Assert.Equal(ArmEditState.Done, (await _writer.ChangePricesAsync(new[] { Price("101") }))[0].State);
        Assert.Equal(2, _spy.Writes.Count);
        Assert.Single(_spy.Writes.Select(w => w.key).Distinct());
    }

    [Fact]
    public async Task Unconfirmed_write_that_happened_counts_as_done()
    {
        _spy.After = (body, r) => body.Contains("bulk_price_update") ? Status(409, "IDEMPOTENCY_RESULT_UNKNOWN") : r;
        Assert.Equal(ArmEditState.Done, (await _writer.ChangePricesAsync(new[] { Price("101") }))[0].State);
    }

    [Fact]
    public async Task First_failure_stops_the_rest()
    {
        _spy.Before = body => body.Contains("bulk_price_update") ? Status(502, "UPSTREAM_FAILURE") : null;
        var r = await _writer.ChangePricesAsync(new[] { Price("101"), Price("102"), Price("103") });
        Assert.Equal(1, r.Count(x => x.State == ArmEditState.Failed));
        Assert.Equal(2, r.Count(x => x.State == ArmEditState.Skipped));
        Assert.Single(_spy.Writes); // помилку сервера під час запису не повторюємо
    }

    [Fact]
    public async Task Rename_keeps_every_other_field()
    {
        var fields = new[] { ("supplier", "ТОВ Приклад"), ("critical_quantity", "2.500"), ("shelf_life_days", "14"), ("c2", "7"),
            ("no_discount", "1"), ("in_cloud", "1"), ("additional_info", "5"), ("category", "73"), ("unit_type", "1") };
        _base.Set("101", fields);
        var r = await _writer.RenameAsync(new[] { new ArmEdit("101", "Товар 1", "Товар 1", "Хліб «Білий» 500 г") });
        Assert.Equal(ArmEditState.Done, r[0].State);
        Assert.Equal("Хліб «Білий» 500 г", _base.Read("101", "name"));
        foreach (var (f, v) in fields) Assert.Equal(f == "critical_quantity" ? "2.5" : v, _base.Read("101", f));
        Assert.Equal("3.00", _base.Read("101", "quantity"));
    }

    [Fact]
    public async Task Rename_stops_when_another_field_changes()
    {
        _spy.After = (body, r) => { if (body.Contains("save_card")) _base.Set("101", ("supplier", "інший")); return r; };
        var r = await _writer.RenameAsync(new[] { new ArmEdit("101", "a", "Товар 1", "А"), new ArmEdit("102", "b", "Товар 2", "Б") });
        Assert.Equal(ArmEditState.Failed, r[0].State);
        Assert.Contains("supplier", r[0].Note);
        Assert.Equal(ArmEditState.Skipped, r[1].State);
        Assert.Equal("Товар 2", _base.Read("102", "name"));
    }

    [Fact]
    public async Task Rename_skips_a_name_changed_in_ARM_and_odd_cards()
    {
        _base.Set("101", ("name", "Інша назва"));
        _base.Set("102", ("unit_type", "кг"));
        Assert.Equal(ArmEditState.Skipped, (await _writer.RenameAsync(new[] { new ArmEdit("101", "a", "Товар 1", "А") }))[0].State);
        var odd = (await _writer.RenameAsync(new[] { new ArmEdit("102", "b", "Товар 2", "Б") }))[0];
        Assert.Equal(ArmEditState.Failed, odd.State);
        Assert.Contains("не надіслано", odd.Note);
        Assert.Empty(_spy.Writes);
    }
}
