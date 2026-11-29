'use strict';
// Демо-режим: включается, только если страница открыта в обычном браузере (без Electron и ядра).
// Позволяет посмотреть интерфейс без Windows. В приложении не используется.
(function () {
  if (window.cc) return;
  const listeners = [];
  const emit = (t, d) => listeners.forEach(cb => cb({ t, d }));
  const rnd = (a, b) => a + Math.random() * (b - a);
  const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
  let ui = { theme: 'dark', unit: 'C', poll: 1, lang: 'ru' };
  let p = { cpu: 30, gpu: 30, ram: 46, tcpu: 48, tgpu: 44 };
  const fans = [
    { id: '/lpc/it8689e/control/0', name: 'CPU Fan', src: 'cpu', gpu: false, controllable: true, pump: false, max: 2200 },
    { id: '/gpu-nvidia/0/control/1', name: 'GPU Fan 1', src: 'gpu', gpu: true, controllable: true, pump: false, max: 3000 },
    { id: '/lpc/it8689e/control/1', name: 'System Fan #1', src: 'avg', gpu: false, controllable: true, pump: false, max: 1600 },
    { id: '/lpc/it8689e/control/2', name: 'System Fan #2', src: 'avg', gpu: false, controllable: true, pump: false, max: 1600 },
    { id: '/lpc/it8689e/control/3', name: 'System Fan #3', src: 'avg', gpu: false, controllable: true, pump: false, max: 1600 },
    { id: '/lpc/it8689e/control/4', name: 'Pump Fan', src: 'cpu', gpu: false, controllable: true, pump: true, max: 2800 },
  ];
  const fanPct = [38, 0, 32, 32, 30, 62];
  let updItems = [
    { id: 'bios', name: 'BIOS', cat: 'firmware', cur: 'F12', size: '14.03.2025', state: 'bios', vendor: 'Gigabyte Technology Co., Ltd.' },
    { id: 'drv:gpu', name: 'NVIDIA GeForce RTX 4070 SUPER', cat: 'display', cur: '32.0.15.6614', state: 'ok', vendor: 'NVIDIA' },
    { id: 'drv:lan', name: 'Realtek Gaming 2.5GbE Family Controller', cat: 'net', cur: '1.0.0.14', state: 'ok', vendor: 'Realtek' },
    { id: 'drv:wifi', name: 'Intel(R) Wi-Fi 6E AX210 160MHz', cat: 'net', cur: '23.40.0.4', state: 'ok', vendor: 'Intel' },
    { id: 'drv:audio', name: 'Realtek High Definition Audio', cat: 'media', cur: '6.0.9549.1', state: 'ok', vendor: 'Realtek' },
  ];
  let upd = { checking: false, installing: false, lastCheck: null, items: updItems };
  let comp = { busy: false, items: [{ id: 'pawnio', state: 'missing', pct: 0 }, { id: 'vcredist', state: 'missing', pct: 0 }, { id: 'openrgb', state: 'missing', pct: 0 }] };
  const setComp = (id, patch) => { comp = { ...comp, items: comp.items.map(i => i.id === id ? { ...i, ...patch } : i) }; emit('components', comp); };

  function tick() {
    p.cpu = clamp(p.cpu + rnd(-9, 9) + (34 - p.cpu) * .15, 2, 99);
    p.gpu = clamp(p.gpu + rnd(-10, 10) + (37 - p.gpu) * .15, 1, 99);
    p.ram = clamp(p.ram + rnd(-.6, .6), 40, 52);
    p.tcpu = p.tcpu + ((34 + p.cpu * .48) - p.tcpu) * .3 + rnd(-.5, .5);
    p.tgpu = p.tgpu + ((31 + p.gpu * .45) - p.tgpu) * .3 + rnd(-.5, .5);
    const snap = {
      cpu: { name: 'AMD Ryzen 7 7800X3D', load: p.cpu, clock: 3600 + p.cpu * 14, temp: p.tcpu, power: 28 + p.cpu * .9, voltage: 1.05 + p.cpu / 400 },
      gpu: { name: 'NVIDIA GeForce RTX 4070 SUPER', vendor: 'nvidia', load: p.gpu, temp: p.tgpu, hotSpot: p.tgpu + 9, clock: 1200 + p.gpu * 15, power: 20 + p.gpu * 1.9 },
      ram: { used: p.ram / 100 * 31.2, total: 31.2, load: p.ram },
      sensors: [
        { k: 'cpuClock', v: 3600 + p.cpu * 14, kind: 'mhz' }, { k: 'cpuVolt', v: 1.05 + p.cpu / 400, kind: 'v' },
        { k: 'vrm', v: 38 + p.cpu * .3, kind: 'temp' }, { k: 'chipset', v: 46 + p.cpu * .05, kind: 'temp' },
        { k: 'ssd', v: 41 + p.cpu * .08, kind: 'temp' }, { k: 'dimm', v: 39 + p.ram * .1, kind: 'temp' },
        { k: 'gpuClock', v: 1200 + p.gpu * 15, kind: 'mhz' },
      ],
      fans: fans.map((f, i) => {
        const pct = clamp(fanPct[i] + (i === 1 ? (p.tgpu > 50 ? 35 : 0) : rnd(-2, 2)), 0, 100);
        return { ...f, pct, rpm: pct ? pct / 100 * f.max + rnd(-15, 15) : 0, mode: 'auto' };
      }),
    };
    emit('tick', { snap, emergency: false });
  }

  function hello() {
    return {
      t: 'hello', d: {
        version: '1.0.0', admin: true, driver: true, demo: true,
        settings: { ui, fans: {}, fanStop: true, gpuZero: true, rgb: { effect: 'wave', color: '#2F7BFF', bright: 80, speed: 50, zonesOn: {} }, gpu: { uvOn: true, uvOffset: 180, uvCap: 2610, core: 0, mem: 0, pl: 100, tl: 83, boot: true }, app: { autostart: true, tray: true, notify: true } },
        gpu: { supported: true, name: 'NVIDIA GeForce RTX 4070 SUPER', driver: '566.14', caps: { power: true, powerMinPct: 64, powerMaxPct: 109, powerDefaultW: 220, core: true, coreMin: -500, coreMax: 400, mem: true, memMin: 0, memMax: 1500, lock: true, maxClock: 3105, temp: true, tempMin: 65, tempMax: 90, tempDefault: 83, undervolt: true } },
      },
    };
  }

  window.cc = {
    send(cmd) {
      if (cmd.c === 'ui') { const pollChanged = cmd.ui.poll !== ui.poll; ui = cmd.ui; if (pollChanged) restart(); }
      if (cmd.c === 'gpuApply') setTimeout(() => emit('toast', { key: cmd.gpu.uvOn ? 'gpuUvApplied' : 'gpuApplied' }), 300);
      if (cmd.c === 'gpuReset') setTimeout(() => emit('toast', { key: 'gpuReset' }), 300);
      if (cmd.c === 'app') emit('app', cmd.app);
      if (cmd.c === 'compInstall') {
        const queue = [];
        if (cmd.ids.includes('pawnio')) queue.push(['pawnio', '2.2.0']);
        if (cmd.ids.includes('openrgb')) queue.push(['vcredist', null], ['openrgb', '1.1']);
        comp = { ...comp, busy: true }; emit('components', comp);
        const next = () => {
          const job = queue.shift();
          if (!job) { comp = { ...comp, busy: false }; emit('components', comp); return; }
          const [id, ver] = job; let pct = 0;
          const t = setInterval(() => {
            pct += 12;
            if (pct < 100) setComp(id, { state: 'downloading', pct });
            else { clearInterval(t); setComp(id, { state: 'installing', pct: 100 });
              setTimeout(() => { setComp(id, { state: 'installed', version: ver }); if (id !== 'vcredist') emit('toast', { key: 'compInstalled', name: id === 'pawnio' ? 'PawnIO' : 'OpenRGB' }); next(); }, 700); }
          }, 150);
        };
        next();
      }
      if (cmd.c === 'updCheck') {
        upd = { ...upd, checking: true }; emit('updates', upd);
        setTimeout(() => {
          upd = { checking: false, installing: false, lastCheck: new Date().toISOString(), items: [...updItems,
            { id: 'wu:1', name: 'AMD Chipset Software', cat: 'system', cur: '5.08.02', next: '2026.10.14', size: '64 МБ', state: 'avail' },
            { id: 'wu:2', name: 'Intel(R) Wi-Fi 6E AX210 160MHz', cat: 'net', cur: '23.40.0.4', next: '2026.09.30', size: '118 МБ', state: 'avail' }] };
          emit('updates', upd);
        }, 1200);
      }
      if (cmd.c === 'updInstall') {
        upd.items = upd.items.map(i => cmd.ids.includes(i.id) ? { ...i, state: 'run', pct: 0 } : i);
        upd.installing = true; emit('updates', upd);
        const t = setInterval(() => {
          upd.items = upd.items.map(i => i.state === 'run' ? (i.pct + 7 >= 100 ? { ...i, state: 'done', pct: 100, cur: i.next } : { ...i, pct: i.pct + 7 }) : i);
          if (!upd.items.some(i => i.state === 'run')) { clearInterval(t); upd.installing = false; }
          emit('updates', { ...upd });
        }, 200);
      }
    },
    on(cb) { listeners.push(cb); },
    hello() { return Promise.resolve(hello()); },
    win() {},
    open(url) { window.open(url, '_blank'); },
  };

  let timer;
  function restart() { clearInterval(timer); timer = setInterval(tick, ui.poll * 1000); }
  setTimeout(() => {
    for (let i = 0; i < 59; i++) tick();
    restart();
    emit('rgb', { status: 'connected', devices: [
      { key: 'B650|0', name: 'Материнская плата B650', vendor: 'Gigabyte', type: 'Motherboard', leds: 12, zones: 2 },
      { key: 'DRAM|1', name: 'Оперативная память', vendor: 'Kingston', type: 'Dram', leds: 16, zones: 2 },
      { key: 'GPU|2', name: 'Видеокарта', vendor: 'Gigabyte', type: 'Gpu', leds: 8, zones: 1 },
      { key: 'ARGB|3', name: 'Корпусные вентиляторы', vendor: 'ARGB_1', type: 'LedStrip', leds: 36, zones: 1 },
    ] });
    emit('updates', upd);
    setTimeout(() => emit('components', comp), 400);
    emit('devices', [
      { cat: 'cpu', name: 'AMD Ryzen 7 7800X3D 8-Core Processor', rows: [['coresThreads', '8 / 16'], ['baseClock', '4.2 GHz'], ['l3', '96 MB'], ['socket', 'AM5']] },
      { cat: 'board', name: 'B650 AORUS ELITE AX', rows: [['vendor', 'Gigabyte Technology Co., Ltd.'], ['bios', 'F12'], ['biosDate', '14.03.2025'], ['superio', 'ITE IT8689E']] },
      { cat: 'gpu', name: 'NVIDIA GeForce RTX 4070 SUPER', rows: [['vram', '12 GB'], ['driver', '566.14'], ['tgp', '220 W'], ['vendor', 'NVIDIA']] },
      { cat: 'ram', name: '32 GB', rows: [['config', '2 × 16 GB'], ['speed', '6000 MT/s'], ['vendor', 'Kingston'], ['part', 'KF560C30-16']] },
      { cat: 'disk', name: 'Samsung SSD 990 PRO 2TB', rows: [['capacity', '2 TB'], ['freeSys', '1.21 TB'], ['health', '98 %'], ['temp', '41 °C']] },
      { cat: 'psu', name: 'rails', rows: [['rail:+12V', '12.08 V'], ['rail:+5V', '5.02 V'], ['rail:+3.3V', '3.31 V']] },
    ]);
  }, 50);
})();
