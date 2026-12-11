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
