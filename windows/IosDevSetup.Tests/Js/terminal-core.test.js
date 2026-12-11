'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const core = require('../../IosDevSetup/Terminal/terminal-core.js');

function key(keyCode, mods = {}, extra = {}) {
  return { type: 'keydown', key: '', keyCode, ctrlKey: !!mods.ctrl, shiftKey: !!mods.shift, altKey: !!mods.alt, metaKey: false, ...extra };
}
const F5 = [{ keyCode: 116, ctrl: false, shift: false, alt: false, command: 'run' }];

test('app chord runs the app command', () => {
  assert.deepEqual(core.routeKey(key(116), F5, false), { kind: 'app', command: 'run' });
});

test('ctrl+c copies only with a selection', () => {
  assert.deepEqual(core.routeKey(key(67, { ctrl: true }), [], true), { kind: 'copy' });
  assert.deepEqual(core.routeKey(key(67, { ctrl: true }), [], false), { kind: 'shell' });
});

test('ctrl+v pastes', () => {
  assert.deepEqual(core.routeKey(key(86, { ctrl: true }), [], false), { kind: 'paste' });
});

test('ctrl+shift+c and ctrl+shift+v copy and paste unless bound', () => {
  assert.deepEqual(core.routeKey(key(67, { ctrl: true, shift: true }), [], true), { kind: 'copy' });
  assert.deepEqual(core.routeKey(key(86, { ctrl: true, shift: true }), [], false), { kind: 'paste' });
  const bound = [
    { keyCode: 67, ctrl: true, shift: true, alt: false, command: 'c-cmd' },
    { keyCode: 86, ctrl: true, shift: true, alt: false, command: 'v-cmd' },
  ];
  assert.deepEqual(core.routeKey(key(67, { ctrl: true, shift: true }), bound, true), { kind: 'app', command: 'c-cmd' });
  assert.deepEqual(core.routeKey(key(86, { ctrl: true, shift: true }), bound, false), { kind: 'app', command: 'v-cmd' });
});

test('altgr character goes to the shell', () => {
  const shortcuts = [{ keyCode: 48, ctrl: true, shift: false, alt: false, command: 'zoom-reset' }];
  assert.deepEqual(core.routeKey(key(48, { ctrl: true, alt: true }, { key: '@' }), shortcuts, false), { kind: 'shell' });
});

test('other keys go to the shell', () => {
  assert.deepEqual(core.routeKey(key(82, { ctrl: true }), F5, false), { kind: 'shell' });
  assert.deepEqual(core.routeKey(key(66, { alt: true }), F5, false), { kind: 'shell' });
});

test('a chord with the wrong modifiers does not match', () => {
  assert.deepEqual(core.routeKey(key(116, { shift: true }), F5, false), { kind: 'shell' });
});

test('only keydown is routed; a keyup or keypress of a bound key goes to xterm untouched', () => {
  assert.deepEqual(core.routeEvent(key(116, {}, { type: 'keyup' }), F5, false), { kind: 'shell' });
  assert.deepEqual(core.routeEvent(key(116, {}, { type: 'keypress' }), F5, false), { kind: 'shell' });
  assert.deepEqual(core.routeEvent(key(116), F5, false), { kind: 'app', command: 'run' });
});

test('a handled keydown leaves no state: a later keypress of the same key is not swallowed', () => {
  assert.deepEqual(core.routeEvent(key(74, { ctrl: true }), [{ keyCode: 74, ctrl: true, shift: false, alt: false, command: 'toggle' }], false), { kind: 'app', command: 'toggle' });
  // focus left before the keyup; the next plain "j" (keydown, then keypress) must reach the shell
  assert.deepEqual(core.routeEvent(key(74), [], false), { kind: 'shell' });
  assert.deepEqual(core.routeEvent(key(74, {}, { type: 'keypress' }), [], false), { kind: 'shell' });
});

// Flow control: the page acknowledges what xterm has parsed, per terminal, in batches.
function acker(batch = 100) {
  const acks = [];
  const counter = core.createAckCounter((id, chars) => acks.push({ id, chars }), batch);
  return { acks, counter };
}

test('a short write is acknowledged as soon as xterm has parsed it', () => {
  const { acks, counter } = acker();
  counter.written('t1');
  assert.deepEqual(acks, []);
  counter.parsed('t1', 3);
  assert.deepEqual(acks, [{ id: 't1', chars: 3 }]);
});

test('while more writes wait, acks come in batches', () => {
  const { acks, counter } = acker(100);
  for (let i = 0; i < 5; i++) counter.written('t1');
  counter.parsed('t1', 60);
  assert.deepEqual(acks, []);
  counter.parsed('t1', 60);
  assert.deepEqual(acks, [{ id: 't1', chars: 120 }]);
  counter.parsed('t1', 30);
  counter.parsed('t1', 30);
  assert.equal(acks.length, 1);
  counter.parsed('t1', 5);           // the last one: nothing left to parse, so whatever is counted goes now
  assert.deepEqual(acks, [{ id: 't1', chars: 120 }, { id: 't1', chars: 65 }]);
});

test('each terminal counts on its own', () => {
  const { acks, counter } = acker(100);
  counter.written('t1');
  counter.written('t1');
  counter.written('t2');
  counter.parsed('t1', 10);
  counter.parsed('t2', 7);
  assert.deepEqual(acks, [{ id: 't2', chars: 7 }]);
  counter.parsed('t1', 10);
  assert.deepEqual(acks, [{ id: 't2', chars: 7 }, { id: 't1', chars: 20 }]);
});

test('a closed terminal acknowledges nothing more', () => {
  const { acks, counter } = acker();
  counter.written('t1');
  counter.forget('t1');
  counter.parsed('t1', 50);
  assert.deepEqual(acks, []);
});
