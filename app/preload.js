'use strict';
const { contextBridge, ipcRenderer } = require('electron');

// Узкий мост: интерфейс может только отправлять команды ядру и получать его сообщения.
contextBridge.exposeInMainWorld('cc', {
  send: cmd => ipcRenderer.send('core', cmd),
  on: cb => ipcRenderer.on('core', (_e, msg) => cb(msg)),
  hello: () => ipcRenderer.invoke('hello'),
  win: action => ipcRenderer.send('win', action),
  open: url => ipcRenderer.send('open', url),
});
