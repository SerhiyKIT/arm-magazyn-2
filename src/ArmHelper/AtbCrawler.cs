using System.IO;
using System.Text.Json;
using System.Windows;
using ArmHelper.Core.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ArmHelper;

/// <summary>
/// Збирає каталог АТБ: сайт не пускає звичайні запити програм, тому відкриваємо його
/// у вбудованому браузері (WebView2, той самий рушій, що й Edge) у прихованому вікні
/// і обходимо всі категорії каталогу сторінка за сторінкою. Штрихкодів на сайті АТБ немає,
/// тому далі товари зіставляються з нашими за назвою (NameMatcher).
/// Нічого не купує і нічого не вводить на сайті, лише читає сторінки каталогу.
/// </summary>
public static class AtbCrawler
{
    const string Home = "https://www.atbmarket.com/";

    // Виконується на сторінці АТБ. Збирає картки товарів з усіх категорій
    // і передає їх програмі через window.chrome.webview.postMessage.
    const string Script = """
        (async () => {
          if (window.__mm) return 'already';
          window.__mm = true;
          const post = m => window.chrome.webview.postMessage(m);
          const sleep = ms => new Promise(r => setTimeout(r, ms));
          const get = async url => {
            const r = await fetch(url, { credentials: 'include' });
            if (!r.ok) throw new Error('HTTP ' + r.status);
            return new DOMParser().parseFromString(await r.text(), 'text/html');
          };
          const num = s => parseFloat(String(s || '').replace(',', '.').replace(/[^\d.]/g, ''));
          const cards = d => [...d.querySelectorAll('.catalog-item')].map(a => {
            const pr = a.querySelector('.product-price__top');
            const unit = (pr?.innerText || '').split('/')[1]?.trim() || '';
            const link = a.querySelector('.catalog-item__title a') || a.querySelector('a[href*="/product/"]');
            const href = link?.getAttribute('href') || '';
            return {
              t: (a.querySelector('.catalog-item__title')?.innerText || '').trim(),
              p: num(pr?.getAttribute('value') || pr?.innerText),
              w: unit === 'кг',
              u: new URL(href, location.origin).href.split('?')[0],
            };
          }).filter(x => x.t && x.p > 0 && x.u.includes('/product/'));

          const links = d => [...d.querySelectorAll('a[href*="/catalog/"]')]
            .map(a => new URL(a.getAttribute('href'), location.origin))
            .filter(u => u.origin === location.origin)
            .map(u => u.href.split('?')[0].split('#')[0]);
          const seen = new Set(links(document));
          const cats = [...seen];
          if (!cats.length) { post({ type: 'nocats' }); window.__mm = false; return 'nocats'; }
          let done = 0, errors = 0;
          post({ type: 'progress', done, total: seen.size });
          const crawl = async cat => {
            try {
              const d = await get(cat);
              post({ type: 'items', items: cards(d) });
              // Підкатегорії, яких немає в головному меню, теж обходимо.
              for (const l of links(d)) if (!seen.has(l)) { seen.add(l); queue.push(l); }
              const last = Math.max(1, ...[...d.querySelectorAll('a[href*="page="]')]
                .map(a => +((a.getAttribute('href').match(/page=(\d+)/) || [])[1] || 1)));
              for (let p = 2; p <= last; p++) {
                await sleep(300);
                post({ type: 'items', items: cards(await get(cat + '?page=' + p)) });
              }
            } catch (e) { errors++; await sleep(3000); }
            done++;
            post({ type: 'progress', done, total: seen.size });
          };
          const queue = [...cats];
          const worker = async () => { while (queue.length) { await crawl(queue.shift()); await sleep(300); } };
          await Promise.all([worker(), worker(), worker()]);
          post({ type: 'done', errors });
          return 'ok';
        })();
        """;

    sealed record Card(string t, decimal p, bool w, string u);

    sealed record Msg(string type, int done, int total, int errors, List<Card>? items);

    /// <summary>
    /// Обходить каталог. Після зупинки повертає все, що встигли зібрати (complete = false).
    /// Викликати з потоку інтерфейсу.
    /// </summary>
    public static async Task<(List<CatalogItem> items, bool complete)> CrawlAsync(
        IProgress<(int done, int total)> progress, CancellationToken ct)
    {
        var items = new Dictionary<string, CatalogItem>();
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gotCats = false;

        // Вікно за межами екрана: WebView2 працює лише всередині вікна.
        var win = new Window
        {
            Width = 1024, Height = 768, Left = -20000, Top = -20000,
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
            Title = "АТБ — збір цін",
        };
        var web = new WebView2();
        win.Content = web;
        win.Show();
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.DataDir, "WebView2"));
            await web.EnsureCoreWebView2Async(env);
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            // Не відкриваємо нових вікон, якщо сайт спробує.
            core.NewWindowRequested += (_, e) => e.Handled = true;

            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            core.WebMessageReceived += (_, e) =>
            {
                Msg? m;
                try { m = JsonSerializer.Deserialize<Msg>(e.WebMessageAsJson, opts); } catch { return; }
                switch (m?.type)
                {
                    case "items":
                        foreach (var c in m.items ?? new())
                            items[c.u] = new CatalogItem(c.t, Math.Round(c.p, 2), c.u, c.w);
                        break;
                    case "progress":
                        gotCats = true;
                        progress.Report((m.done, m.total));
                        break;
                    case "done":
                        finished.TrySetResult(true);
                        break;
                }
            };

            var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            core.NavigationCompleted += (_, e) => loaded.TrySetResult(e.IsSuccess);
            core.Navigate(Home);
            using (ct.Register(() => { loaded.TrySetCanceled(); finished.TrySetCanceled(); }))
            {
                await loaded.Task;
                // Сайт може спершу показати перевірку «чи ви людина» — пробуємо кілька разів, поки не з'явиться меню каталогу.
                for (var i = 0; i < 12 && !gotCats; i++)
                {
                    await Task.Delay(i == 0 ? 2000 : 5000, ct);
                    await core.ExecuteScriptAsync(Script);
                    await Task.Delay(1500, ct);
                }
                if (!gotCats) throw new InvalidOperationException("сайт АТБ не відкрився (не видно каталогу)");
                await finished.Task;
            }
            return (items.Values.ToList(), true);
        }
        catch (OperationCanceledException)
        {
            return (items.Values.ToList(), false);
        }
        finally
        {
            win.Close();
        }
    }
}
