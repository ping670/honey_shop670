/* HONEY FALL v3 — реалистичен падащ мед във всеки слайд, освен първия (#hero). */
(function () {
  'use strict';

  // Малко на брой, но едри и бавни капки — медът е гъст
  var DRIPS = [
    { x: 7,  len: 70,  fall: 190, dur: 13.0, w: 11 },
    { x: 19, len: 105, fall: 230, dur: 16.0, w: 14 },
    { x: 33, len: 60,  fall: 170, dur: 11.5, w: 10 },
    { x: 47, len: 95,  fall: 220, dur: 15.0, w: 13 },
    { x: 61, len: 75,  fall: 190, dur: 12.5, w: 11 },
    { x: 75, len: 110, fall: 240, dur: 17.0, w: 14 },
    { x: 89, len: 65,  fall: 180, dur: 12.0, w: 10 }
  ];

  function ensureFilter() {
    if (document.getElementById('hf-goo')) return;
    var holder = document.createElement('div');
    holder.setAttribute('aria-hidden', 'true');
    holder.style.cssText = 'position:absolute;width:0;height:0;overflow:hidden';
    holder.innerHTML =
      '<svg xmlns="http://www.w3.org/2000/svg" width="0" height="0"><defs>' +
      '<filter id="hf-goo" x="-5%" y="-5%" width="110%" height="110%" color-interpolation-filters="sRGB">' +
      '<feGaussianBlur in="SourceGraphic" stdDeviation="4.5" result="b"/>' +
      '<feColorMatrix in="b" mode="matrix" values="1 0 0 0 0  0 1 0 0 0  0 0 1 0 0  0 0 0 24 -10" result="g"/>' +
      '<feComposite in="SourceGraphic" in2="g" operator="atop"/>' +
      '</filter>' +
      '<linearGradient id="hf-band" x1="0" y1="0" x2="0" y2="1">' +
      '<stop offset="0" stop-color="#f5ab20"/><stop offset="1" stop-color="#c26405"/></linearGradient>' +
      '</defs></svg>';
    document.body.appendChild(holder);
  }

  // Медният ръб — неравномерен, с по-дебели места над всяка нишка
  function bandSvg() {
    var d = 'M0,0 L1440,0 L1440,9';
    var pts = DRIPS.slice().sort(function (a, b) { return b.x - a.x; });
    pts.forEach(function (p) {
      var cx = p.x * 14.4, r = p.w * 3.2;
      d += ' L' + (cx + r * 1.6) + ',9 Q' + (cx + r * .6) + ',9 ' + (cx + r * .35) + ',15 Q' + cx + ',21 ' +
           (cx - r * .35) + ',15 Q' + (cx - r * .6) + ',9 ' + (cx - r * 1.6) + ',9';
    });
    d += ' L0,9 Z';
    return '<svg class="hf-band" viewBox="0 0 1440 22" preserveAspectRatio="none" aria-hidden="true">' +
           '<path fill="url(#hf-band)" d="' + d + '"/></svg>';
  }

  function glossSvg() {
    return '<svg class="hf-gloss" viewBox="0 0 1440 22" preserveAspectRatio="none" aria-hidden="true">' +
           '<path fill="none" stroke="#fff3c0" stroke-width="1.6" stroke-linecap="round" ' +
           'd="M0,3 C240,5 420,2 720,4 C1000,6 1220,2 1440,4"/></svg>';
  }

  function init() {
    ensureFilter();

    var layers = [];
    document.querySelectorAll('body > section').forEach(function (section) {
      if (section.id === 'hero') return;                       // първият слайд — без мед
      if (section.querySelector(':scope > .hf-layer')) return;

      if (getComputedStyle(section).position === 'static') section.style.position = 'relative';

      var layer = document.createElement('div');
      layer.className = 'hf-layer';
      layer.setAttribute('aria-hidden', 'true');

      var goo = document.createElement('div');
      goo.className = 'hf-goo';
      goo.innerHTML = bandSvg();

      DRIPS.forEach(function (d) {
        var jit = function (v, p) { return v * (1 + (Math.random() - 0.5) * p); };
        var drip = document.createElement('div');
        drip.className = 'hf-drip';
        drip.style.left = (d.x + (Math.random() - 0.5) * 3) + '%';
        drip.style.setProperty('--w', d.w + 'px');
        drip.style.setProperty('--len', Math.round(jit(d.len, 0.2)) + 'px');
        drip.style.setProperty('--fall', Math.round(jit(d.fall, 0.15)) + 'px');
        var dur = jit(d.dur, 0.15);
        drip.style.setProperty('--dur', dur.toFixed(2) + 's');
        drip.style.setProperty('--delay', (-Math.random() * dur).toFixed(2) + 's');
        drip.innerHTML = '<div class="hf-strand"></div><div class="hf-bulb"></div><div class="hf-pool"></div>';
        goo.appendChild(drip);
      });

      layer.appendChild(goo);
      layer.insertAdjacentHTML('beforeend', glossSvg());
      section.insertBefore(layer, section.firstChild);
      layers.push(layer);
    });

    // Пауза на анимацията, когато секцията не се вижда
    if ('IntersectionObserver' in window) {
      var io = new IntersectionObserver(function (entries) {
        entries.forEach(function (e) {
          e.target.querySelector(':scope > .hf-layer').classList.toggle('hf-paused', !e.isIntersecting);
        });
      }, { rootMargin: '200px 0px' });
      layers.forEach(function (l) { io.observe(l.parentElement); });
    }
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
  else init();
})();
