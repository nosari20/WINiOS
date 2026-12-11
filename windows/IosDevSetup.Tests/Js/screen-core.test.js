'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const core = require('../../IosDevSetup/Screen/screen-core.js');

function message(type, payload) {
  const out = new Uint8Array(5 + payload.length);
  new DataView(out.buffer).setUint32(0, 1 + payload.length, false);
  out[4] = type;
  out.set(payload, 5);
  return out;
}

function parseAll(bytes, chunk) {
  const got = [];
  const parser = core.createFrameParser(m => got.push({ type: m.type, payload: Array.from(m.payload) }));
  for (let i = 0; i < bytes.length; i += chunk) parser.push(bytes.slice(i, i + chunk));
  return got;
}

test('parser handles messages split anywhere', () => {
  const parts = [message(0, [1, 2, 3]), message(4, []), message(5, [9, 8, 7, 6, 5])];
  const all = new Uint8Array(parts.reduce((n, p) => n + p.length, 0));
  let o = 0;
  for (const p of parts) { all.set(p, o); o += p.length; }
  const want = [
    { type: 0, payload: [1, 2, 3] },
    { type: 4, payload: [] },
    { type: 5, payload: [9, 8, 7, 6, 5] },
  ];
  assert.deepEqual(parseAll(all, all.length), want);
  assert.deepEqual(parseAll(all, 1), want);
  assert.deepEqual(parseAll(all, 7), want);
});

test('parser rejects absurd lengths', () => {
  const parser = core.createFrameParser(() => {});
  assert.throws(() => parser.push(new Uint8Array([0x7f, 0xff, 0xff, 0xff, 0])));
});

test('decoderConfig takes the display size', () => {
  const c = core.decoderConfig({
    codec: 'hev1.1.6.L150.B0', description: 'AAEC',
    display: { width: 1640, height: 2360, rotation: -90 },
  });
  assert.equal(c.codec, 'hev1.1.6.L150.B0');
  assert.equal(c.codedWidth, 1640);
  assert.equal(c.codedHeight, 2360);
  assert.equal(c.hardwareAcceleration, 'prefer-hardware');
  assert.deepEqual(Array.from(c.description), [0, 1, 2]);
});

test('contentRect undoes the 1280x720 placeholder', () => {
  const r = core.contentRect({ codedWidth: 1648, codedHeight: 2384 }, { width: 1640, height: 2360 });
  assert.deepEqual(r, { x: 0, y: 0, width: 1640, height: 2360 });
});

test('uprightSize swaps for quarter turns', () => {
  assert.deepEqual(core.uprightSize(1640, 2360, -90), { width: 2360, height: 1640 });
  assert.deepEqual(core.uprightSize(1640, 2360, 90), { width: 2360, height: 1640 });
  assert.deepEqual(core.uprightSize(1640, 2360, 180), { width: 1640, height: 2360 });
});

test('toNative follows the rotation', () => {
  assert.deepEqual(core.toNative(0.501, 0.566, -90), { x: 28442, y: 32833 });
  assert.deepEqual(core.toNative(0.25, 0.5, 0), { x: 16384, y: 32768 });
  assert.deepEqual(core.toNative(0.25, 0.5, 90), { x: 32768, y: 49151 });
  assert.deepEqual(core.toNative(0.25, 0.5, 180), { x: 49151, y: 32768 });
  assert.deepEqual(core.toNative(1.2, -0.1, 0), { x: 65535, y: 0 });
});

test('ctrl is command and alt is option', () => {
  const k = core.createKeys();
  assert.deepEqual(k.down('ControlLeft'), [0xE3]);
  assert.deepEqual(k.down('KeyC'), [0xE3, 0x06]);
  assert.deepEqual(k.up('KeyC'), [0xE3]);
  assert.deepEqual(k.up('ControlLeft'), []);
  assert.deepEqual(k.down('AltLeft'), [0xE2]);
  assert.deepEqual(k.up('AltLeft'), []);
  assert.deepEqual(k.down('ControlRight'), [0xE7]);
});

test('altgr is option alone', () => {
  const k = core.createKeys();
  assert.deepEqual(k.down('ControlLeft'), [0xE3]);
  assert.deepEqual(k.down('AltRight'), [0xE6]);
  assert.deepEqual(k.down('Digit0'), [0xE6, 0x27]);
  assert.deepEqual(k.up('AltRight'), [0xE3, 0x27]);
});

test('clear releases everything', () => {
  const k = core.createKeys();
  k.down('ShiftLeft');
  k.down('KeyA');
  assert.deepEqual(k.clear(), []);
  assert.equal(k.clear(), null);
});

test('unknown keys change nothing', () => {
  const k = core.createKeys();
  assert.equal(k.down('MetaLeft'), null);
  assert.equal(k.down('Fn'), null);
  assert.equal(k.up('KeyA'), null);
  k.down('KeyA');
  assert.equal(k.down('KeyA'), null);
});

test('an app shortcut after held modifiers still has them to release', () => {
  const k = core.createKeys();
  assert.deepEqual(k.down('ControlLeft'), [0xE3]);
  assert.deepEqual(k.down('ShiftLeft'), [0xE3, 0xE1]);
  // KeyD completes an app shortcut: the page lets go of everything before telling the app.
  assert.deepEqual(k.clear(), []);
  assert.equal(k.clear(), null);
  assert.equal(k.up('ControlLeft'), null);
});

test('a release is posted with keepalive, a normal post is not', () => {
  const release = core.postInit({ usages: [] }, true);
  assert.equal(release.method, 'POST');
  assert.equal(release.keepalive, true);
  assert.equal(release.headers['Content-Type'], 'application/json');
  assert.equal(release.body, '{"usages":[]}');
  assert.equal(core.postInit({ a: 1 }, false).keepalive, false);
});

test('a queued touch release survives a key letGo', () => {
  const r = core.createLanes();
  const p = { x: 5, y: 6 };
  r.owe(p);
  const epoch = r.epoch('touch');
  const plan = r.letGo([], false, null);
  // The queued release dies with its epoch (the owed release was sent at once), so the plan must carry it.
  assert.equal(r.alive('touch', epoch), false);
  assert.deepEqual(plan.touch, p);
});

test('letGo with an owed touch release sends it at once', () => {
  const r = core.createLanes();
  const p = { x: 5, y: 6 };
  r.owe(p);
  const epoch = r.epoch('touch');
  const plan = r.letGo(null, false, null);
  assert.deepEqual(plan.touch, p);
  assert.equal(r.alive('touch', epoch), false);
  assert.equal(r.letGo(null, false, null).touch, null);
});

test('a key letGo leaves the touch lane alone', () => {
  const r = core.createLanes();
  const keyEpoch = r.epoch('key');
  const touchEpoch = r.epoch('touch');
  const plan = r.letGo([], false, null);
  assert.deepEqual(plan.usages, []);
  assert.equal(r.alive('key', keyEpoch), false);
  assert.equal(r.alive('touch', touchEpoch), true);
});

test('a held touch is released at its point, and a settled release is no longer owed', () => {
  const r = core.createLanes();
  const p = { x: 1, y: 2 };
  assert.deepEqual(r.letGo(null, true, p).touch, p);
  r.owe(p);
  r.settle(p);
  assert.equal(r.letGo(null, false, null).touch, null);
});

test('an owed release also clears the pending move', () => {
  const r = core.createLanes();
  r.owe({ x: 1, y: 2 });
  assert.equal(r.letGo(null, false, null).clearMove, true);
  // Nothing owed, no finger down: a key letGo leaves the pending move alone.
  assert.equal(r.letGo([], false, null).clearMove, false);
  assert.equal(r.letGo(null, true, { x: 3, y: 4 }).clearMove, true);
});

test('settling an older release keeps the newer one owed', () => {
  const r = core.createLanes();
  const p1 = { x: 1, y: 1 };
  const p2 = { x: 2, y: 2 };
  r.owe(p1);
  r.owe(p2);
  r.settle(p1);
  assert.equal(r.letGo(null, false, null).touch, p2);
});
