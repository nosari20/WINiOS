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

// The page's ack messages, copied out of the page's realm so deepEqual compares them as plain objects.
const acksOf = (page) => page.posted.filter((m) => m.t === 'ack').map((m) => ({ ...m }));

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

test('output is written with a callback and acknowledged, as an object, once xterm has parsed it', () => {
  const page = loadPage();
  page.send({ t: 'open', id: 't1', name: 'PowerShell 1' });
  page.send({ t: 'out', id: 't1', data: 'hello' });
  const term = page.terminals[0];
  assert.equal(term.written.length, 1);
  assert.equal(term.written[0].data, 'hello');
  assert.equal(typeof term.written[0].callback, 'function');
  assert.equal(acksOf(page).length, 0, 'acknowledged before xterm parsed it');
  term.parseAll();
  assert.deepEqual(acksOf(page), [{ t: 'ack', id: 't1', chars: 5 }]);
});

test('a flood is acknowledged in batches that add up to everything written', () => {
  const page = loadPage();
  page.send({ t: 'open', id: 't1', name: 'bash 1' });
  const chunk = 'x'.repeat(65536);
  for (let i = 0; i < 8; i++) page.send({ t: 'out', id: 't1', data: chunk });
  const term = page.terminals[0];
  term.parseOne();
  term.parseOne();
  const early = acksOf(page);
  assert.ok(early.length >= 1 && early.length <= 2, 'acks: ' + JSON.stringify(early));
  term.parseAll();
  const acks = acksOf(page);
  assert.ok(acks.length < 8 + 1);
  assert.equal(acks.reduce((n, m) => n + m.chars, 0), 8 * 65536);
  for (const m of acks) { assert.equal(typeof m, 'object'); assert.equal(m.id, 't1'); }
});

test('output for a terminal the page no longer has is acknowledged at once', () => {
  const page = loadPage();
  page.send({ t: 'out', id: 't9', data: 'late' });
  assert.deepEqual(acksOf(page), [{ t: 'ack', id: 't9', chars: 4 }]);
});

test('a closed terminal sends no more acks', () => {
  const page = loadPage();
  page.send({ t: 'open', id: 't1', name: 'bash 1' });
  page.send({ t: 'out', id: 't1', data: 'abc' });
  const term = page.terminals[0];
  page.send({ t: 'close', id: 't1' });
  term.parseAll();
  assert.deepEqual(acksOf(page), []);
});
