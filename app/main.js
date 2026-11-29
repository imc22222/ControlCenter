'use strict';
// Главный процесс Electron: окно без системной рамки (как в макете), трей и запуск ядра ControlCenter.Core.
// Ядро общается строками JSON через stdin/stdout — без сетевых портов.
const { app, BrowserWindow, ipcMain, Tray, Menu, Notification, nativeImage, shell } = require('electron');
const { spawn } = require('child_process');
const path = require('path');
const fs = require('fs');
const readline = require('readline');

const startHidden = process.argv.includes('--hidden');
let win = null;
let tray = null;
let core = null;
let quitting = false;
let trayOnClose = true;
let lastHello = null;
let restarts = 0;

if (!app.requestSingleInstanceLock()) {
  app.quit();
} else {
  app.on('second-instance', () => showWindow());
}

function corePath() {
  const exe = 'ControlCenter.Core.exe';
  const candidates = app.isPackaged
    ? [path.join(process.resourcesPath, 'core', exe)]
    : [
        path.join(__dirname, '..', 'core', 'publish', exe),
        path.join(__dirname, '..', 'core', 'bin', 'Release', 'net8.0-windows', 'win-x64', exe),
        path.join(__dirname, '..', 'core', 'bin', 'Debug', 'net8.0-windows', 'win-x64', exe),
      ];
  return candidates.find(p => fs.existsSync(p)) || candidates[0];
}

function toRenderer(msg) {
  if (win && !win.isDestroyed()) win.webContents.send('core', msg);
}

function startCore() {
  const exe = corePath();
  if (!fs.existsSync(exe)) {
    toRenderer({ t: 'fatal', d: { key: 'coreMissing', path: exe } });
    return;
  }
  core = spawn(exe, ['--app', process.execPath], { windowsHide: true, stdio: ['pipe', 'pipe', 'pipe'] });
  const rl = readline.createInterface({ input: core.stdout });
  rl.on('line', line => {
    let msg;
    try { msg = JSON.parse(line); } catch { return; }
    if (msg.t === 'hello') {
      lastHello = msg;
      restarts = 0;
      const a = msg.d.settings && msg.d.settings.app;
      if (a) trayOnClose = a.tray !== false;
    }
    if (msg.t === 'app') trayOnClose = msg.d.tray !== false;
    if (msg.t === 'notify') notify(msg.d);
    toRenderer(msg);
  });
  core.stderr.on('data', () => {});
  core.on('exit', code => {
    core = null;
    if (quitting) return;
    // 75 — ядро само просит перезапуск (например, после установки драйвера PawnIO)
    if (code === 75) { toRenderer({ t: 'coreDown', d: { code, planned: true } }); setTimeout(startCore, 300); return; }
    // Ядро упало: перезапускаем (оно само возвращает вентиляторы под управление BIOS при старте)
    toRenderer({ t: 'coreDown', d: { code } });
    if (restarts++ < 5) setTimeout(startCore, 1500);
  });
}

function sendCore(obj) {
  if (core && core.stdin.writable) core.stdin.write(JSON.stringify(obj) + '\n');
}

function notify(d) {
  if (!Notification.isSupported()) return;
  const n = new Notification({
    title: 'Control Center',
    body: d.key === 'updAvail' ? `Доступно обновлений драйверов: ${d.count}` : String(d.text || ''),
  });
  n.on('click', () => { showWindow(); toRenderer({ t: 'goto', d: 'updates' }); });
  n.show();
}

function iconImage() {
  const p = path.join(__dirname, 'build', 'icon.png');
  return fs.existsSync(p) ? nativeImage.createFromPath(p) : nativeImage.createEmpty();
}

function createWindow() {
  win = new BrowserWindow({
    width: 1280,
    height: 800,
    minWidth: 1100,
    minHeight: 680,
    frame: false,
    show: false,
    backgroundColor: '#0e1015',
    title: 'Control Center',
    icon: iconImage(),
    webPreferences: {
      preload: path.join(__dirname, 'preload.js'),
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
      spellcheck: false,
    },
  });
  win.removeMenu();
  win.loadFile(path.join(__dirname, 'renderer', 'index.html'));
  win.once('ready-to-show', () => { if (!startHidden) win.show(); });
  win.on('close', e => {
    if (!quitting && trayOnClose) { e.preventDefault(); win.hide(); }
  });
  win.on('maximize', () => toRenderer({ t: 'win', d: { max: true } }));
  win.on('unmaximize', () => toRenderer({ t: 'win', d: { max: false } }));
  // Внешние ссылки — в браузере, а не внутри приложения
  win.webContents.setWindowOpenHandler(({ url }) => {
    if (/^https:\/\//.test(url)) shell.openExternal(url);
    return { action: 'deny' };
  });
  win.webContents.on('will-navigate', e => e.preventDefault());
}

function showWindow() {
  if (!win) return;
  if (win.isMinimized()) win.restore();
  win.show();
  win.focus();
}

function createTray() {
  tray = new Tray(iconImage());
  tray.setToolTip('Control Center');
  tray.setContextMenu(Menu.buildFromTemplate([
    { label: 'Открыть Control Center', click: showWindow },
    { type: 'separator' },
    { label: 'Выход', click: quit },
  ]));
  tray.on('click', showWindow);
}

function quit() {
  quitting = true;
  sendCore({ c: 'quit' });
  // Даём ядру вернуть вентиляторы под управление BIOS
  setTimeout(() => { try { core && core.kill(); } catch {} app.quit(); }, 1500);
}

ipcMain.on('core', (_e, cmd) => {
  if (cmd && typeof cmd === 'object' && typeof cmd.c === 'string') sendCore(cmd);
});
ipcMain.on('win', (_e, action) => {
  if (!win) return;
  if (action === 'min') win.minimize();
  else if (action === 'max') win.isMaximized() ? win.unmaximize() : win.maximize();
  else if (action === 'close') win.close();
});
ipcMain.handle('hello', () => lastHello);
ipcMain.on('open', (_e, url) => {
  if (typeof url === 'string' && /^https:\/\//.test(url)) shell.openExternal(url);
});

app.whenReady().then(() => {
  createWindow();
  createTray();
  startCore();
});

app.on('before-quit', () => { quitting = true; });
app.on('will-quit', () => { try { core && core.stdin.end(); } catch {} });
app.on('window-all-closed', () => { /* остаёмся в трее */ });
