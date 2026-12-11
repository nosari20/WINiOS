'use strict';
// Pure, DOM-free logic for the device screen page. Works as a classic <script>
// (globalThis.ScreenCore) and under Node require (module.exports).
(function () {
  const MAX_MESSAGE = 16 * 1024 * 1024;

  // Stream messages: [u32 big-endian len][type byte][payload]; len counts type + payload.
  function createFrameParser(onMessage) {
    let buf = new Uint8Array(0);
    return {
      push(chunk) {
        const joined = new Uint8Array(buf.length + chunk.length);
        joined.set(buf);
        joined.set(chunk, buf.length);
        buf = joined;
        while (buf.length >= 4) {
          const len = new DataView(buf.buffer, buf.byteOffset, 4).getUint32(0, false);
          if (len === 0) throw new Error('stream message has no type byte');
          if (len > MAX_MESSAGE) throw new Error('stream message too large: ' + len);
          if (buf.length < 4 + len) break;
          onMessage({ type: buf[4], payload: buf.slice(5, 4 + len) });
          buf = buf.slice(4 + len);
        }
      },
    };
  }

  function decoderConfig(codecJson) {
    const bin = atob(codecJson.description);
    const description = new Uint8Array(bin.length);
    for (let i = 0; i < bin.length; i++) description[i] = bin.charCodeAt(i);
    return {
      codec: codecJson.codec,
      description,
      codedWidth: codecJson.display.width,
      codedHeight: codecJson.display.height,
      hardwareAcceleration: 'prefer-hardware',
    };
  }

  // The decoder reports padded/placeholder sizes; the real picture is the display size.
  function contentRect(frame, display) {
    return {
      x: 0, y: 0,
      width: Math.min(display.width, frame.codedWidth),
      height: Math.min(display.height, frame.codedHeight),
    };
  }

  function quarterTurn(rotation) {
    return Math.abs(rotation) === 90 || Math.abs(rotation) === 270;
  }

  function uprightSize(width, height, rotation) {
    return quarterTurn(rotation) ? { width: height, height: width } : { width, height };
  }

  // Rotation is degrees clockwise that turn the native frame upright; this maps an
  // upright point back to native portrait (r=-90: (fx, fy) -> (1 - fy, fx)).
  function toNative(fx, fy, rotation) {
    fx = Math.min(1, Math.max(0, fx));
    fy = Math.min(1, Math.max(0, fy));
    const r = ((rotation % 360) + 360) % 360;
    let x = fx, y = fy;
    if (r === 270) { x = 1 - fy; y = fx; }
    else if (r === 90) { x = fy; y = 1 - fx; }
    else if (r === 180) { x = 1 - fx; y = 1 - fy; }
    return { x: Math.round(x * 65535), y: Math.round(y * 65535) };
  }

  // HID keyboard usages by physical key (event.code). Ctrl is Command, Alt is Option.
  const USAGE = {
    Enter: 0x28, Escape: 0x29, Backspace: 0x2A, Tab: 0x2B, Space: 0x2C,
    Minus: 0x2D, Equal: 0x2E, BracketLeft: 0x2F, BracketRight: 0x30, Backslash: 0x31,
    Semicolon: 0x33, Quote: 0x34, Backquote: 0x35, Comma: 0x36, Period: 0x37, Slash: 0x38,
    CapsLock: 0x39, Home: 0x4A, PageUp: 0x4B, Delete: 0x4C, End: 0x4D, PageDown: 0x4E,
    ArrowRight: 0x4F, ArrowLeft: 0x50, ArrowDown: 0x51, ArrowUp: 0x52, IntlBackslash: 0x64,
    ControlLeft: 0xE3, ControlRight: 0xE7, AltLeft: 0xE2, AltRight: 0xE6,
    ShiftLeft: 0xE1, ShiftRight: 0xE5,
  };
  for (let i = 0; i < 26; i++) USAGE['Key' + String.fromCharCode(65 + i)] = 0x04 + i;
  for (let i = 1; i <= 9; i++) USAGE['Digit' + i] = 0x1D + i;
  USAGE.Digit0 = 0x27;
  for (let i = 1; i <= 12; i++) USAGE['F' + i] = 0x39 + i;

  function createKeys() {
    let held = []; // codes in press order
    function usages() {
      // AltGr arrives as ControlLeft then AltRight: send Option alone.
      const altGr = held.includes('AltRight');
      return held.filter(c => !(altGr && c === 'ControlLeft')).map(c => USAGE[c]);
    }
    return {
      down(code) {
        if (!(code in USAGE) || held.includes(code)) return null;
        held.push(code);
        return usages();
      },
      up(code) {
        if (!held.includes(code)) return null;
        held = held.filter(c => c !== code);
        return usages();
      },
      clear() {
        if (held.length === 0) return null;
        held = [];
        return [];
      },
    };
  }

  // A JSON POST. keepalive lets it outlive the page: every release sent while leaving uses it.
  function postInit(body, keepalive) {
    return {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
      keepalive: keepalive === true,
    };
  }

  // One epoch per lane (key, touch): a letGo that releases a lane invalidates what was queued on that lane
  // before it, and only that lane. A touch release queued behind an in-flight move is owed until it is sent.
  function createLanes() {
    const epochs = { key: 0, touch: 0 };
    let owed = null;
    return {
      epoch(lane) { return epochs[lane]; },
      alive(lane, epoch) { return epochs[lane] === epoch; },
      owe(point) { owed = point; },
      settle(point) { if (owed === point) owed = null; },
      // Returns what to send at once: usages (key release, or null) and touch (the point to release, or null).
      letGo(usages, touching, point) {
        let touch = null;
        if (usages) epochs.key++;
        if (touching) touch = point;
        else if (owed) touch = owed;
        if (touch) { epochs.touch++; owed = null; }
        // clearMove: the move queued ahead of a release is dropped with the epoch, so its bookkeeping is reset too.
        return { usages: usages || null, touch, clearMove: touching || touch !== null };
      },
    };
  }

  const api = { createLanes, createFrameParser, decoderConfig, contentRect, uprightSize, toNative, createKeys, postInit };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else globalThis.ScreenCore = api;
})();
