'use strict';
/* Интерфейс Control Center — повторяет макет 1:1, данные приходят от ядра (ControlCenter.Core). */
const { html, render, Component } = window.htmPreact;
const createRef = () => ({ current: null });

const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const THEMES = {
  light: { bg: '#f3f4f7', panel: '#ffffff', line: '#e2e5eb', text: '#14161b', muted: '#5f6674', soft: '#eef0f4', desk: '#d9dde4', side: '#ebedf1', shadow: '0 1px 2px rgba(16,24,40,.05), 0 6px 16px rgba(16,24,40,.05)' },
  dark: { bg: '#0e1015', panel: '#161920', line: '#262a34', text: '#eceef3', muted: '#959cab', soft: '#1d212a', desk: '#05060a', side: '#0b0d11', shadow: 'inset 0 1px 0 rgba(255,255,255,.03), 0 10px 30px rgba(0,0,0,.28)' },
};
const ACCENT = '#2F7BFF';
const NAV = [
  { id: 'overview', icon: 'M5 20V11M12 20V4M19 20v-6' },
  { id: 'fans', icon: 'M12 10a2 2 0 1 0 0 4a2 2 0 1 0 0-4M12 10c0-4 1-7 4-7s3 4 0 6M14 12c4 0 7 1 7 4s-4 3-6 0M12 14c0 4-1 7-4 7s-3-4 0-6M10 12c-4 0-7-1-7-4s4-3 6 0' },
  { id: 'rgb', icon: 'M12 3a9 9 0 1 0 0 18c1 0 1.5-.7 1.5-1.5 0-1-1-1.5-1-2.5s.8-2 2-2H17a4 4 0 0 0 4-4c0-4.4-4-8-9-8zM7.5 11.5h.01M9.5 7.5h.01M14.5 7.5h.01' },
  { id: 'gpu', icon: 'M3 7h18v10H3zM7 17v3M17 17v3M7 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0M14 10h4M14 14h4' },
  { id: 'updates', icon: 'M20 12a8 8 0 1 1-2.3-5.7M20 4v5h-5' },
  { id: 'devices', icon: 'M6 6h12v12H6zM10 10h4v4h-4zM9 3v3M15 3v3M9 18v3M15 18v3M3 9h3M3 15h3M18 9h3M18 15h3' },
  { id: 'settings', icon: 'M4 7h10M18 7h2M4 17h4M12 17h8M16 5v4M10 15v4' },
];
const PRESETS = {
  quiet: [[30, 20], [50, 28], [65, 40], [80, 65], [95, 100]],
  standard: [[30, 30], [50, 40], [65, 55], [80, 80], [90, 100]],
  perf: [[30, 40], [45, 55], [60, 70], [75, 90], [85, 100]],
  full: [[30, 100], [45, 100], [60, 100], [75, 100], [90, 100]],
};
const PRESET_IDS = ['auto', 'quiet', 'standard', 'perf', 'full'];
const EFFECTS = ['static', 'breath', 'wave', 'rainbow', 'off'];
const SWATCHES = ['#2F7BFF', '#00C2FF', '#19C37D', '#FFC21A', '#FF6A1A', '#FF3B5C', '#C04BFF', '#FFFFFF'];
const VENDOR_SUPPORT = [
  [/gigabyte|aorus/i, 'https://www.gigabyte.com/Support'],
  [/asus|rog/i, 'https://www.asus.com/support/'],
  [/micro-star|msi/i, 'https://www.msi.com/support'],
  [/asrock/i, 'https://www.asrock.com/support/'],
  [/biostar/i, 'https://www.biostar.com.tw/'],
];
const evalCurve = (pts, t) => {
  if (t <= pts[0][0]) return pts[0][1];
  for (let i = 1; i < pts.length; i++) { const a = pts[i - 1], b = pts[i]; if (t <= b[0]) return a[1] + (b[1] - a[1]) * (t - a[0]) / Math.max(1, b[0] - a[0]); }
  return pts[pts.length - 1][1];
};
const CX = t => 40 + (t - 20) / 80 * 580, CY = p => 270 - p / 100 * 260;
const hexA = (h, a) => { const n = parseInt(h.slice(1), 16); return `rgba(${n >> 16 & 255},${n >> 8 & 255},${n & 255},${a})`; };
const sgn = v => (v > 0 ? '+' : v < 0 ? '−' : '') + Math.abs(v);
const num = v => typeof v === 'number' && isFinite(v);

const Icon = ({ d, size = 18 }) => html`<svg width=${size} height=${size} viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" style="flex-shrink:0" aria-hidden="true"><path d=${d}></path></svg>`;
const Toggle = ({ on, onClick, label, disabled }) => html`<button type="button" class=${'tog' + (on ? ' on' : '')} aria-label=${label} aria-pressed=${on ? 'true' : 'false'} disabled=${disabled} onClick=${onClick}><span></span></button>`;
const Seg = ({ opts, cur, onPick }) => html`<div class="seg">${opts.map(([id, label]) => html`<button type="button" class=${id === cur ? 'on' : ''} onClick=${() => onPick(id)}>${label}</button>`)}</div>`;

class App extends Component {
  constructor() {
    super();
    this.svgRef = createRef();
    this.state = {
      screen: 'overview', ready: false, demo: false, admin: true, driver: true, version: '1.0.0',
      ui: { theme: 'dark', unit: 'C', poll: 1, lang: 'ru' },
      h: [], snap: null, emergency: false,
      fanSel: 0, fanCfg: {}, fanStop: true, gpuZero: true,
      rgb: { effect: 'static', color: ACCENT, bright: 80, speed: 50, zonesOn: {} }, rgbState: { status: 'connecting', devices: [] }, rt: 0,
      gpu: { uvOn: false, uvOffset: 150, uvCap: 0, core: 0, mem: 0, pl: 100, tl: 0, boot: false },
      gpuInfo: { supported: false, caps: {} },
      upd: { checking: false, installing: false, lastCheck: null, items: [] },
      devices: null, app: { autostart: false, tray: true, notify: true },
      toast: null, coreState: null,
      comp: { busy: false, items: [] }, compOpen: false, compSel: { pawnio: true, openrgb: true },
    };
  }

  // ---------- связь с ядром ----------
  send(cmd) { window.cc.send(cmd); }

  componentDidMount() {
    this.applyTheme();
    window.cc.on(msg => this.onCore(msg));
    window.cc.hello().then(m => { if (m) this.onCore(m); });
    this.rgbTimer = setInterval(() => {
      const s = this.state;
      if (s.screen === 'rgb' && ['breath', 'wave', 'rainbow'].includes(s.rgb.effect)) this.setState(st => ({ rt: st.rt + .08 * (0.3 + st.rgb.speed / 50) }));
    }, 70);
  }
  componentDidUpdate() { this.applyTheme(); }
  componentWillUnmount() { clearInterval(this.rgbTimer); clearTimeout(this.toastT); }

  onCore({ t, d }) {
    switch (t) {
      case 'hello': {
        const st = d.settings || {};
        const ui = { theme: 'dark', unit: 'C', poll: 1, lang: 'ru', ...(st.ui || {}) };
        const g = { ...this.state.gpu, ...(st.gpu || {}) };
        this.setState({
          ready: true, demo: !!d.demo, admin: d.admin !== false, driver: d.driver !== false, version: d.version || '1.0.0',
          ui, fanCfg: st.fans || {}, fanStop: st.fanStop !== false, gpuZero: st.gpuZero !== false,
          rgb: { ...this.state.rgb, ...(st.rgb || {}) }, gpu: g, app: { ...this.state.app, ...(st.app || {}) },
          gpuInfo: d.gpu || { supported: false, caps: {} }, coreState: null, comp: d.components || this.state.comp,
        });
        break;
      }
      case 'tick': {
        const s = d.snap;
        const smp = {
          cpu: s.cpu.load, gpu: s.gpu.load, ram: s.ram.load, tcpu: s.cpu.temp, tgpu: s.gpu.temp,
          pwr: (num(s.cpu.power) || num(s.gpu.power)) ? (s.cpu.power || 0) + (s.gpu.power || 0) : null,
          gclk: s.gpu.clock, gpw: s.gpu.power,
        };
        this.setState(st => ({ snap: s, emergency: !!d.emergency, h: [...st.h.slice(-59), smp], coreState: null }));
        break;
      }
      case 'rgb': this.setState({ rgbState: d }); break;
      case 'components': this.setState({ comp: d }, () => this.maybeAskComponents()); break;
      case 'updates': this.setState({ upd: d }); break;
      case 'devices': this.setState({ devices: d }); break;
      case 'app': this.setState({ app: d }); break;
      case 'gpuBoot': this.setState(st => ({ gpu: { ...st.gpu, boot: d.on } })); break;
      case 'toast': this.flash(this.tr('t_' + d.key, d.name || (d.failed || []).join(', '))); break;
      case 'goto': this.setState({ screen: d }); break;
      case 'coreDown': this.setState({ coreState: 'down' }); break;
      case 'fatal': this.setState({ coreState: 'missing', ready: true }); break;
    }
  }

  // ---------- компоненты (PawnIO, OpenRGB) ----------
  compItem(id) { return this.state.comp.items.find(i => i.id === id) || { id, state: 'missing', pct: 0 }; }
  compMissing() { return ['pawnio', 'openrgb'].filter(id => ['missing', 'failed'].includes(this.compItem(id).state)); }
  compStatus(it) {
    if (it.state === 'downloading') return this.tr('cs_downloading', Math.round(it.pct || 0));
    if (it.state === 'installed' && it.version) return `${this.tr('cs_installed')} · ${it.version}`;
    return this.tr('cs_' + it.state);
  }
  installComp(ids) { if (ids.length && !this.state.comp.busy) this.send({ c: 'compInstall', ids }); }
  // Первое сообщение о компонентах приходит через ~3 с, когда уже известно, работает ли сторонний OpenRGB
  maybeAskComponents() {
    if (this.compChecked || !this.state.ready || !this.state.admin) return;
    this.compChecked = true;
    const missing = this.compMissing();
    if (!missing.length) return;
    if (this.state.ui.compAuto) this.installComp(missing);
    else if (!this.state.ui.compAsked) this.setState({ compOpen: true, compSel: { pawnio: missing.includes('pawnio'), openrgb: missing.includes('openrgb') } });
  }

  ComponentRow(id, extra) {
    const it = this.compItem(id), tr = this.tr.bind(this);
    const busy = ['downloading', 'installing'].includes(it.state);
    const ok = ['installed', 'external'].includes(it.state);
    return html`<div style="display:flex;justify-content:space-between;align-items:center;gap:16px;padding:14px 0;border-bottom:1px solid var(--line)">
      <div style="min-width:0;display:flex;gap:12px;align-items:flex-start">
        ${extra || null}
        <div><div style="font-size:14px">${tr('comp_' + id)}</div><div style="font-size:12px;color:var(--muted);margin-top:2px">${tr('comp_' + id + '_desc')}</div>
        ${it.state === 'failed' && it.error ? html`<div class="mono" style="font-size:11px;color:#FF6B81;margin-top:4px">${it.error}</div>` : null}</div>
      </div>
      <div style="display:flex;align-items:center;gap:10px;flex-shrink:0">
        <span class="mono" style=${`font-size:12px;color:${ok ? '#19C37D' : it.state === 'failed' ? '#FF6B81' : 'var(--muted)'}`}>${this.compStatus(it)}</span>
        ${busy ? html`<div style="width:90px;height:4px;background:var(--soft);border-radius:2px;overflow:hidden"><div style=${`height:100%;width:${it.state === 'installing' ? 100 : it.pct || 0}%;background:var(--accent);transition:width .3s`}></div></div>` : null}
      </div>
    </div>`;
  }

  ComponentsModal() {
    const s = this.state, tr = this.tr.bind(this);
    if (!s.compOpen) return null;
    const sel = s.compSel, ids = Object.keys(sel).filter(k => sel[k]);
    const started = this.compStarted;
    const allDone = started && !s.comp.busy;
    const check = id => {
      const it = this.compItem(id);
      const can = ['missing', 'failed'].includes(it.state) && !started;
      return html`<input type="checkbox" aria-label=${tr('comp_' + id)} checked=${!!sel[id] && (started || ['missing', 'failed'].includes(it.state))} disabled=${!can}
        onChange=${e => this.setState({ compSel: { ...sel, [id]: e.target.checked } })} style="margin-top:3px;accent-color:var(--accent);width:16px;height:16px" />`;
    };
    const close = never => { this.compStarted = false; this.setState({ compOpen: false }); if (never) this.setUi({ compAsked: true }); };
    return html`<div role="dialog" aria-modal="true" aria-labelledby="comp-title" style="position:absolute;inset:0;background:rgba(0,0,0,.55);display:flex;align-items:center;justify-content:center;z-index:10">
      <div class="card" style="width:560px;max-width:calc(100% - 48px);padding:24px 24px 20px;background:var(--panel)">
        <div id="comp-title" style="font-size:18px;font-weight:600">${tr('comp_title')}</div>
        <div style="font-size:13px;color:var(--muted);margin-top:8px;line-height:1.5">${tr('comp_desc')}</div>
        <div style="margin-top:12px">
          ${this.ComponentRow('pawnio', check('pawnio'))}
          ${this.ComponentRow('openrgb', check('openrgb'))}
          ${sel.openrgb ? this.ComponentRow('vcredist', html`<div style="width:16px"></div>`) : null}
        </div>
        <div style="display:flex;justify-content:space-between;align-items:center;gap:12px;margin-top:18px">
          ${!started ? html`<a style="font-size:13px" onClick=${() => close(true)}>${tr('comp_never')}</a>` : html`<span></span>`}
          <div style="display:flex;gap:8px">
            ${allDone ? html`<button type="button" class="btn primary" onClick=${() => close(true)}>${tr('comp_done')}</button>`
            : html`<button type="button" class="btn" disabled=${s.comp.busy} onClick=${() => close(false)}>${tr('comp_later')}</button>
              <button type="button" class="btn primary" disabled=${!ids.length || s.comp.busy || started}
                onClick=${() => { this.compStarted = true; this.installComp(ids); this.setUi({ compAsked: true }); this.forceUpdate(); }}>${s.comp.busy ? tr('cs_installing') : tr('comp_install')}</button>`}
          </div>
        </div>
      </div>
    </div>`;
  }

  // ---------- утилиты ----------
  tr(key, ...a) {
    const d = window.I18N[this.state.ui.lang] || window.I18N.ru;
    let s = d[key] ?? window.I18N.ru[key] ?? key;
    a.forEach((v, i) => { s = s.replace('{' + i + '}', v); });
    return s;
  }
  applyTheme() {
    const t = THEMES[this.state.ui.theme] || THEMES.dark, r = document.documentElement.style;
    Object.keys(t).forEach(k => r.setProperty('--' + k, t[k]));
    r.setProperty('--accent', ACCENT); r.setProperty('--accent-soft', hexA(ACCENT, this.state.ui.theme === 'dark' ? .2 : .12));
    document.documentElement.lang = this.state.ui.lang;
  }
  setUi(patch) {
    const ui = { ...this.state.ui, ...patch };
    this.setState({ ui });
    this.send({ c: 'ui', ui });
  }
  flash(msg) { clearTimeout(this.toastT); this.setState({ toast: msg }); this.toastT = setTimeout(() => this.setState({ toast: null }), 2600); }
  T(c) { if (!num(c)) return '—'; return this.state.ui.unit === 'C' ? `${Math.round(c)} °C` : `${Math.round(c * 9 / 5 + 32)} °F`; }
  Tshort(c) { return this.state.ui.unit === 'C' ? `${Math.round(c)}°` : `${Math.round(c * 9 / 5 + 32)}°`; }
  line(k, w, hh, min, max) {
    const h = this.state.h, n = Math.max(h.length, 2);
    const off = 60 - h.length; // пока истории меньше 60 точек, график рисуется справа
    return h.map((x, i) => `${((i + off) / 59 * w).toFixed(1)},${(hh - (clamp(num(x[k]) ? x[k] : min, min, max) - min) / (max - min) * hh).toFixed(1)}`).join(' ') || `0,${hh} ${w},${hh}`;
  }
  spark(k, max, min = 0) {
    const h = this.state.h; const l = this.line(k, 200, 44, min, max);
    const x0 = h.length ? ((60 - h.length) / 59 * 200).toFixed(1) : 0;
    return { line: l, area: `${x0},44 ${l} 200,44` };
  }

  fanLabel(f) {
    const n = f.name.toLowerCase();
    if (f.gpu) return this.tr('f_gpu');
    if (f.pump) return this.tr('f_pump');
    if (n.includes('cpu')) return this.tr('f_cpu');
    if (n.includes('sys') || n.includes('chassis') || n.includes('case')) return this.tr('f_sys');
    return f.src === 'cpu' ? this.tr('f_cpu') : this.tr('f_other');
  }
  fanTemp(src) {
    const s = this.state.snap; if (!s) return null;
    const c = s.cpu.temp, g = s.gpu.temp;
    if (src === 'cpu') return c; if (src === 'gpu') return g;
    return num(c) && num(g) ? (c + g) / 2 : num(c) ? c : g;
  }
  fanCurve(id) { const c = this.state.fanCfg[id]; return c && c.points ? c.points : PRESETS.standard; }
  fanMode(id) { const c = this.state.fanCfg[id]; return c ? c.mode : 'auto'; }
  setFan(id, mode, points) {
    const pts = PRESETS[mode] ? PRESETS[mode].map(a => a.slice()) : points;
    this.setState(st => ({ fanCfg: { ...st.fanCfg, [id]: { mode, points: pts } } }));
    this.send({ c: 'fan', id, mode, points: pts });
  }

  startDrag(i, e) {
    e.preventDefault();
    const fans = (this.state.snap && this.state.snap.fans) || [];
    const f = fans[this.state.fanSel];
    if (!f || !f.controllable) return;
    const id = f.id;
    let pts = this.fanCurve(id).map(a => a.slice());
    const mv = ev => {
      const r = this.svgRef.current.getBoundingClientRect();
      const x = (ev.clientX - r.left) / r.width * 640, y = (ev.clientY - r.top) / r.height * 300;
      const lo = i > 0 ? pts[i - 1][0] + 2 : 20, hi = i < 4 ? pts[i + 1][0] - 2 : 100;
      pts = pts.map(a => a.slice());
      pts[i] = [clamp(Math.round(20 + (x - 40) / 580 * 80), lo, hi), clamp(Math.round((270 - y) / 260 * 100), 0, 100)];
      // кривая не должна опускаться с ростом температуры
      for (let k = 1; k < 5; k++) if (pts[k][1] < pts[k - 1][1]) { if (k <= i) pts[k - 1][1] = pts[k][1]; else pts[k][1] = pts[k - 1][1]; }
      this.setState(st => ({ fanCfg: { ...st.fanCfg, [id]: { mode: 'custom', points: pts } } }));
    };
    const up = () => {
      window.removeEventListener('pointermove', mv); window.removeEventListener('pointerup', up);
      this.send({ c: 'fan', id, mode: 'custom', points: pts });
    };
    window.addEventListener('pointermove', mv); window.addEventListener('pointerup', up);
  }

  setRgb(patch) {
    const rgb = { ...this.state.rgb, ...patch };
    this.setState({ rgb });
    clearTimeout(this.rgbSend);
    this.rgbSend = setTimeout(() => this.send({ c: 'rgb', rgb }), 60);
  }

  // ---------- общие блоки ----------
  StatCard(s) {
    return html`<div class="card" style="padding:18px 18px 12px;display:flex;flex-direction:column;gap:6px">
      <div class="cap">${s.label}</div>
      <div style="display:flex;align-items:baseline;gap:6px">
        <span class="mono" style="font-size:32px;font-weight:500;letter-spacing:-.02em">${s.value}</span>
        <span style="font-size:14px;color:var(--muted)">${s.unit}</span>
      </div>
      <div class="mono" style="font-size:12px;color:var(--muted);white-space:nowrap;overflow:hidden;text-overflow:ellipsis">${s.sub}</div>
      <svg viewBox="0 0 200 44" preserveAspectRatio="none" aria-hidden="true" style="width:100%;height:44px;margin-top:6px">
        <polygon points=${s.area} style="fill:var(--accent-soft)"></polygon>
        <polyline points=${s.line} fill="none" style="stroke:var(--accent)" stroke-width="1.5" vector-effect="non-scaling-stroke"></polyline>
      </svg>
    </div>`;
  }
  Slider(x) {
    return html`<div style=${`opacity:${x.dis ? .45 : 1}`}>
      <div style="display:flex;justify-content:space-between;margin-bottom:6px;font-size:13px"><label for=${x.id}>${x.label}</label><span class="mono">${x.text}</span></div>
      <input id=${x.id} type="range" min=${x.min} max=${x.max} step=${x.step} value=${x.value} disabled=${x.dis} onInput=${x.onInput} />
      <div class="mono" style="display:flex;justify-content:space-between;font-size:10px;color:var(--muted);margin-top:2px"><span>${x.minT}</span><span>${x.maxT}</span></div>
      ${x.hint ? html`<div style="font-size:11px;color:var(--muted);margin-top:4px">${x.hint}</div>` : null}
    </div>`;
  }
  Banners() {
    const s = this.state, out = [];
    if (s.demo) out.push(html`<div class="banner"><span>${this.tr('b_demo')}</span></div>`);
    if (s.coreState === 'missing') out.push(html`<div class="banner err"><span>${this.tr('b_coreMissing')}</span></div>`);
    if (s.coreState === 'down') out.push(html`<div class="banner warn"><span>${this.tr('b_coreDown')}</span></div>`);
    if (s.emergency) out.push(html`<div class="banner err"><span>${this.tr('b_emergency')}</span></div>`);
    if (s.ready && !s.admin) out.push(html`<div class="banner warn"><span>${this.tr('b_admin')}</span></div>`);
    else if (s.ready && !s.driver && (s.screen === 'overview' || s.screen === 'fans'))
      out.push(html`<div class="banner warn"><span>${this.tr('b_driver')}</span>${['downloading', 'installing', 'reboot', 'installed'].includes(this.compItem('pawnio').state)
        ? html`<span class="mono" style="font-size:12px;white-space:nowrap">${this.compStatus(this.compItem('pawnio'))}</span>`
        : html`<button type="button" class="btn primary" disabled=${s.comp.busy} onClick=${() => this.installComp(['pawnio'])}>${this.tr('b_driverInstall')}</button>`}</div>`);
    return out;
  }

  // ---------- Обзор ----------
  Overview() {
    const s = this.state, snap = s.snap, tr = this.tr.bind(this);
    const c = snap ? snap.cpu : {}, g = snap ? snap.gpu : {}, r = snap ? snap.ram : {};
    const r0 = v => num(v) ? Math.round(v) : '—';
    const ramCard = (s.devices || []).find(d => d.cat === 'ram');
    const ramSpeed = ramCard && (ramCard.rows.find(x => x[0] === 'speed') || [])[1];
    const pwr = num(c.power) || num(g.power) ? Math.round((c.power || 0) + (g.power || 0)) : '—';
    const stats = [
      { label: tr('cpu'), value: r0(c.load), unit: '%', sub: `${num(c.clock) ? (c.clock / 1000).toFixed(2) + ' ' + tr('ghz') : '—'} · ${this.T(c.temp)}`, ...this.spark('cpu', 100) },
      { label: tr('gpuCard'), value: r0(g.load), unit: '%', sub: `${num(g.clock) ? Math.round(g.clock) + ' ' + tr('mhz') : '—'} · ${this.T(g.temp)}`, ...this.spark('gpu', 100) },
      { label: tr('memory'), value: num(r.used) ? r.used.toFixed(1) : '—', unit: `/ ${num(r.total) ? Math.round(r.total) : '—'} ${tr('gb')}`, sub: `${r0(r.load)} %${ramSpeed ? ' · ' + ramSpeed.replace('MT/s', s.ui.lang === 'ru' ? 'МТ/с' : 'MT/s') : ''}`, ...this.spark('ram', 100) },
      { label: tr('power'), value: pwr, unit: tr('w'), sub: tr('cpuGpu'), ...this.spark('pwr', 600) },
    ];
    const fmtSensor = x => x.kind === 'temp' ? this.T(x.v) : x.kind === 'v' ? `${x.v.toFixed(3)} ${tr('v')}`
      : x.k === 'cpuClock' ? `${(x.v / 1000).toFixed(2)} ${tr('ghz')}` : `${Math.round(x.v)} ${tr('mhz')}`;
    const sensors = (snap ? snap.sensors : []).slice(0, 7);
    const lbl = v => this.Tshort(v);
    const fans = snap ? snap.fans : [];
    return html`<div style="display:flex;flex-direction:column;gap:12px">
      <div style="display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:12px">${stats.map(x => this.StatCard(x))}</div>
      <div style="display:grid;grid-template-columns:minmax(0,2fr) minmax(0,1fr);gap:12px">
        <div class="card" style="padding:20px">
          <div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:16px">
            <div style="font-size:15px;font-weight:600">${tr('temps60')}</div>
            <div style="display:flex;gap:16px;font-size:12px;color:var(--muted)">
              <div style="display:flex;align-items:center;gap:6px"><div style="width:12px;height:2px;background:var(--accent)"></div>CPU ${this.T(c.temp)}</div>
              <div style="display:flex;align-items:center;gap:6px"><div style="width:12px;height:2px;background:var(--text)"></div>GPU ${this.T(g.temp)}</div>
            </div>
          </div>
          <div style="display:flex;gap:10px">
            <div class="mono" style="display:flex;flex-direction:column;justify-content:space-between;font-size:10px;color:var(--muted);height:200px;text-align:right">
              <span>${lbl(100)}</span><span>${lbl(80)}</span><span>${lbl(60)}</span><span>${lbl(40)}</span><span>${lbl(20)}</span>
            </div>
            <svg viewBox="0 0 600 200" preserveAspectRatio="none" style="flex:1;height:200px" role="img" aria-label=${tr('temps60')}>
              <path d="M0 0.5H600M0 50H600M0 100H600M0 150H600M0 199.5H600" style="stroke:var(--line)" stroke-width="1" vector-effect="non-scaling-stroke"></path>
              ${s.h.length ? html`<polyline points=${this.line('tgpu', 600, 200, 20, 100)} fill="none" style="stroke:var(--text)" stroke-width="1.5" stroke-dasharray="4 3" vector-effect="non-scaling-stroke"></polyline>
              <polyline points=${this.line('tcpu', 600, 200, 20, 100)} fill="none" style="stroke:var(--accent)" stroke-width="2" vector-effect="non-scaling-stroke"></polyline>` : null}
            </svg>
          </div>
        </div>
        <div class="card" style="padding:20px;display:flex;flex-direction:column">
          <div style="font-size:15px;font-weight:600;margin-bottom:8px">${tr('sensors')}</div>
          ${sensors.length ? sensors.map(x => html`<div style="display:flex;justify-content:space-between;padding:8px 0;border-bottom:1px solid var(--line);font-size:13px">
            <span style="color:var(--muted)">${tr('s_' + x.k)}</span><span class="mono">${fmtSensor(x)}</span></div>`)
          : html`<div class="empty">${snap ? '—' : tr('connecting')}</div>`}
        </div>
      </div>
      <div class="card" style="padding:20px">
        <div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:12px">
          <div style="font-size:15px;font-weight:600">${tr('fans')}</div>
          <a onClick=${() => this.setState({ screen: 'fans' })} style="font-size:13px">${tr('tuneCurves')}</a>
        </div>
        ${fans.length ? html`<div style="display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:8px">
          ${fans.map(f => this.FanTile(f))}</div>` : html`<div class="empty">${snap ? tr('noFans') : tr('connecting')}</div>`}
      </div>
    </div>`;
  }
  fanPct(f) { return num(f.pct) ? Math.round(f.pct) : null; }
  FanTile(f) {
    const pct = this.fanPct(f);
    return html`<div style="background:var(--soft);border-radius:10px;padding:12px 14px">
      <div style="display:flex;justify-content:space-between;align-items:baseline;gap:8px">
        <span style="font-size:13px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis">${this.fanLabel(f)}</span>
        <span class="mono" style="font-size:11px;color:var(--muted);white-space:nowrap">${f.name}</span>
      </div>
      <div class="mono" style="font-size:18px;margin-top:6px">${num(f.rpm) ? Math.round(f.rpm) : '—'} <span style="font-size:12px;color:var(--muted)">${this.tr('rpm')}${pct !== null ? ` · ${pct} %` : ''}</span></div>
      <div style="height:3px;background:var(--line);border-radius:2px;margin-top:10px;overflow:hidden"><div style=${`height:100%;width:${pct || 0}%;background:var(--accent);transition:width .6s`}></div></div>
    </div>`;
  }

  // ---------- Вентиляторы ----------
  Fans() {
    const s = this.state, tr = this.tr.bind(this), fans = s.snap ? s.snap.fans : [];
    if (!fans.length) return html`<div class="card empty">${s.snap ? tr('noFans') : tr('connecting')}</div>`;
    const sel = Math.min(s.fanSel, fans.length - 1), f = fans[sel];
    const pts = this.fanCurve(f.id), mode = this.fanMode(f.id), ft = this.fanTemp(f.src);
    const ctl = f.controllable, active = ctl && mode !== 'auto';
    const cl = pts.map(([t, p]) => `${CX(t).toFixed(1)},${CY(p).toFixed(1)}`).join(' ');
    const curveLine = `${CX(20)},${CY(pts[0][1])} ${cl} ${CX(100)},${CY(pts[4][1])}`;
    let grid = ''; for (let t = 20; t <= 100; t += 10) grid += `M${CX(t)} 10V270`; for (let p = 0; p <= 100; p += 25) grid += `M40 ${CY(p)}H620`;
    const lbl = v => this.Tshort(v);
    const markT = num(ft) ? clamp(ft, 20, 100) : null;
    const srcTxt = tr('src', tr('src_' + f.src), this.T(ft));
    return html`<div style="display:grid;grid-template-columns:260px minmax(0,1fr);gap:12px;align-items:start">
      <div class="card" style="padding:8px;display:flex;flex-direction:column;gap:2px">
        ${fans.map((x, i) => { const pct = this.fanPct(x); return html`<button type="button" class="hov" onClick=${() => this.setState({ fanSel: i })}
          style=${`padding:12px;border-radius:8px;cursor:pointer;border:0;text-align:left;color:var(--text);font:inherit;background:${i === sel ? 'var(--soft)' : 'transparent'}`}>
          <div style="display:flex;justify-content:space-between;align-items:baseline;gap:8px">
            <span style="font-size:14px;font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis">${this.fanLabel(x)}</span>
            <span class="mono" style="font-size:12px;color:var(--muted)">${pct !== null ? pct + ' %' : '—'}</span>
          </div>
          <div class="mono" style="font-size:11px;color:var(--muted);margin-top:3px">${x.name} · ${num(x.rpm) ? Math.round(x.rpm) : '—'} ${tr('rpm')}</div>
          <div style="height:3px;background:var(--line);border-radius:2px;margin-top:10px;overflow:hidden"><div style=${`height:100%;width:${pct || 0}%;background:var(--accent);transition:width .6s`}></div></div>
        </button>`; })}
      </div>
      <div class="card" style="padding:20px">
        <div style="display:flex;justify-content:space-between;align-items:center;gap:16px;margin-bottom:16px">
          <div style="min-width:0">
            <div style="font-size:15px;font-weight:600">${this.fanLabel(f)} · ${f.name}</div>
            <div style="font-size:12px;color:var(--muted);margin-top:3px">${!ctl ? tr('readOnly') : `${srcTxt} · ${active ? tr('dragHint') : tr('biosHint')}`}</div>
          </div>
          ${ctl ? html`<${Seg} opts=${PRESET_IDS.map(id => [id, tr('p_' + id)])} cur=${mode} onPick=${id => this.setFan(f.id, id)} />` : null}
        </div>
        <svg ref=${this.svgRef} viewBox="0 0 640 300" style=${`width:100%;height:auto;display:block;touch-action:none;user-select:none;opacity:${active ? 1 : .45}`}>
          <path d=${grid} style="stroke:var(--line)" stroke-width="1"></path>
          <g style="fill:var(--muted)" font-family="JetBrains Mono, monospace" font-size="10">
            <text x="40" y="290" text-anchor="middle">${lbl(20)}</text><text x="185" y="290" text-anchor="middle">${lbl(40)}</text>
            <text x="330" y="290" text-anchor="middle">${lbl(60)}</text><text x="475" y="290" text-anchor="middle">${lbl(80)}</text>
            <text x="620" y="290" text-anchor="middle">${lbl(100)}</text>
            <text x="30" y="273" text-anchor="end">0%</text><text x="30" y="143" text-anchor="end">50%</text><text x="30" y="13" text-anchor="end">100%</text>
          </g>
          <polygon points=${`${CX(20)},270 ${curveLine} ${CX(100)},270`} style="fill:var(--accent-soft)"></polygon>
          <polyline points=${curveLine} fill="none" style="stroke:var(--accent)" stroke-width="2"></polyline>
          ${markT !== null ? html`<line x1=${CX(markT)} x2=${CX(markT)} y1="10" y2="270" style="stroke:var(--text)" stroke-width="1" stroke-dasharray="3 3"></line>
          <circle cx=${CX(markT)} cy=${CY(evalCurve(pts, markT))} r="4" style="fill:var(--text)"></circle>` : null}
          ${active ? pts.map(([t, p], i) => html`<circle cx=${CX(t)} cy=${CY(p)} r="7" onPointerDown=${e => this.startDrag(i, e)} style="fill:var(--panel);stroke:var(--accent);cursor:grab" stroke-width="2"></circle>`) : null}
        </svg>
        <div style="display:grid;grid-template-columns:repeat(5,minmax(0,1fr));gap:8px;margin-top:16px">
          ${pts.map(([t, p], i) => html`<div class="mono" style="background:var(--soft);border-radius:8px;padding:10px 12px;font-size:12px">
            <div style="color:var(--muted);font-size:10px">${tr('point', i + 1)}</div><div style="margin-top:4px">${this.T(t)} → ${p} %</div></div>`)}
        </div>
        <div style="display:flex;justify-content:space-between;align-items:center;gap:16px;margin-top:16px;padding-top:16px;border-top:1px solid var(--line)">
          <div><div style="font-size:14px">${tr('fanStop')}</div><div style="font-size:12px;color:var(--muted);margin-top:2px">${tr('fanStopDesc', this.T(40))}</div></div>
          <${Toggle} on=${s.fanStop} label=${tr('fanStop')} onClick=${() => { const v = !s.fanStop; this.setState({ fanStop: v }); this.send({ c: 'fanOpts', fanStop: v }); }} />
        </div>
        <div style="display:flex;justify-content:space-between;align-items:center;gap:16px;margin-top:14px;padding-top:14px;border-top:1px solid var(--line)">
          <div><div style="font-size:14px">${tr('gpuZero')}</div><div style="font-size:12px;color:var(--muted);margin-top:2px">${tr('gpuZeroDesc', this.T(50))}</div></div>
          <${Toggle} on=${s.gpuZero} label=${tr('gpuZero')} onClick=${() => { const v = !s.gpuZero; this.setState({ gpuZero: v }); this.send({ c: 'fanOpts', gpuZero: v }); }} />
        </div>
      </div>
    </div>`;
  }

  // ---------- Подсветка ----------
  Rgb() {
    const s = this.state, tr = this.tr.bind(this), r = s.rgb, rs = s.rgbState;
    const connected = rs.status === 'connected';
    const zones = connected ? rs.devices.map((d, zi) => {
      const zOn = r.zonesOn[d.key] !== false;
      const on = zOn && r.effect !== 'off';
      const leds = Array.from({ length: 16 }, (_, i) => {
        if (!on) return { c: 'var(--line)', o: 1, g: 'none' };
        let c = r.color, o = r.bright / 100;
        if (r.effect === 'breath') o *= .2 + .8 * (.5 + .5 * Math.sin(s.rt * 2));
        if (r.effect === 'wave') o *= .15 + .85 * (.5 + .5 * Math.sin(s.rt * 3 - i * .55 - zi * .8));
        if (r.effect === 'rainbow') c = `hsl(${(i * 22 + zi * 40 + s.rt * 60) % 360},85%,55%)`;
        o = Math.max(o, .06);
        return { c, o: o.toFixed(2), g: `0 0 ${Math.round(10 * o)}px ${c}` };
      });
      return { ...d, zOn, prev: leds };
    }) : [];
    const animated = ['breath', 'wave', 'rainbow'].includes(r.effect);
    return html`<div style="display:grid;grid-template-columns:minmax(0,1fr) 320px;gap:12px;align-items:start">
      <div style="display:flex;flex-direction:column;gap:12px">
        ${!connected ? html`<div class="card" style="padding:20px 22px">
          <div style="font-size:15px;font-weight:600">${tr('rgbOff')}</div>
          <div style="font-size:13px;color:var(--muted);margin-top:6px;line-height:1.5">${tr('rgbOffDesc')}</div>
          <div style="display:flex;gap:8px;margin-top:16px">
            ${['installed', 'downloading', 'installing'].includes(this.compItem('openrgb').state)
              ? html`<span class="mono" style="font-size:12px;color:var(--muted);align-self:center">${this.compItem('openrgb').state === 'installed' ? tr('rgbStarting') : this.compStatus(this.compItem('openrgb'))}</span>`
              : html`<button type="button" class="btn primary" disabled=${s.comp.busy} onClick=${() => this.installComp(['openrgb'])}>${tr('rgbAuto')}</button>`}
            <button type="button" class="btn" onClick=${() => this.send({ c: 'rgbReconnect' })}>${tr('rgbRetry')}</button>
          </div></div>`
        : !zones.length ? html`<div class="card empty">${tr('rgbNoDevices')}</div>`
        : zones.map(z => html`<div class="card" style="padding:18px 20px">
          <div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:14px;gap:12px">
            <div style="min-width:0"><div style="font-size:14px;font-weight:500">${z.name}</div>
              <div class="mono" style="font-size:11px;color:var(--muted);margin-top:2px">${tr('leds', z.leds)}${z.vendor ? ' · ' + z.vendor : ''}</div></div>
            <${Toggle} on=${z.zOn} label=${z.name} onClick=${() => this.setRgb({ zonesOn: { ...r.zonesOn, [z.key]: !z.zOn } })} />
          </div>
          <div style="display:grid;grid-template-columns:repeat(16,minmax(0,1fr));gap:6px;background:var(--soft);border-radius:8px;padding:12px">
            ${z.prev.map(l => html`<div style=${`height:14px;border-radius:3px;background:${l.c};opacity:${l.o};box-shadow:${l.g}`}></div>`)}
          </div></div>`)}
      </div>
      <div class="card" style=${`padding:20px;display:flex;flex-direction:column;gap:22px;opacity:${connected ? 1 : .5};pointer-events:${connected ? 'auto' : 'none'}`}>
        <div>
          <div class="cap" style="margin-bottom:10px">${tr('effect')}</div>
          <div style="display:flex;flex-direction:column;gap:2px">
            ${EFFECTS.map(id => html`<button type="button" class="hov" onClick=${() => this.setRgb({ effect: id })}
              style=${`display:flex;align-items:center;gap:10px;padding:9px 10px;border-radius:8px;cursor:pointer;font-size:14px;border:0;color:var(--text);text-align:left;background:${r.effect === id ? 'var(--soft)' : 'transparent'}`}>
              <div style=${`width:14px;height:14px;border-radius:50%;box-sizing:border-box;border:${r.effect === id ? '4px solid var(--accent)' : '1.5px solid var(--muted)'}`}></div>${tr('e_' + id)}</button>`)}
          </div>
        </div>
        <div>
          <div style="display:flex;justify-content:space-between;margin-bottom:10px"><span class="cap">${tr('color')}</span><span class="mono" style="font-size:12px">${r.color.toUpperCase()}</span></div>
          <div style="display:grid;grid-template-columns:repeat(8,minmax(0,1fr));gap:8px">
            ${SWATCHES.map(c => html`<button type="button" aria-label=${c} onClick=${() => this.setRgb({ color: c, effect: r.effect === 'rainbow' || r.effect === 'off' ? 'static' : r.effect })}
              style=${`aspect-ratio:1;border-radius:50%;background:${c};cursor:pointer;padding:0;border:1px solid var(--line);box-shadow:${c === r.color ? '0 0 0 2px var(--panel), 0 0 0 4px var(--accent)' : 'none'}`}></button>`)}
          </div>
        </div>
        <div>
          <div style="display:flex;justify-content:space-between;margin-bottom:6px;font-size:13px"><label for="rgb-b">${tr('brightness')}</label><span class="mono">${r.bright} %</span></div>
          <input id="rgb-b" type="range" min="0" max="100" value=${r.bright} onInput=${e => this.setRgb({ bright: +e.target.value })} />
        </div>
        <div style=${`opacity:${animated ? 1 : .4}`}>
          <div style="display:flex;justify-content:space-between;margin-bottom:6px;font-size:13px"><label for="rgb-s">${tr('speed')}</label><span class="mono">${r.speed} %</span></div>
          <input id="rgb-s" type="range" min="0" max="100" value=${r.speed} onInput=${e => this.setRgb({ speed: +e.target.value })} />
        </div>
      </div>
    </div>`;
  }

  // ---------- GPU ----------
  Gpu() {
    const s = this.state, tr = this.tr.bind(this), snap = s.snap, gi = s.gpuInfo, caps = gi.caps || {}, g = s.gpu;
    const gs = snap ? snap.gpu : {};
    const tl = g.tl || caps.tempDefault || 83;
    const maxClk = caps.maxClock || 2800;
    const cap = g.uvCap || Math.round(maxClk * .85 / 15) * 15;
    const pDef = caps.powerDefaultW || 0;
    const stats = [
      { label: tr('gpuLoad'), value: num(gs.load) ? Math.round(gs.load) : '—', unit: '%', sub: gs.name || gi.name || tr('noGpu'), ...this.spark('gpu', 100) },
      { label: tr('gpuTemp'), value: num(gs.temp) ? (s.ui.unit === 'C' ? Math.round(gs.temp) : Math.round(gs.temp * 9 / 5 + 32)) : '—', unit: s.ui.unit === 'C' ? '°C' : '°F', sub: caps.temp ? tr('limit', this.T(tl)) : (num(gs.hotSpot) ? 'Hot Spot ' + this.T(gs.hotSpot) : ''), ...this.spark('tgpu', 100, 20) },
      { label: tr('gpuClock'), value: num(gs.clock) ? Math.round(gs.clock) : '—', unit: tr('mhz'), sub: g.uvOn && gi.supported ? `${tr('uvCap')} ${cap} ${tr('mhz')}` : `${tr('coreOff')} ${sgn(g.core)}`, ...this.spark('gclk', maxClk + 200) },
      { label: tr('powerNow'), value: num(gs.power) ? Math.round(gs.power) : '—', unit: tr('w'), sub: caps.power ? tr('limit', `${Math.round(pDef * g.pl / 100)} ${tr('w')} · ${g.pl} %`) : '', ...this.spark('gpw', Math.max(100, pDef * 1.1 || 300)) },
    ];
    const setG = k => e => { const v = +e.target.value; this.setState(st => ({ gpu: { ...st.gpu, [k]: v } })); };
    const mk = (k, label, min, max, step, fmt, dis, hint, value) => ({ id: 'gpu-' + k, label, min, max, step, value: value ?? g[k], text: fmt(value ?? g[k]), minT: fmt(min), maxT: fmt(max), onInput: setG(k), dis, hint });

    if (!gi.supported) {
      return html`<div style="display:flex;flex-direction:column;gap:12px">
        <div style="display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:12px">${stats.map(x => this.StatCard(x))}</div>
        <div class="card" style="padding:20px;font-size:13px;color:var(--muted);line-height:1.5">${tr('gpuNoTune')}</div>
      </div>`;
    }

    // Схема кривой V/F: x — относительное напряжение 0..1, частота растёт к максимуму буста
    const f0 = maxClk * .42, fStock = x => f0 + (maxClk - f0) * Math.pow(x, .7);
    const uv = g.uvOn && caps.undervolt;
    const fCur = x => uv ? Math.min(fStock(x) + g.uvOffset, cap) : fStock(x) + g.core;
    const yMin = Math.floor(f0 / 500) * 500, yMax = Math.ceil((maxClk + Math.max(0, caps.coreMax || 0)) / 500) * 500;
    const VX = x => 40 + x * 550, FY = f => 190 - (clamp(f, yMin, yMax) - yMin) / (yMax - yMin) * 180;
    const xs = Array.from({ length: 41 }, (_, i) => i / 40);
    const pl = fn => xs.map(x => `${VX(x).toFixed(1)},${FY(fn(x)).toFixed(1)}`).join(' ');
    const vfCur = pl(fCur);
    const yTicks = Array.from({ length: 5 }, (_, i) => Math.round(yMin + (yMax - yMin) * i / 4));
    let vfGrid = ''; [0, .25, .5, .75, 1].forEach(x => { vfGrid += `M${VX(x)} 10V190`; }); yTicks.forEach(f => { vfGrid += `M40 ${FY(f)}H590`; });
    const xMark = clamp(Math.pow(clamp((cap - g.uvOffset - f0) / (maxClk - f0), 0, 1), 1 / .7), 0, 1);
    const risk = g.uvOffset > 250 ? 2 : g.uvOffset > 160 ? 1 : 0;

    const uvSliders = [
      mk('uvOffset', tr('uvOffset'), 0, Math.max(15, caps.coreMax || 300), 15, v => `${sgn(v)} ${tr('mhz')}`, !uv),
      mk('uvCap', tr('uvCap'), 1200, maxClk, 15, v => `${v} ${tr('mhz')}`, !uv, null, cap),
    ];
    const oc = [
      caps.core ? mk('core', tr('coreOff'), caps.coreMin, caps.coreMax, 5, v => `${sgn(v)} ${tr('mhz')}`, uv, uv ? tr('uvCoreHint') : null)
        : { ...mk('core', tr('coreOff'), 0, 1, 1, () => '—', true, tr('unsupported')) },
      caps.mem ? mk('mem', tr('memOff'), caps.memMin, caps.memMax, 25, v => `${sgn(v)} ${tr('mhz')}`, false)
        : { ...mk('mem', tr('memOff'), 0, 1, 1, () => '—', true, tr('unsupported')) },
      caps.power ? mk('pl', tr('plimit'), caps.powerMinPct, caps.powerMaxPct, 1, v => `${v} % · ${Math.round(pDef * v / 100)} ${tr('w')}`, false)
        : { ...mk('pl', tr('plimit'), 0, 1, 1, () => '—', true, tr('unsupported')) },
      caps.temp ? mk('tl', tr('tlimit'), caps.tempMin, caps.tempMax, 1, v => this.T(v), false, null, tl)
        : { ...mk('tl', tr('tlimit'), 0, 1, 1, () => '—', true, tr('unsupported')) },
    ];
    const cardBox = (label, body) => html`<div style="background:var(--soft);border-radius:8px;padding:10px 12px">
      <div class="mono" style="font-size:10px;letter-spacing:.06em;text-transform:uppercase;color:var(--muted)">${label}</div>${body}</div>`;
    const applyPayload = () => ({ ...g, uvCap: cap, tl });

    return html`<div style="display:flex;flex-direction:column;gap:12px">
      <div style="display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:12px">${stats.map(x => this.StatCard(x))}</div>
      <div style="display:grid;grid-template-columns:minmax(0,3fr) minmax(0,2fr);gap:12px;align-items:start">
        <section class="card" style="padding:20px">
          <div style="display:flex;justify-content:space-between;align-items:flex-start;gap:16px;margin-bottom:14px">
            <div><div style="font-size:15px;font-weight:600">${tr('uv')}</div><div style="font-size:12px;color:var(--muted);margin-top:3px">${tr('uvDesc')}</div></div>
            <${Toggle} on=${uv} label=${tr('uvOn')} disabled=${!caps.undervolt} onClick=${() => this.setState(st => ({ gpu: { ...st.gpu, uvOn: !st.gpu.uvOn, uvCap: st.gpu.uvCap || cap } }))} />
          </div>
          <div style="display:flex;justify-content:space-between;font-size:12px;color:var(--muted);margin-bottom:6px">
            <span>${tr('freqMhz')}</span>
            <div style="display:flex;gap:16px">
              <div style="display:flex;align-items:center;gap:6px"><div style="width:12px;height:0;border-top:2px dashed var(--muted)"></div>${tr('stockCurve')}</div>
              <div style="display:flex;align-items:center;gap:6px"><div style="width:12px;height:2px;background:var(--accent)"></div>${tr('curCurve')}</div>
            </div>
          </div>
          <svg viewBox="0 0 600 220" role="img" aria-label=${tr('uv')} style="width:100%;height:auto;display:block">
            <path d=${vfGrid} style="stroke:var(--line)" stroke-width="1"></path>
            <g style="fill:var(--muted)" font-family="JetBrains Mono, monospace" font-size="10">
              <text x="590" y="208" text-anchor="end">${tr('voltage')}</text>
              ${yTicks.map(f => html`<text x="32" y=${FY(f) + 3} text-anchor="end">${f}</text>`)}
            </g>
            <polygon points=${`${VX(0)},190 ${vfCur} ${VX(1)},190`} style="fill:var(--accent-soft)"></polygon>
            <polyline points=${pl(fStock)} fill="none" style="stroke:var(--muted)" stroke-width="1.5" stroke-dasharray="4 3"></polyline>
            <polyline points=${vfCur} fill="none" style="stroke:var(--accent)" stroke-width="2"></polyline>
            <line x1=${VX(xMark)} x2=${VX(xMark)} y1="10" y2="190" style="stroke:var(--text)" stroke-width="1" stroke-dasharray="3 3" opacity=${uv ? 1 : 0}></line>
            <circle cx=${VX(xMark)} cy=${FY(cap)} r="6" style="fill:var(--accent);stroke:var(--panel)" stroke-width="2" opacity=${uv ? 1 : 0}></circle>
          </svg>
          <div style="display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:22px 32px;margin-top:16px">${uvSliders.map(x => this.Slider(x))}</div>
          <div style="font-size:12px;color:var(--muted);margin-top:10px">${uv ? tr('uvRef', sgn(g.uvOffset), cap) : tr('uvOffRef')}</div>
          <div style="display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:8px;margin-top:16px">
            ${cardBox(tr('powerNow'), html`<div class="mono" style="font-size:16px;margin-top:4px">${num(gs.power) ? Math.round(gs.power) + ' ' + tr('w') : '—'}</div>`)}
            ${cardBox(tr('tempNow'), html`<div class="mono" style="font-size:16px;margin-top:4px">${this.T(gs.temp)}</div>`)}
            ${cardBox(tr('risk'), html`<div style="display:flex;align-items:center;gap:8px;font-size:14px;margin-top:5px">
              <div style=${`width:8px;height:8px;border-radius:50%;flex-shrink:0;background:${uv ? ['#19C37D', '#FFB020', '#FF3B5C'][risk] : 'var(--muted)'}`}></div>${uv ? tr('risk' + risk) : tr('off')}</div>`)}
          </div>
          <div style="font-size:12px;color:var(--muted);margin-top:16px;padding-top:16px;border-top:1px solid var(--line)">${tr('testHint')}</div>
        </section>
        <section class="card" style="padding:20px">
          <div style="font-size:15px;font-weight:600">${tr('oc')}</div>
          <div style="font-size:12px;color:var(--muted);margin-top:3px;margin-bottom:20px">${gi.name}${pDef ? ` · TGP ${pDef} ${tr('w')}` : ''}</div>
          <div style="display:flex;flex-direction:column;gap:22px">${oc.map(x => this.Slider(x))}</div>
          <div style="display:flex;justify-content:space-between;align-items:center;gap:16px;margin-top:20px;padding-top:16px;border-top:1px solid var(--line)">
            <div><div style="font-size:14px">${tr('bootApply')}</div><div style="font-size:12px;color:var(--muted);margin-top:2px">${tr('bootApplyDesc')}</div></div>
            <${Toggle} on=${g.boot} label=${tr('bootApply')} onClick=${() => { const v = !g.boot; this.setState(st => ({ gpu: { ...st.gpu, boot: v } })); this.send({ c: 'gpuBoot', on: v }); }} />
          </div>
          <div style="display:flex;gap:8px;justify-content:flex-end;margin-top:16px">
            <button type="button" class="btn" onClick=${() => { this.setState(st => ({ gpu: { uvOn: false, uvOffset: 150, uvCap: 0, core: 0, mem: 0, pl: 100, tl: 0, boot: st.gpu.boot } })); this.send({ c: 'gpuReset' }); }}>${tr('reset')}</button>
            <button type="button" class="btn primary" onClick=${() => this.send({ c: 'gpuApply', gpu: applyPayload() })}>${tr('apply')}</button>
          </div>
        </section>
      </div>
    </div>`;
  }

  // ---------- Обновления ----------
  Updates() {
    const s = this.state, tr = this.tr.bind(this), u = s.upd;
    const avail = u.items.filter(i => i.state === 'avail' || i.state === 'run').length;
    const fmtDate = iso => { if (!iso) return tr('never'); const d = new Date(iso); return isNaN(d) ? iso : d.toLocaleString(s.ui.lang === 'ru' ? 'ru-RU' : 'en-US', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }); };
    const summary = avail ? tr('updAvail', avail) : u.lastCheck ? tr('updNone') : tr('updNever');
    const busy = u.checking || u.installing;
    const catName = c => { const k = 'c_' + c; const v = tr(k); return v === k ? tr('c_other') : v; };
    const vendorUrl = v => { const m = VENDOR_SUPPORT.find(([re]) => re.test(v || '')); return m ? m[1] : null; };
    return html`<div style="display:flex;flex-direction:column;gap:12px">
      <div class="card" style="padding:16px 20px;display:flex;justify-content:space-between;align-items:center;gap:16px">
        <div><div style="font-size:14px;font-weight:500">${summary}</div><div class="mono" style="font-size:12px;color:var(--muted);margin-top:3px">${tr('lastCheck', fmtDate(u.lastCheck))}</div></div>
        <div style="display:flex;gap:8px">
          <button type="button" class="btn" disabled=${busy} onClick=${() => this.send({ c: 'updCheck' })}>${u.checking ? tr('checking') : tr('check')}</button>
          <button type="button" class="btn primary" disabled=${busy || !u.items.some(i => i.state === 'avail')} onClick=${() => this.send({ c: 'updInstall', ids: u.items.filter(i => i.state === 'avail').map(i => i.id) })}>${tr('updateAll')}</button>
        </div>
      </div>
      <div class="card" style="padding:0 20px">
        ${!u.items.length ? html`<div class="empty">${tr('loading')}</div>` : u.items.map((it, idx) => {
          const sub = it.state === 'bios' ? `${catName('firmware')}${it.size ? ' · ' + it.size : ''} · ${tr('biosNote')}`
            : [catName(it.cat), it.size, it.state === 'ok' ? it.vendor : null].filter(Boolean).join(' · ');
          const ver = it.next && it.state !== 'ok' && it.state !== 'done' ? `${it.cur} → ${it.next}` : it.cur;
          let act;
          if (it.state === 'avail') act = html`<button type="button" class="hop" disabled=${busy} onClick=${() => this.send({ c: 'updInstall', ids: [it.id] })} style="padding:7px 14px;border-radius:8px;border:0;background:var(--accent-soft);color:var(--accent);font:inherit;font-size:13px;font-weight:500;cursor:pointer">${tr('update')}</button>`;
          else if (it.state === 'run') act = html`<div style="width:140px"><div class="mono" style="font-size:11px;color:var(--muted);text-align:right;margin-bottom:5px">${Math.round(it.pct)} %</div>
            <div style="height:4px;background:var(--soft);border-radius:2px;overflow:hidden"><div style=${`height:100%;width:${it.pct}%;background:var(--accent);transition:width .4s`}></div></div></div>`;
          else if (it.state === 'failed') act = html`<button type="button" class="btn" disabled=${busy} onClick=${() => this.send({ c: 'updInstall', ids: [it.id] })}>${tr('retry')}</button>`;
          else if (it.state === 'firmware') act = html`<span style="font-size:12px;color:var(--muted);text-align:right">${tr('viaWU')}</span>`;
          else if (it.state === 'bios') { const url = vendorUrl(it.vendor); act = url ? html`<a style="font-size:13px" onClick=${() => window.cc.open(url)}>${tr('vendorSite')}</a>` : html`<span style="font-size:13px;color:var(--muted)">—</span>`; }
          else act = html`<div style="display:flex;align-items:center;gap:6px;font-size:13px;color:var(--muted)"><svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><path d="M5 12l5 5 9-10"></path></svg>${it.state === 'done' ? tr('installed') : tr('upToDate')}</div>`;
          return html`<div style=${`display:grid;grid-template-columns:minmax(0,1fr) 200px 160px;align-items:center;gap:16px;padding:16px 0;${idx < u.items.length - 1 ? 'border-bottom:1px solid var(--line)' : ''}`}>
            <div style="min-width:0"><div style="font-size:14px;font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis" title=${it.title || it.name}>${it.name}</div>
              <div style="font-size:12px;color:var(--muted);margin-top:2px">${sub}</div></div>
            <div class="mono" style="font-size:12px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap">${ver}</div>
            <div style="display:flex;justify-content:flex-end">${act}</div>
          </div>`;
        })}
      </div>
    </div>`;
  }

  // ---------- Устройства ----------
  Devices() {
    const s = this.state, tr = this.tr.bind(this);
    if (!s.devices) return html`<div class="card empty">${tr('loading')}</div>`;
    const val = v => s.ui.lang === 'ru' ? v.replace(/\bGHz\b/, 'ГГц').replace(/\bMB\b/, 'МБ').replace(/\bGB\b/, 'ГБ').replace(/\bTB\b/, 'ТБ').replace(/\bMT\/s\b/, 'МТ/с').replace(/ W$/, ' Вт').replace(/ V$/, ' В') : v;
    return html`<div style="display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:12px">
      ${s.devices.map(d => html`<div class="card" style="padding:20px">
        <div class="cap">${tr('d_' + d.cat)}</div>
        <div style="font-size:16px;font-weight:600;margin:6px 0 12px">${d.name === 'rails' ? tr('d_rails') : d.name}</div>
        ${d.rows.map(([k, v]) => html`<div style="display:flex;justify-content:space-between;gap:16px;padding:7px 0;border-top:1px solid var(--line);font-size:13px">
          <span style="color:var(--muted)">${k.startsWith('rail:') ? k.slice(5) : tr('r_' + k)}</span><span class="mono" style="text-align:right">${val(v)}</span></div>`)}
      </div>`)}
    </div>`;
  }

  // ---------- Настройки ----------
  Settings() {
    const s = this.state, tr = this.tr.bind(this);
    const segRows = [
      { label: tr('theme'), desc: tr('themeDesc'), opts: [['light', tr('light')], ['dark', tr('dark')]], cur: s.ui.theme, pick: id => this.setUi({ theme: id }) },
      { label: tr('units'), desc: tr('unitsDesc'), opts: [['C', '°C'], ['F', '°F']], cur: s.ui.unit, pick: id => this.setUi({ unit: id }) },
      { label: tr('pollRow'), desc: tr('pollDesc'), opts: [[1, tr('sec', 1)], [2, tr('sec', 2)], [5, tr('sec', 5)]], cur: s.ui.poll, pick: id => this.setUi({ poll: id }) },
    ];
    const setApp = k => () => { const app = { ...s.app, [k]: !s.app[k] }; this.setState({ app }); this.send({ c: 'app', app }); };
    const toggles = [['autostart', 'autostartDesc'], ['tray', 'trayDesc'], ['notify', 'notifyDesc']];
    return html`<div style="max-width:720px;display:flex;flex-direction:column;gap:12px">
      <div class="card" style="padding:4px 20px">
        ${[...segRows.map(r => html`<div key=${r.label} style="display:flex;justify-content:space-between;align-items:center;gap:20px;padding:14px 0;border-bottom:1px solid var(--line)">
          <div><div style="font-size:14px">${r.label}</div><div style="font-size:12px;color:var(--muted);margin-top:2px">${r.desc}</div></div>
          <${Seg} opts=${r.opts} cur=${r.cur} onPick=${r.pick} /></div>`),
        html`<div key="lang" style="display:flex;justify-content:space-between;align-items:center;padding:14px 0">
          <label for="lang" style="font-size:14px">${tr('lang')}</label>
          <select id="lang" value=${s.ui.lang} onChange=${e => this.setUi({ lang: e.target.value })} style="background:var(--soft);color:var(--text);border:1px solid var(--line);border-radius:8px;padding:7px 10px;font-size:13px">
            <option value="ru">Русский</option><option value="en">English</option>
          </select>
        </div>`]}
      </div>
      <div class="card" style="padding:4px 20px">
        ${toggles.map(([k, d], i) => html`<div style=${`display:flex;justify-content:space-between;align-items:center;gap:20px;padding:14px 0;${i < 2 ? 'border-bottom:1px solid var(--line)' : ''}`}>
          <div><div style="font-size:14px">${tr(k)}</div><div style="font-size:12px;color:var(--muted);margin-top:2px">${tr(d)}</div></div>
          <${Toggle} on=${s.app[k]} label=${tr(k)} onClick=${setApp(k)} /></div>`)}
      </div>
      <div class="card" style="padding:4px 20px">
        <div style="display:flex;justify-content:space-between;align-items:center;gap:20px;padding:14px 0;border-bottom:1px solid var(--line)">
          <div><div style="font-size:14px">${tr('comp_auto')}</div><div style="font-size:12px;color:var(--muted);margin-top:2px">${tr('comp_autoDesc')}</div></div>
          <${Toggle} on=${!!s.ui.compAuto} label=${tr('comp_auto')} onClick=${() => { const v = !s.ui.compAuto; this.setUi({ compAuto: v }); if (v) this.installComp(this.compMissing()); }} />
        </div>
        ${this.ComponentRow('pawnio')}
        ${this.ComponentRow('openrgb')}
        <div style="display:flex;justify-content:flex-end;padding:14px 0">
          <button type="button" class="btn primary" disabled=${s.comp.busy || !this.compMissing().length} onClick=${() => this.installComp(this.compMissing())}>
            ${s.comp.busy ? tr('cs_installing') : tr('comp_install')}</button>
        </div>
      </div>
      <div class="mono" style="font-size:12px;color:var(--muted);padding:4px 4px">${tr('build', s.version)}</div>
    </div>`;
  }

  render() {
    const s = this.state, tr = this.tr.bind(this);
    const avail = s.upd.items.filter(i => i.state === 'avail').length;
    const live = !!s.snap && !s.coreState;
    const screens = { overview: 'Overview', fans: 'Fans', rgb: 'Rgb', gpu: 'Gpu', updates: 'Updates', devices: 'Devices', settings: 'Settings' };
    const themeIcon = s.ui.theme === 'light' ? 'M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5z' : 'M12 8a4 4 0 1 0 0 8a4 4 0 1 0 0-8M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4';
    return html`<div class="app">
      <div class="titlebar">
        <div style="display:flex;align-items:center;gap:10px">
          <svg width="22" height="22" viewBox="0 0 24 24" aria-hidden="true" style="flex-shrink:0;filter:drop-shadow(0 0 6px var(--accent-soft))">
            <defs><linearGradient id="ccLogo" x1="0" y1="0" x2="1" y2="1"><stop offset="0" style="stop-color:var(--accent)"></stop><stop offset="1" style="stop-color:color-mix(in srgb,var(--accent) 35%,#000)"></stop></linearGradient></defs>
            <path d="M12 1.8l8.8 5.1v10.2L12 22.2l-8.8-5.1V6.9z" fill="url(#ccLogo)"></path>
            <path d="M12 1.8l8.8 5.1v10.2L12 22.2l-8.8-5.1V6.9z" fill="none" stroke="#fff" stroke-opacity=".25" stroke-width="1"></path>
            <path d="M5.5 12.6h3l1.6-3.6 2.6 7 1.9-4.4h3.9" fill="none" stroke="#fff" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"></path>
          </svg>
          <div style="font-size:13px;font-weight:600;letter-spacing:.01em">Control Center</div>
        </div>
        <div style="display:flex;height:100%">
          <button type="button" class="winbtn" aria-label=${tr('minimize')} onClick=${() => window.cc.win('min')}><svg width="10" height="10" viewBox="0 0 10 10"><path d="M0 5h10" stroke="currentColor"></path></svg></button>
          <button type="button" class="winbtn" aria-label=${tr('maximize')} onClick=${() => window.cc.win('max')}><svg width="10" height="10" viewBox="0 0 10 10"><rect x=".5" y=".5" width="9" height="9" fill="none" stroke="currentColor"></rect></svg></button>
          <button type="button" class="winbtn close" aria-label=${tr('close')} onClick=${() => window.cc.win('close')}><svg width="10" height="10" viewBox="0 0 10 10"><path d="M0 0l10 10M10 0L0 10" stroke="currentColor"></path></svg></button>
        </div>
      </div>
      <div style="flex:1;min-height:0;display:flex">
        <nav aria-label="Разделы" style="width:236px;flex-shrink:0;display:flex;flex-direction:column;padding:16px 12px;box-sizing:border-box;gap:3px;border-right:1px solid var(--line);background:var(--side)">
          ${NAV.map(n => { const a = n.id === s.screen; return html`<button type="button" class="hov" onClick=${() => this.setState({ screen: n.id })}
            style=${`display:flex;align-items:center;gap:12px;width:100%;height:40px;padding:0 12px;border:0;border-radius:9px;cursor:pointer;text-align:left;background:${a ? 'var(--accent-soft)' : 'transparent'};color:${a ? 'var(--accent)' : 'var(--text)'};font-size:14px;font-weight:${a ? 600 : 400};box-shadow:inset 3px 0 0 ${a ? 'var(--accent)' : 'transparent'};transition:background .15s`}>
            <${Icon} d=${n.icon} /><span>${tr('nav_' + n.id)}</span>
            ${n.id === 'updates' && avail ? html`<span class="mono" style="margin-left:auto;font-size:11px;background:var(--accent);color:#fff;border-radius:10px;padding:1px 7px">${avail}</span>` : null}
          </button>`; })}
          <div style="margin-top:auto;display:flex;align-items:center;gap:8px;padding:0 4px">
            <button type="button" class="hov" aria-label=${tr('themeToggle')} onClick=${() => this.setUi({ theme: s.ui.theme === 'light' ? 'dark' : 'light' })}
              style="width:36px;height:36px;border-radius:9px;display:flex;align-items:center;justify-content:center;cursor:pointer;color:var(--muted);border:1px solid var(--line);background:var(--panel);padding:0">
              <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" aria-hidden="true"><path d=${themeIcon}></path></svg>
            </button>
            <div class="mono" style="font-size:11px;color:var(--muted)">v ${s.version}</div>
          </div>
        </nav>
        <main style="flex:1;min-width:0;overflow:auto;padding:28px 32px 40px;box-sizing:border-box;background:radial-gradient(900px 260px at 75% -120px,var(--accent-soft),transparent 70%)">
          <div style="display:flex;align-items:flex-end;justify-content:space-between;gap:16px;margin-bottom:24px">
            <div>
              <div style="font-size:26px;font-weight:650;letter-spacing:-.02em">${tr('nav_' + s.screen)}</div>
              <div style="font-size:14px;color:var(--muted);margin-top:4px">${tr('nav_' + s.screen + '_sub')}</div>
            </div>
            <div class="mono" style="display:flex;align-items:center;gap:8px;font-size:12px;color:var(--muted);background:var(--panel);border:1px solid var(--line);border-radius:999px;padding:6px 12px;white-space:nowrap">
              <div style=${`width:7px;height:7px;border-radius:50%;background:${live ? '#19C37D' : 'var(--muted)'};box-shadow:0 0 8px ${live ? '#19C37D' : 'transparent'}`}></div>${live ? tr('poll', s.ui.poll) : s.ready ? tr('noData') : tr('connecting')}
            </div>
          </div>
          ${this.Banners()}
          ${this[screens[s.screen]]()}
        </main>
      </div>
      ${this.ComponentsModal()}
      ${s.toast ? html`<div role="status" style="position:absolute;bottom:24px;left:50%;transform:translateX(-50%);background:var(--text);color:var(--bg);padding:10px 18px;border-radius:8px;font-size:13px;box-shadow:0 8px 24px rgba(0,0,0,.2);max-width:80%">${s.toast}</div>` : null}
    </div>`;
  }
}

render(html`<${App} />`, document.getElementById('root'));
