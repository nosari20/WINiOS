'use strict';
// Runs the real terminal page script (Terminal/terminal.js) against stand-ins for the DOM, the WebView2 bridge
// and xterm.js, to check what the page hands to the host.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const TERMINAL_DIR = path.join(__dirname, '..', '..', 'IosDevSetup', 'Terminal');

function element() {
  return {
    hidden: true, disabled: false, className: '', style: {}, clientWidth: 800, clientHeight: 600,
    offsetWidth: 100, offsetHeight: 50,
    classList: { toggle() {} },
    addEventListener() {}, appendChild() {}, remove() {}, contains() { return false; },
  };
}

// A stand-in for xterm's Terminal: keeps what it was given, runs write callbacks when told to.
class FakeTerminal {
  constructor(options) {
    this.options = { ...options };
    this.cols = 80; this.rows = 24;
    this.written = [];   // [{ data, callback }] not yet parsed
    this.disposed = false;
    FakeTerminal.all.push(this);
  }
  loadAddon() {}
  open() {}
  attachCustomKeyEventHandler(handler) { this.keyHandler = handler; }
  onData(handler) { this.dataHandler = handler; }
  write(data, callback) { this.written.push({ data, callback }); }
  // xterm parsing what it was given, in order (its callbacks run after each write is parsed).
  parseAll() { for (const w of this.written.splice(0)) if (w.callback) w.callback(); }
  parseOne() { const w = this.written.shift(); if (w && w.callback) w.callback(); }
  dispose() { this.disposed = true; }
  focus() {} clear() {} paste() {} clearSelection() {}
  hasSelection() { return false; }
  getSelection() { return ''; }
}

function loadPage() {
  FakeTerminal.all = [];
  const posted = [];
  const listeners = [];
  const elements = new Map();
  const document = {
    getElementById(id) { if (!elements.has(id)) elements.set(id, element()); return elements.get(id); },
    createElement: () => element(),
    addEventListener() {},
    body: element(),
  };
  const webview = {
    postMessage(message) { posted.push(message); },
    addEventListener(type, listener) { if (type === 'message') listeners.push(listener); },
  };
  const window = { chrome: { webview }, addEventListener() {}, innerWidth: 1000, innerHeight: 800 };
  const context = vm.createContext({
    window, document, console,
    Terminal: FakeTerminal,
    FitAddon: { FitAddon: class { fit() {} } },
    ResizeObserver: class { observe() {} },
  });
  for (const file of ['terminal-core.js', 'terminal.js'])
    vm.runInContext(fs.readFileSync(path.join(TERMINAL_DIR, file), 'utf8'), context, { filename: file });
  // The host posts with PostWebMessageAsJson: the page gets the parsed object.
  const send = (message) => { for (const l of listeners) l({ data: message }); };
  return { posted, send, terminals: FakeTerminal.all };
}

test('the page posts its messages as objects, like the editor page (the host reads WebMessageAsJson)', () => {
  const page = loadPage();
  assert.equal(page.posted.length, 1);
  assert.equal(typeof page.posted[0], 'object', 'ready was posted as ' + typeof page.posted[0]);
  assert.equal(page.posted[0].t, 'ready');
});

test('keystrokes reach the host as an object with the terminal id', () => {
  const page = loadPage();
  page.send({ t: 'open', id: 't1', name: 'PowerShell 1' });
  page.terminals[0].dataHandler('ls\r');
  const input = page.posted.find((m) => typeof m === 'object' && m.t === 'in');
  assert.ok(input, 'no input message among ' + JSON.stringify(page.posted));
  assert.equal(input.id, 't1');
  assert.equal(input.data, 'ls\r');
  for (const m of page.posted) assert.equal(typeof m, 'object');
});
