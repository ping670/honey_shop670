/* Следене на поръчки, доставки и пари – само за администратори и пчелари (сървърът отказва достъп на останалите). */
(function () {
  'use strict';
  const tr = (s) => window.I18N.t(s);
  const esc = PB.esc;
  const $ = (id) => document.getElementById(id);
  const app = $('app');
  const STATUSES = ['Приета', 'Обработва се', 'Изпратена', 'Доставена', 'Отказана'];
  let status = '';
  let timer = null;

  function denied(msg) {
    app.innerHTML = `<div class="alert error">${esc(tr(msg))}</div><p><a class="pbtn ghost" href="/">${esc(tr('Към началната страница'))}</a></p>`;
  }

  async function init() {
    window.I18N.mountTools($('site-tools'));
    const me = await PB.me(true);
    if (!me) return denied('Тази страница е само за пчелари и администратори. Влезте в акаунта си от началната страница.');
    if (!me.roles.includes('Admin') && !me.roles.includes('Beekeeper')) return denied('Тази страница е достъпна само за пчелари и администратори.');
    await load();
    timer = PB.autoRefresh(() => load(true), 10000);
  }

  async function load(quiet) {
    try {
      const d = await PB.api('/monitor' + (status ? '?status=' + encodeURIComponent(status) : ''));
      render(d);
    } catch (ex) {
      if (ex.status === 401 || ex.status === 403) { clearInterval(timer); return denied(ex.message || 'Нямате достъп.'); }
      if (!quiet) app.innerHTML = `<div class="alert error">${esc(ex.message)}</div>`;
    }
  }

  const card = (label, value, cls) => `<div class="mon-card ${cls || ''}"><span>${esc(tr(label))}</span><b>${value}</b></div>`;

  function payBadge(o) {
    const cls = o.paymentStatus === 'Платена' ? 'ok' : o.paymentStatus === 'Неуспешно плащане' ? 'bad' : '';
    return `<span class="badge ${cls}">${esc(tr(o.paymentStatus))}</span>`;
  }

  function render(d) {
    const m = d.money, v = d.deliveries;
    const active = document.activeElement && document.activeElement.id;
    app.innerHTML = `
      <p class="muted">${esc(tr(d.scope))}</p>
      <h2 class="mon-h">💶 ${esc(tr('Пари'))}</h2>
      <div class="mon-grid">
        ${card('Общ оборот', PB.money(m.revenue))}
        ${card('Получени', PB.money(m.collected), 'good')}
        ${card('Очакват се', PB.money(m.awaiting), 'wait')}
        ${d.allOrders ? card('От доставки', PB.money(m.shipping)) : ''}
      </div>
      <p class="muted"><small>${esc(tr('„Получени“ са платените онлайн и събраните с наложен платеж след доставка. „Очакват се“ са наложен платеж за недоставени поръчки и онлайн плащания в изчакване. Отказаните поръчки не се броят.'))}</small></p>
      <h2 class="mon-h">🚚 ${esc(tr('Доставки'))}</h2>
      <div class="mon-grid">
        ${card('Приети', v.accepted)}${card('Обработват се', v.processing)}${card('Изпратени', v.shipped, 'wait')}${card('Доставени', v.delivered, 'good')}${card('Отказани', v.cancelled)}
      </div>
      <h2 class="mon-h">📦 ${esc(tr('Поръчки'))}</h2>
      <div class="field" style="max-width:260px"><label for="mon-status">${esc(tr('Статус'))}</label>
        <select id="mon-status"><option value="">${esc(tr('Всички'))}</option>
          ${STATUSES.map((s) => `<option value="${esc(s)}" ${s === status ? 'selected' : ''}>${esc(tr(s))}</option>`).join('')}</select></div>
      <div class="table-wrap"><table class="mon-table"><thead><tr>
        <th>${esc(tr('Поръчка'))}</th><th>${esc(tr('Клиент'))}</th><th>${esc(tr('Доставка'))}</th><th>${esc(tr('Плащане'))}</th><th>${esc(tr('Сума'))}</th><th>${esc(tr('Статус'))}</th></tr></thead><tbody>
        ${d.orders.length ? d.orders.map((o) => `<tr>
          <td><b>${esc(o.orderNumber)}</b><br><small>${esc(PB.date(o.createdAt, true))}</small><br><small>${esc(o.items)}</small></td>
          <td>${esc(o.customerName)}<br><small>${esc(o.customerPhone)}</small></td>
          <td>${esc(o.courier)} · ${esc(tr(o.deliveryType))}<br><small>${esc(o.deliveryCity)}, ${esc(o.deliveryAddress)}</small></td>
          <td>${payBadge(o)}<br><small>${esc(o.paymentMethod)}</small></td>
          <td><b>${PB.money(o.amount)}</b></td>
          <td><span class="badge">${esc(tr(o.status))}</span></td></tr>`).join('')
          : `<tr><td colspan="6" class="muted">${esc(tr('Няма поръчки.'))}</td></tr>`}
        </tbody></table></div>`;
    $('mon-status').addEventListener('change', (e) => { status = e.target.value; load(); });
    if (active === 'mon-status') $('mon-status').focus();
  }

  init();
})();
