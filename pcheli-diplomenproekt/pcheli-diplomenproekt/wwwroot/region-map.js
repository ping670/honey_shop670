/* ==========================================================================
   Карта „Пчелините по региони“ (Leaflet + OpenStreetMap, без API ключ).
   Един кръг на регион с брой пчелари; app.js подава броя през RegionMap.update().
   ========================================================================== */
(function () {
  'use strict';

  const BOUNDS = [[40.9, 21.8], [44.5, 29.2]];

  // Център и приближение на всеки регион
  const REGIONS = {
    'Странджа':         { pos: [42.05, 27.5], zoom: 9 },
    'Родопи':           { pos: [41.65, 24.7], zoom: 9 },
    'Тракия':           { pos: [42.2, 25.0],  zoom: 8.5 },
    'Добруджа':         { pos: [43.75, 27.7], zoom: 9 },
    'Дунавска равнина': { pos: [43.6, 24.8],  zoom: 8 },
    'Стара планина':    { pos: [42.85, 25.0], zoom: 8 },
    'Пирин и Рила':     { pos: [42.0, 23.4],  zoom: 9 }
  };

  // Координати на градовете (ключ — малки букви, без „гр.“/„с.“). За нов град се добавя ред тук.
  const CITIES = {
    'софия': [42.6977, 23.3219], 'пловдив': [42.1354, 24.7453], 'варна': [43.2141, 27.9147],
    'бургас': [42.5048, 27.4626], 'русе': [43.8356, 25.9657], 'стара загора': [42.4258, 25.6345],
    'плевен': [43.417, 24.6067], 'сливен': [42.6816, 26.3229], 'добрич': [43.5726, 27.8273],
    'шумен': [43.2706, 26.9229], 'перник': [42.6052, 23.0378], 'хасково': [41.9344, 25.5554],
    'ямбол': [42.4842, 26.5035], 'пазарджик': [42.1928, 24.3336], 'благоевград': [42.0209, 23.0943],
    'велико търново': [43.0757, 25.6172], 'враца': [43.2102, 23.5529], 'габрово': [42.8742, 25.3187],
    'асеновград': [41.9997, 24.8756], 'видин': [43.99, 22.8725], 'казанлък': [42.6194, 25.3999],
    'кюстендил': [42.2839, 22.6911], 'монтана': [43.4085, 23.2257], 'димитровград': [42.0582, 25.5956],
    'търговище': [43.2512, 26.5723], 'ловеч': [43.1370, 24.7144], 'силистра': [44.1172, 27.2606],
    'разград': [43.5256, 26.5241], 'смолян': [41.5774, 24.7011], 'кърджали': [41.6338, 25.3777],
    'сандански': [41.5683, 23.2816], 'петрич': [41.3977, 23.2067], 'несебър': [42.6593, 27.7358],
    'поморие': [42.5586, 27.6197], 'созопол': [42.4175, 27.6954], 'царево': [42.1697, 27.8531],
    'малко търново': [42.0105, 27.5303], 'приморско': [42.2644, 27.7547], 'елхово': [42.1706, 26.5726],
    'свиленград': [41.7708, 26.2002], 'карлово': [42.6364, 24.8084], 'сопот': [42.6556, 24.7511],
    'чепеларе': [41.7250, 24.6870], 'девин': [41.7430, 24.4000], 'златоград': [41.3797, 25.0953],
    'банско': [41.8383, 23.4885], 'разлог': [41.8870, 23.4658], 'рила': [42.1330, 23.1330],
    'самоков': [42.3370, 23.5530], 'долна баня': [42.3003, 23.5222], 'ботевград': [42.9060, 23.7850],
    'троян': [42.8940, 24.7140], 'тетевен': [42.9060, 24.2560], 'севлиево': [43.0210, 25.1090],
    'дряново': [42.9790, 25.4770], 'елена': [42.9190, 25.8760], 'котел': [42.8950, 26.4490],
    'тополовград': [42.0830, 26.3380], 'първомай': [42.1000, 25.2250], 'сливница': [42.8570, 22.9930],
    'лом': [43.8200, 23.2360], 'белоградчик': [43.6250, 22.6800], 'балчик': [43.4090, 28.1650],
    'каварна': [43.4360, 28.3400], 'шабла': [43.5400, 28.5360], 'генерал тошево': [43.7000, 28.0330],
    'тервел': [43.7440, 27.4070], 'провадия': [43.1840, 27.4420], 'девня': [43.2220, 27.5660],
    'омуртаг': [43.1080, 26.4210], 'нови пазар': [43.3500, 27.2000], 'попово': [43.3490, 26.2290],
    'свищов': [43.6190, 25.3480], 'оряхово': [43.7330, 23.9680], 'козлодуй': [43.7770, 23.7220],
    'берковица': [43.2360, 23.1220], 'чипровци': [43.3850, 22.8800], 'годеч': [42.9550, 22.9370]
  };

  function cityKey(name) {
    return String(name || '').toLowerCase()
      .replace(/&amp;/g, '&')
      .replace(/^(гр|г|с|град|село)[.\s]+/i, '')
      .replace(/\s*\(.*\)\s*$/, '')
      .trim();
  }

  let map = null;
  const pins = {};
  let cityLayer = null;

  // Символ за град с пчелари: пчела в кехлибарена шестоъгълна пита
  function cityIcon(count) {
    const svg =
      '<svg viewBox="0 0 34 38" width="34" height="38" xmlns="http://www.w3.org/2000/svg">' +
      '<path d="M17 2 L31 10 V28 L17 36 L3 28 V10 Z" fill="#F5C518" stroke="#3A2106" stroke-width="2.2" stroke-linejoin="round"/>' +
      '<ellipse cx="17" cy="20" rx="6.5" ry="8" fill="#3A2106"/>' +
      '<rect x="10.5" y="16" width="13" height="2.6" fill="#F5C518"/><rect x="10.5" y="21.5" width="13" height="2.6" fill="#F5C518"/>' +
      '<ellipse cx="12" cy="12.5" rx="4.2" ry="2.6" fill="#fff" stroke="#3A2106" stroke-width="1" transform="rotate(-25 12 12.5)"/>' +
      '<ellipse cx="22" cy="12.5" rx="4.2" ry="2.6" fill="#fff" stroke="#3A2106" stroke-width="1" transform="rotate(25 22 12.5)"/>' +
      '</svg>' +
      (count > 1 ? '<b class="city-badge">' + count + '</b>' : '');
    return L.divIcon({ className: 'city-pin', html: svg, iconSize: [34, 38], iconAnchor: [17, 34], popupAnchor: [0, -32] });
  }

  function renderCities(list) {
    if (!map) return;
    if (cityLayer) cityLayer.clearLayers(); else cityLayer = L.layerGroup().addTo(map);

    const byCity = {};
    (list || []).forEach(b => {
      const key = cityKey(b.cityOrVillage);
      if (!CITIES[key]) return; // град без координати — не се показва
      (byCity[key] = byCity[key] || { name: b.cityOrVillage, items: [] }).items.push(b);
    });

    Object.keys(byCity).forEach(key => {
      const c = byCity[key];
      const rows = c.items.map(b => '<li><b>' + b.apiaryName + '</b>' + (b.fullName ? ' — ' + b.fullName : '') + '</li>').join('');
      L.marker(CITIES[key], { icon: cityIcon(c.items.length), title: c.name, zIndexOffset: 500 })
        .bindPopup('<div class="city-popup"><h4>' + c.name + '</h4><ul>' + rows + '</ul></div>')
        .bindTooltip(c.name + ' · ' + c.items.length + (c.items.length === 1 ? ' пчелар' : ' пчелари'), { direction: 'top', offset: [0, -30] })
        .addTo(cityLayer);
    });
  }

  function makeIcon(count) {
    return L.divIcon({
      className: 'rmap-pin' + (count ? '' : ' is-empty'),
      html: '<span>' + (count || '') + '</span>',
      iconSize: [44, 44],
      iconAnchor: [22, 22]
    });
  }

  function init() {
    const el = document.getElementById('region-map');
    if (!el || typeof L === 'undefined' || map) return;

    map = L.map(el, {
      center: [42.75, 25.5],
      zoom: 7,
      minZoom: 6,
      maxBounds: BOUNDS,
      maxBoundsViscosity: 1,
      zoomSnap: 0.5,
      scrollWheelZoom: false // страницата да не се „залепва“ при скролиране
    });

    L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 18,
      attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>'
    }).addTo(map);

    Object.keys(REGIONS).forEach(name => {
      const r = REGIONS[name];
      const m = L.marker(r.pos, { icon: makeIcon(0), title: name, keyboard: true })
        .bindTooltip(name, { direction: 'top', offset: [0, -22], className: 'rmap-label' })
        .addTo(map);
      m.on('click', () => {
        const chip = document.querySelector('.region-chip[data-region="' + name + '"]');
        if (chip) chip.click();
      });
      pins[name] = m;
    });

    // При голямо приближение големите кръгове на регионите избледняват, за да личат градовете
    map.on('zoomend', () => el.classList.toggle('rmap-zoomed', map.getZoom() >= 9));

    window.addEventListener('load', () => map.invalidateSize());
    window.addEventListener('resize', () => map.invalidateSize());
  }

  window.RegionMap = {
    // perRegion: { 'Родопи': 3, ... }
    update(perRegion, beekeepers) {
      init();
      Object.keys(pins).forEach(name => pins[name].setIcon(makeIcon(perRegion[name] || 0)));
      renderCities(beekeepers);
    },
    focus(name) {
      init();
      const r = REGIONS[name];
      if (map && r) map.flyTo(r.pos, r.zoom, { duration: 0.8 });
      Object.keys(pins).forEach(n => {
        const icon = pins[n].getElement();
        if (icon) icon.classList.toggle('is-active', n === name);
      });
    }
  };

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
  else init();
})();
