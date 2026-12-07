// Виконується у вкладці https://www.atbmarket.com з обраним магазином (Хмельницький)
// через Claude in Chrome або консоль DevTools (F12 -> Console).
// Обходить усі категорії каталогу з пагінацією і пересилає товари на локальний 3_atb_server.ps1.
(async () => {
  const API = 'http://127.0.0.1:8765';
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const get = async url => new DOMParser().parseFromString(await (await fetch(url)).text(), 'text/html');
  const cards = d => [...d.querySelectorAll('.catalog-item')].map(a => {
    const pr = a.querySelector('.product-price__top');
    const unit = (pr?.innerText || '').split('/')[1]?.trim() || '';
    const href = (a.querySelector('.catalog-item__title a') || a.querySelector('a[href*="/product/"]'))?.getAttribute('href') || '';
    return {
      t: a.querySelector('.catalog-item__title')?.innerText.trim(),
      p: parseFloat(pr?.getAttribute('value') || pr?.innerText.replace(',', '.')),
      op: parseFloat(a.querySelector('.product-price__bottom')?.getAttribute('value')) || null,
      w: unit === 'кг',
      u: new URL(href, location.origin).href.split('?')[0],
    };
  }).filter(x => x.t && x.p > 0 && x.u.includes('/product/'));

  const cats = [...new Set([...document.querySelectorAll('a[href*="/catalog/"]')].map(a => a.getAttribute('href').split('?')[0]))];
  window.__atb = { cats: cats.length, catsDone: 0, pages: 0, items: 0, errors: 0 };
  const send = async items => { if (items.length) window.__atb.items = +(await (await fetch(API + '/items', { method: 'POST', body: JSON.stringify(items) })).text()); };

  const crawl = async cat => {
    try {
      const d = await get(cat);
      await send(cards(d)); window.__atb.pages++;
      const last = Math.max(1, ...[...d.querySelectorAll('a[href*="page="]')].map(a => +(a.getAttribute('href').match(/page=(\d+)/) || [])[1] || 1));
      for (let p = 2; p <= last; p++) {
        await sleep(300);
        await send(cards(await get(`${cat}?page=${p}`))); window.__atb.pages++;
      }
    } catch (e) { window.__atb.errors++; await sleep(3000); }
    window.__atb.catsDone++;
  };
  const queue = [...cats];
  const worker = async () => { while (queue.length) { await crawl(queue.shift()); await sleep(300); } };
  await Promise.all([worker(), worker(), worker()]);
  await fetch(API + '/done', { method: 'POST', body: '' });
  window.__atb.finished = true;
})();
