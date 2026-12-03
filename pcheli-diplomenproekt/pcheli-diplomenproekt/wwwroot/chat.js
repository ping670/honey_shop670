/* Чат само за пчелари и администратори (сървърът отказва достъп на останалите).
   Лични разговори админ ↔ пчелар (няма общ чат). Админът вижда за всеки пчелар поръчки, пари и наличности. */
(function () {
  'use strict';
  const tr = (s) => window.I18N.t(s);
  const esc = PB.esc;
  const $ = (id) => document.getElementById(id);
  const app = $('app');
  const POLL_MS = 2000;
  const MAX_FILE = 10 * 1024 * 1024;
  const MAX_VOICE_MS = 2 * 60 * 1000;
  const ACCEPT = 'image/jpeg,image/png,image/webp,image/gif,audio/*,.pdf,.doc,.docx,.xls,.xlsx,.odt,.ods,.txt,.csv,.zip';
  let me = null, isAdmin = false;
  let contacts = [];
  let thread = null;      // id на пчелина (null = още не е избран разговор)
  let lastId = 0;
  let timer = null;
  let msgs = new Map();   // показаните съобщения по id
  let pending = null;     // прикачен файл или запис, чакащ изпращане
  let editing = null;     // съобщението, което се коригира
  let recorder = null;
  let needsRead = false;  // има показани, но още неотбелязани като прочетени съобщения на другия
  let typingSentAt = 0;
  let ticking = false;
  let offline = false;    // последното опресняване е неуспешно

  const contactById = (id) => contacts.find((c) => c.id === id);

  async function init() {
    window.I18N.mountTools($('site-tools'));
    me = await PB.me(true);
    const roles = (me && me.roles) || [];
    isAdmin = roles.includes('Admin');
    if (!me) return denied('Чатът е само за пчелари и администратори. Влезте в акаунта си от началната страница.');
    if (!isAdmin && !roles.includes('Beekeeper')) return denied('Чатът е достъпен само за пчелари и администратори.');
    try { contacts = await PB.api('/chat/contacts'); } catch (e) { contacts = []; }
    renderShell();
    await openThread(isAdmin ? null : (contacts[0] ? contacts[0].id : null));
    timer = setInterval(tick, POLL_MS);
    document.addEventListener('visibilitychange', tick);
    // поръчки, пари и наличности на избрания пчелар – актуални при нови поръчки и плащания
    PB.autoRefresh(() => { if (isAdmin && thread !== null) loadInfo(thread, true); }, 10000);
  }

  function denied(msg) {
    app.innerHTML = `<div class="alert error">${esc(tr(msg))}</div><p><a class="pbtn ghost" href="/">${esc(tr('Към началната страница'))}</a></p>`;
  }

  // ---------- Рамка ----------
  function renderShell() {
    app.innerHTML = `<div class="chat-layout ${isAdmin ? 'with-info' : ''}">
      <aside class="chat-side" aria-label="${esc(tr('Разговори'))}">
        ${isAdmin ? `<input id="chat-filter" class="chat-filter" type="search" placeholder="${esc(tr('Търсене на пчелар...'))}" aria-label="${esc(tr('Търсене на пчелар'))}">` : ''}
        <div id="chat-convs"></div>
      </aside>
      <section class="chat-box">
        <h2 id="chat-title" class="chat-title"></h2>
        <div id="chat-list" class="chat-list" role="log" aria-live="polite" aria-label="${esc(tr('Съобщения'))}"></div>
        <div id="chat-typing" class="chat-typing" aria-live="polite"></div>
        <div id="chat-draft" class="chat-draft hidden"></div>
        <form id="chat-form" class="chat-form" autocomplete="off">
          <input type="file" id="chat-file" class="hidden" accept="${ACCEPT}">
          <button type="button" class="pbtn ghost chat-tool" id="chat-attach" title="${esc(tr('Прикачи файл или снимка'))}" aria-label="${esc(tr('Прикачи файл или снимка'))}">📎</button>
          <button type="button" class="pbtn ghost chat-tool" id="chat-mic" title="${esc(tr('Гласово съобщение'))}" aria-label="${esc(tr('Гласово съобщение'))}">🎤</button>
          <textarea id="chat-text" rows="2" maxlength="1000" placeholder="${esc(tr('Напишете съобщение...'))}" aria-label="${esc(tr('Съобщение'))}"></textarea>
          <button class="pbtn primary" id="chat-send">${esc(tr('Изпрати'))}</button>
        </form>
        <div id="chat-err" class="alert error hidden" role="alert"></div>
      </section>
      ${isAdmin ? '<aside id="chat-info" class="chat-info" aria-live="polite"></aside>' : ''}
    </div>`;
    renderConvs();
    $('chat-form').addEventListener('submit', send);
    $('chat-text').addEventListener('keydown', (e) => {
      if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); $('chat-form').requestSubmit(); }
    });
    app.querySelector('.chat-side').addEventListener('click', (e) => {
      const b = e.target.closest('[data-t]');
      if (b) openThread(Number(b.dataset.t));
    });
    const f = $('chat-filter');
    if (f) f.addEventListener('input', renderConvs);
    $('chat-text').addEventListener('input', sendTyping);
    $('chat-attach').addEventListener('click', () => $('chat-file').click());
    $('chat-file').addEventListener('change', (e) => { pick(e.target.files[0]); e.target.value = ''; });
    $('chat-mic').addEventListener('click', toggleRecording);
    $('chat-draft').addEventListener('click', (e) => {
      if (e.target.closest('[data-drop]')) { pending = null; renderDraft(); }
      if (e.target.closest('[data-stop-edit]')) resetComposer();
    });
    $('chat-list').addEventListener('click', async (e) => {
      const edit = e.target.closest('[data-edit]');
      if (edit) return startEdit(msgs.get(Number(edit.dataset.edit)));
      const b = e.target.closest('[data-del]');
      if (!b || !confirm(tr('Да се изтрие ли съобщението?'))) return;
      try {
        await PB.api('/chat/' + b.dataset.del, { method: 'DELETE' });
        removeMsg(Number(b.dataset.del));
      } catch (ex) { showErr(ex.message); }
    });
  }

  function renderConvs() {
    const q = (($('chat-filter') || {}).value || '').trim().toLowerCase();
    const list = contacts.filter((c) => !q || (c.apiaryName + ' ' + c.fullName + ' ' + c.city).toLowerCase().includes(q));
    $('chat-convs').innerHTML = list.map((c) => `<button type="button" class="chat-conv ${c.id === thread ? 'active' : ''}" data-t="${c.id}">
        <b>🐝 ${esc(isAdmin ? c.apiaryName : tr('Администратор'))}</b>
        <small>${esc(c.lastText || (isAdmin ? greeting(c) : tr('Започнете разговор с администратор')))}</small></button>`).join('')
      || `<p class="muted" style="padding:8px">${esc(tr('Няма пчелари.'))}</p>`;
  }

  const greeting = (c) => `Здравей! 👋 Аз съм ${c.fullName} от пчелин „${c.apiaryName}“${c.city ? ', ' + c.city : ''}.`;

  // ---------- Разговор ----------
  async function openThread(t) {
    thread = t;
    lastId = 0;
    msgs = new Map();
    needsRead = false;
    resetComposer();
    $('chat-typing').textContent = '';
    showErr('');
    renderConvs();
    const c = t === null ? null : contactById(t);
    const none = t === null;
    $('chat-title').textContent = none ? tr('Изберете пчелар от списъка вляво') : '🐝 ' + (isAdmin && c ? c.apiaryName : tr('Разговор с администратор'));
    $('chat-list').innerHTML = '';
    ['chat-text', 'chat-send', 'chat-attach', 'chat-mic'].forEach((id) => { $(id).disabled = none; });
    if (none) { if (isAdmin) loadInfo(null); return; }
    // Автоматичният поздрав на пчеларя е първото съобщение в личния му разговор (не се записва в базата)
    if (t !== null && c) {
      $('chat-list').insertAdjacentHTML('beforeend', `<div class="chat-msg greet"><div class="chat-meta"><b>${esc(c.apiaryName)}</b>
        <span class="badge">${esc(tr('Автоматичен поздрав'))}</span></div><div class="chat-text">${esc(greeting(c))}</div></div>`);
    }
    if (isAdmin) loadInfo(t);
    await poll(true);
    await sync();
    await markRead();
  }

  async function loadInfo(t, silent) {
    const host = $('chat-info');
    if (!host) return;
    if (t === null) { host.innerHTML = `<p class="muted">${esc(tr('Изберете пчелар от списъка, за да видите поръчките, парите и наличния му мед.'))}</p>`; return; }
    if (!silent) host.innerHTML = `<p class="muted">${esc(tr('Зареждане...'))}</p>`;
    try {
      const o = await PB.api('/chat/overview/' + t);
      if (t !== thread) return;
      host.innerHTML = infoHtml(o);
    } catch (ex) { if (!silent) host.innerHTML = `<div class="alert error">${esc(ex.message)}</div>`; }
  }

  const stat = (label, val, cls) => `<div class="mon-card ${cls || ''}"><span>${esc(tr(label))}</span><b>${val}</b></div>`;

  function infoHtml(o) {
    return `<h3>${esc(o.apiaryName)}</h3><p class="muted">${esc(o.fullName)}</p>
      <div class="chat-stats">${stat('Оборот', PB.money(o.revenue))}${stat('Получени', PB.money(o.collected), 'good')}${stat('Очакват се', PB.money(o.awaiting), 'wait')}
        ${stat('Разходи', PB.money(o.costs))}${stat('Поръчки', o.ordersCount)}${stat('Неприключени', o.openOrders, 'wait')}</div>
      <p class="muted"><small>${esc(tr('Разходи: дадени отстъпки и платена доставка по поръчки само на този пчелар.'))}</small></p>
      <h4>🍯 ${esc(tr('Наличен мед'))}: ${o.honeyStock} ${esc(tr('бр.'))}</h4>
      <ul class="chat-stock">${o.stock.length ? o.stock.map((s) => `<li class="${s.low ? 'low' : ''}"><span>${esc(s.product)} <small>${esc(s.label)}</small></span><b>${s.stock}</b></li>`).join('')
        : `<li class="muted">${esc(tr('Няма продукти.'))}</li>`}</ul>
      <h4>📦 ${esc(tr('Последни поръчки'))}</h4>
      <ul class="chat-orders">${o.orders.length ? o.orders.map((x) => `<li><b>${esc(x.orderNumber)}</b> · ${PB.money(x.amount)}
        <span class="badge">${esc(tr(x.status))}</span><br><small>${esc(PB.date(x.createdAt))} · ${esc(x.courier)} · ${esc(x.deliveryCity)} · ${esc(tr(x.paymentStatus))}</small><br><small>${esc(x.items)}</small></li>`).join('')
        : `<li class="muted">${esc(tr('Няма поръчки.'))}</li>`}</ul>`;
  }

  // ---------- Съобщения ----------
  function showErr(msg) { const el = $('chat-err'); if (!el) return; el.textContent = msg; el.classList.toggle('hidden', !msg); }

  const fileUrl = (m) => '/api/chat/' + m.id + '/file' + (m.editedAt ? '?v=' + Date.parse(m.editedAt) : '');
  const size = (n) => (n >= 1048576 ? (n / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(n / 1024)) + ' KB');

  function attachmentHtml(m) {
    if (!m.attachmentKind) return '';
    const url = esc(fileUrl(m)), name = esc(m.attachmentName);
    if (m.attachmentKind === 'image') return `<a href="${url}" target="_blank" rel="noopener"><img class="chat-img" src="${url}" alt="${name}"></a>`;
    if (m.attachmentKind === 'audio') return `<audio class="chat-audio" controls preload="metadata" src="${url}"></audio>`;
    return `<a class="chat-file" href="${url}" download="${name}">📄 <span>${name}</span> <small>${size(m.attachmentSize)}</small></a>`;
  }

  function msgHtml(m) {
    const canDel = m.mine || isAdmin;
    return `<div class="chat-msg ${m.mine ? 'mine' : ''}" data-id="${m.id}">
      <div class="chat-meta"><b>${esc(m.authorName)}</b>${m.isAdmin ? ` <span class="badge">${esc(tr('Админ'))}</span>` : ''}
        <time>${esc(PB.date(m.createdAt, true))}</time>
        ${m.mine ? `<button type="button" class="chat-del" data-edit="${m.id}" title="${esc(tr('Коригирай'))}" aria-label="${esc(tr('Коригирай'))}">✎</button>` : ''}
        ${canDel ? `<button type="button" class="chat-del" data-del="${m.id}" title="${esc(tr('Изтрий'))}" aria-label="${esc(tr('Изтрий'))}">✕</button>` : ''}</div>
      ${attachmentHtml(m)}
      ${m.text ? `<div class="chat-text">${esc(m.text)}</div>` : ''}
      ${m.editedAt || m.mine ? `<div class="chat-status">${m.editedAt ? `<span>${esc(tr('редактирано'))}</span>` : ''}
        ${m.mine ? `<span class="${m.readAt ? 'seen' : ''}">${m.readAt ? '✓✓ ' + esc(tr('Прочетено')) : '✓ ' + esc(tr('Изпратено'))}</span>` : ''}</div>` : ''}</div>`;
  }

  const msgEl = (id) => $('chat-list').querySelector(`.chat-msg[data-id="${id}"]`);
  const atBottom = (list) => list.scrollHeight - list.scrollTop - list.clientHeight < 80;

  function append(items, scroll) {
    const list = $('chat-list');
    const fresh = items.filter((m) => !msgs.has(m.id));
    if (!list || !fresh.length) return;
    const stick = scroll || atBottom(list);
    fresh.forEach((m) => { msgs.set(m.id, m); if (!m.mine) needsRead = true; });
    list.insertAdjacentHTML('beforeend', fresh.map(msgHtml).join(''));
    lastId = Math.max(lastId, ...fresh.map((m) => m.id));
    if (stick) {
      list.scrollTop = list.scrollHeight;
      // снимките получават височина след зареждане
      list.querySelectorAll('.chat-img').forEach((i) => { if (!i.complete) i.addEventListener('load', () => { list.scrollTop = list.scrollHeight; }, { once: true }); });
    }
  }

  function replaceMsg(m) {
    msgs.set(m.id, m);
    const el = msgEl(m.id);
    if (el) el.outerHTML = msgHtml(m);
  }

  function removeMsg(id) {
    msgs.delete(id);
    const el = msgEl(id);
    if (el) el.remove();
    if (editing && editing.id === id) resetComposer();
  }

  // ---------- Опресняване ----------
  async function tick() {
    if (ticking || document.hidden || thread === null) return;
    ticking = true;
    try { await poll(); await sync(); await markRead(); }
    finally { ticking = false; }
  }

  async function poll(first) {
    const t = thread;
    if (t === null) return;
    try {
      const items = await PB.api('/chat?after=' + lastId + '&thread=' + t);
      if (t !== thread) return; // сменен е разговорът, докато е чакал отговор
      append(items, first);
      // чистим само собствената си грешка – иначе отказ при изпращане изчезва веднага
      if (offline) { offline = false; showErr(''); }
    } catch (ex) {
      if (ex.status === 401 || ex.status === 403) { clearInterval(timer); return denied(ex.message || 'Нямате достъп.'); }
      offline = true;
      showErr(ex.message);
    }
  }

  // Изтрити, коригирани и прочетени съобщения + дали другият пише
  async function sync() {
    const t = thread;
    if (t === null) return;
    const known = [...msgs.keys()]; // само тях можем да сметнем за изтрити; новите междувременно не пипаме
    let s;
    try { s = await PB.api(`/chat/state?thread=${t}&from=${known.length ? Math.min(...known) : 0}`); }
    catch (e) { return; }
    if (t !== thread) return;
    const alive = new Set(s.ids), read = new Set(s.read);
    known.filter((id) => !alive.has(id)).forEach(removeMsg);
    s.edited.forEach((m) => {
      const old = msgs.get(m.id);
      if (!old || old.editedAt === m.editedAt) return;
      replaceMsg(m);
      if (!m.mine) needsRead = true;
    });
    msgs.forEach((m) => {
      if (m.mine && !!m.readAt !== read.has(m.id)) replaceMsg({ ...m, readAt: read.has(m.id) ? new Date().toISOString() : null });
    });
    $('chat-typing').textContent = s.typing ? `${s.typing === 'Администратор' ? tr(s.typing) : s.typing} ${tr('пише…')}` : '';
  }

  async function markRead() {
    if (!needsRead || document.hidden || thread === null) return;
    needsRead = false;
    try { await PB.api('/chat/read', { method: 'POST', body: JSON.stringify({ thread, upTo: lastId }) }); }
    catch (e) { needsRead = true; }
  }

  function sendTyping() {
    if (thread === null || editing || !$('chat-text').value.trim() || Date.now() - typingSentAt < 2000) return;
    typingSentAt = Date.now();
    PB.api('/chat/typing', { method: 'POST', body: JSON.stringify({ thread }) }).catch(() => { /* не е важно */ });
  }

  // ---------- Писане, прикачване, корекция ----------
  function renderDraft() {
    const host = $('chat-draft');
    const parts = [];
    if (editing) parts.push(`<span>✎ ${esc(tr('Корекция на съобщение'))}${editing.attachmentKind ? ` <small>(${esc(tr('нов файл или запис заменя стария'))})</small>` : ''}</span>
      <button type="button" class="chat-del" data-stop-edit>${esc(tr('Отказ'))}</button>`);
    if (recorder) parts.push(`<span class="rec">● ${esc(tr('Записва се… натиснете ⏹ за край'))}</span>`);
    if (pending) parts.push(`<span>${pending.type.startsWith('audio/') ? '🎤' : '📎'} ${esc(pending.name)} <small>${size(pending.size)}</small></span>
      ${pending.type.startsWith('audio/') ? `<audio controls src="${URL.createObjectURL(pending)}"></audio>` : ''}
      <button type="button" class="chat-del" data-drop title="${esc(tr('Премахни'))}" aria-label="${esc(tr('Премахни'))}">✕</button>`);
    host.innerHTML = parts.join('');
    host.classList.toggle('hidden', !parts.length);
  }

  function pick(file) {
    if (!file) return;
    if (file.size > MAX_FILE) return showErr(tr('Файлът е твърде голям (максимум 10 МБ).'));
    showErr('');
    pending = file;
    renderDraft();
  }

  function startEdit(m) {
    if (!m) return;
    stopRecording(true);
    editing = m;
    pending = null;
    $('chat-text').value = m.text;
    $('chat-send').textContent = tr('Запази');
    renderDraft();
    $('chat-text').focus();
  }

  function resetComposer() {
    stopRecording(true);
    editing = null;
    pending = null;
    if (!$('chat-text')) return;
    $('chat-text').value = '';
    $('chat-send').textContent = tr('Изпрати');
    renderDraft();
  }

  async function toggleRecording() {
    if (recorder) return stopRecording(false);
    if (!navigator.mediaDevices || !window.MediaRecorder) return showErr(tr('Браузърът не поддържа запис на звук (нужен е HTTPS или localhost).'));
    let stream;
    try { stream = await navigator.mediaDevices.getUserMedia({ audio: true }); }
    catch (e) { return showErr(tr('Няма достъп до микрофона. Разрешете го в браузъра.')); }
    const chunks = [];
    const rec = new MediaRecorder(stream);
    const startedIn = thread;
    rec.addEventListener('dataavailable', (e) => chunks.push(e.data));
    rec.addEventListener('stop', () => {
      stream.getTracks().forEach((x) => x.stop());
      clearTimeout(rec.limit);
      $('chat-mic').textContent = '🎤';
      if (recorder === rec) recorder = null;
      if (!rec.discard && thread === startedIn) {
        const type = (rec.mimeType || 'audio/webm').split(';')[0];
        const ext = type.includes('mp4') ? 'm4a' : type.includes('ogg') ? 'ogg' : 'webm';
        pick(new File(chunks, `${tr('гласово-съобщение')}.${ext}`, { type }));
      }
      renderDraft();
    });
    recorder = rec;
    pending = null;
    rec.start();
    rec.limit = setTimeout(() => stopRecording(false), MAX_VOICE_MS);
    $('chat-mic').textContent = '⏹';
    showErr('');
    renderDraft();
  }

  function stopRecording(discard) {
    if (!recorder) return;
    const rec = recorder;
    recorder = null;
    rec.discard = discard;
    if (rec.state !== 'inactive') rec.stop();
  }

  async function send(e) {
    e.preventDefault();
    if (recorder) return showErr(tr('Първо спрете записа.'));
    const text = $('chat-text').value.trim();
    const hasOld = editing && editing.attachmentKind;
    if (thread === null || (!text && !pending && !hasOld)) return;
    const t = thread, edited = editing;
    const data = new FormData();
    data.append('thread', t);
    data.append('text', text);
    if (pending) data.append('file', pending);
    $('chat-send').disabled = true;
    try {
      const m = await PB.api(edited ? '/chat/' + edited.id : '/chat', { method: edited ? 'PUT' : 'POST', body: data });
      if (t === thread) {
        resetComposer();
        if (edited) replaceMsg(m); else { await poll(); append([m], true); $('chat-list').scrollTop = $('chat-list').scrollHeight; }
        const c = contactById(t);
        if (c && m.id >= lastId) {
          const preview = m.text || (m.attachmentKind === 'image' ? '📷 ' + tr('Снимка') : m.attachmentKind === 'audio' ? '🎤 ' + tr('Гласово съобщение') : '📎 ' + m.attachmentName);
          c.lastText = preview.length > 60 ? preview.slice(0, 60) + '…' : preview;
          renderConvs();
        }
        showErr('');
      }
    } catch (ex) { showErr(ex.message); }
    $('chat-send').disabled = thread === null;
    $('chat-text').focus();
  }

  init();
})();
