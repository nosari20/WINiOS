// The device screen page: shows the screen that pymobiledevice3's serve-web streams on this page's own origin, and
// sends the device touches and keys. It talks to the app only through WebView2 messages (ScreenProtocol.cs is the
// other half); the pure logic (stream parser, rotation, key table) is screen-core.js.
'use strict';

(function () {
  const host = window.chrome && window.chrome.webview;
  const post = (message) => { if (host) host.postMessage(message); };
  const core = window.ScreenCore;

  // /stream.bin message types.
  const KEY = 0, DELTA = 1, KEY_RESET = 2, CONFIG = 3, ROTATION = 4, ONLINE = 5;
  const RETRY_MS = 1000;
  const LABELS = {
    starting: 'Starting…',
    offline: 'Device offline',
    unsupported: "This PC can't decode the stream (HEVC)",
  };

  const canvas = document.getElementById('screen');
  const context = canvas.getContext('2d');
  const statusLine = document.getElementById('status');

  let auth = null;          // the Authorization header, from init: kept here only, never in a URL, the DOM or a log
  let shortcuts = [];       // the app's key chords: they run app commands instead of reaching the device
  let started = false;
  let shown = { kind: null, text: null };

  let config = null;        // decoder settings of the current stream
  let display = null;       // the panel's size in pixels, native orientation
  let rotation = 0;         // degrees clockwise that turn a native frame upright
  let decoder = null;       // null while waiting for a key frame
  let stamp = 0;
  let pending = null;       // the newest decoded frame, waiting for the next animation frame
  let drawAsked = false;
  let latest = null;        // the last frame drawn, kept for redraws and screenshots
  let live = false;         // a stream is being read
  let offline = false;      // the server said the device went silent

  const held = core.createKeys();
  const laneState = core.createLanes();
  const lanes = { touch: Promise.resolve(), key: Promise.resolve() };
  let pointer = null;       // the one pointer touching the device
  let point = null;         // its newest position on the panel (0..65535, native orientation)
  let moved = null;         // a newer position not sent yet
  let moveQueued = false;   // a send of `moved` waits in the touch lane
  let frameAsked = false;
  let keyboardOn = false;

  const json = (bytes) => JSON.parse(new TextDecoder().decode(bytes));
  const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

  // ---- Messages from the app

  if (host) host.addEventListener('message', (event) => handle(event.data));

  function handle(message) {
    if (!message || typeof message.type !== 'string') return;
    switch (message.type) {
      case 'init': init(message); break;
      case 'button':
        if (auth && typeof message.name === 'string') send('/button', { name: message.name, state: 'press' }).catch(() => {});
        break;
      case 'screenshot': screenshot(); break;
    }
  }

  // Nothing is asked of the server before init: it brings the password.
  function init(message) {
    if (typeof message.password !== 'string' || message.password === '') return;
    auth = 'Basic ' + base64(new TextEncoder().encode('screen:' + message.password));
    document.body.classList.toggle('light', message.theme === 'light');
    document.body.classList.toggle('dark', message.theme !== 'light');
    shortcuts = Array.isArray(message.keys) ? message.keys : [];
    if (!started) { started = true; run(); }
  }

  function setState(kind, text) {
    text = text || null;
    if (shown.kind === kind && shown.text === text) return;
    shown = { kind, text };
    statusLine.textContent = text || LABELS[kind] || '';
    statusLine.hidden = kind === 'playing';
    post(text ? { type: 'state', kind, text } : { type: 'state', kind });
  }

  // ---- Requests

  function request(path, options) {
    const all = Object.assign({ cache: 'no-store' }, options);
    all.headers = Object.assign({ Authorization: auth }, options && options.headers);
    return fetch(path, all);
  }

  // Sent while the page is hidden (about to be left), a request outlives the page, so a last release gets through.
  function send(path, body, keepalive) {
    return request(path, core.postInit(body, keepalive === true || document.visibilityState === 'hidden'));
  }

  // Touches and keys reach the server in the order they happened: each kind waits for its previous request.
  // A task queued before a letGo is dropped when its turn comes (the device already let go).
  function inLane(name, task) {
    const epoch = laneState.epoch(name);
    lanes[name] = lanes[name].then(() => (laneState.alive(name, epoch) ? task() : undefined)).catch(() => {});
  }

  function askKeyFrame() {
    if (auth) request('/pli', { method: 'POST' }).catch(() => {});
  }

  // ---- Starting and the stream

  // Codec, then stream. When the stream ends or fails: the whole sequence again, a second later.
  async function run() {
    setState('starting');
    for (;;) {
      try {
        const codec = await fetchCodec();
        const settings = settingsFor(codec);
        if (!(await canDecode(settings))) { setState('unsupported'); return; }
        await play(settings, codec.display);
        setState('offline');
      } catch (error) {
        setState('error', describe(error));
      }
      await sleep(RETRY_MS);
    }
  }

  // /codec answers 503 until the device streams, and nothing while the server starts: ask every second.
  async function fetchCodec() {
    for (;;) {
      let response = null;
      try { response = await request('/codec'); } catch (error) { /* not listening yet */ }
      if (response && response.ok) {
        const codec = await response.json().catch(() => null);
        if (usable(codec)) return codec;
      } else if (response && response.status !== 503) {
        throw new Error('The screen server answered ' + response.status);
      }
      await sleep(RETRY_MS);
    }
  }

  function usable(codec) {
    return !!codec && typeof codec.codec === 'string' && typeof codec.description === 'string' &&
      !!codec.display && codec.display.width > 0 && codec.display.height > 0;
  }

  // Latency first: the decoder hands each frame out at once instead of holding some back.
  function settingsFor(codec) {
    const settings = core.decoderConfig(Object.assign({}, codec, { codec: codec.codec.trim() }));
    settings.optimizeForLatency = true;
    return settings;
  }

  async function canDecode(settings) {
    if (typeof VideoDecoder === 'undefined') return false;
    const support = await VideoDecoder.isConfigSupported(settings);
    return support.supported === true;
  }

  function describe(error) {
    // fetch and stream reads fail with a TypeError when the connection is gone.
    if (error instanceof TypeError && /fetch|network/i.test(error.message)) return 'Lost the connection to the screen server';
    return String((error && error.message) || error).slice(0, 200);
  }

  // Returns when the stream ends; throws when it fails. Either way no frame of it is drawn afterwards, so nothing
  // can say "playing" over the state that follows.
  async function play(settings, panel) {
    config = settings;
    setDisplay(panel);
    offline = false;
    live = true;
    let reader = null;
    try {
      const response = await request('/stream.bin');
      if (!response.ok || !response.body) throw new Error('The stream answered ' + response.status);
      reader = response.body.getReader();
      const parser = core.createFrameParser(onMessage);
      for (;;) {
        const { value, done } = await reader.read();
        if (done) return;
        parser.push(value);
      }
    } finally {
      live = false;
      if (reader) reader.cancel().catch(() => {});
      closeDecoder();
      if (pending) pending.close();
      pending = null;
    }
  }

  function setDisplay(panel) {
    display = { width: panel.width, height: panel.height };
    if (typeof panel.rotation === 'number') rotation = panel.rotation;
  }

  // The parser hands a message again if this throws: it never does. A message that doesn't parse is skipped.
  function onMessage(message) {
    try {
      switch (message.type) {
        case KEY: decode(message.payload, true, false); break;
        case KEY_RESET: decode(message.payload, true, true); break;
        case DELTA: decode(message.payload, false, false); break;
        case CONFIG: reconfigure(json(message.payload)); break;
        case ROTATION: turn(json(message.payload).rotation); break;
        case ONLINE: setOnline(json(message.payload).online); break;
      }
    } catch (error) {
      // skipped
    }
  }

  // ---- Decoding and drawing

  // A key frame starts a decoder when there is none (at the start, after an error, after new settings), or a new one
  // when the server says the old one's references are stale. Without a decoder, delta frames wait for a key frame.
  function decode(data, key, reset) {
    try {
      if (key && (reset || !decoder)) openDecoder();
      if (!decoder) return;
      decoder.decode(new EncodedVideoChunk({ type: key ? 'key' : 'delta', timestamp: stamp++, data }));
    } catch (error) {
      decodeFailed();
    }
  }

  function openDecoder() {
    closeDecoder();
    const own = new VideoDecoder({
      output: show,
      error: () => { if (own === decoder) decodeFailed(); },
    });
    decoder = own;
    own.configure(config);
  }

  function closeDecoder() {
    if (decoder && decoder.state !== 'closed') decoder.close();
    decoder = null;
  }

  // The decoder can't go on: ask the device for a key frame, which starts a new one.
  function decodeFailed() {
    closeDecoder();
    askKeyFrame();
    if (shown.kind === 'starting') setState('error', "Can't decode the stream");
  }

  // The stream switched settings (another panel): the next key frame starts a decoder for them.
  function reconfigure(codec) {
    if (!usable(codec)) return;
    config = settingsFor(codec);
    setDisplay(codec.display);
    closeDecoder();
  }

  function turn(degrees) {
    if (typeof degrees !== 'number' || degrees === rotation) return;
    rotation = degrees;
    if (latest) paint(context, latest);
  }

  // Back online: "playing" once a frame arrives, so ask for one (an unchanged screen sends none).
  function setOnline(online) {
    if (online === false) {
      offline = true;
      setState('offline');
    } else if (online === true && offline) {
      offline = false;
      askKeyFrame();
    }
  }

  // Decoded frames wait in a one-frame slot and are drawn in step with the display: drawing straight from the decoder
  // races the compositor (tear bands during fast swipes). While drawing pauses (window minimized), only the newest
  // frame is kept.
  function show(frame) {
    if (pending) pending.close();
    pending = frame;
    if (!drawAsked) {
      drawAsked = true;
      requestAnimationFrame(drawPending);
    }
  }

  function drawPending() {
    drawAsked = false;
    const frame = pending;
    pending = null;
    if (!frame) return;
    try {
      paint(context, frame);
    } catch (error) {
      frame.close();   // a frame that can't be drawn is skipped
      return;
    }
    if (latest) latest.close();
    latest = frame;
    if (live && !offline) setState('playing');
  }

  // Upright, and cut to the panel's own pixels (the decoder pads them).
  function paint(target, frame) {
    const size = core.uprightSize(display.width, display.height, rotation);
    const surface = target.canvas;
    if (surface.width !== size.width || surface.height !== size.height) {
      surface.width = size.width;
      surface.height = size.height;
    }
    const cut = core.contentRect(frame, display);
    target.setTransform(1, 0, 0, 1, size.width / 2, size.height / 2);
    target.rotate(rotation * Math.PI / 180);
    target.drawImage(frame, cut.x, cut.y, cut.width, cut.height,
      -display.width / 2, -display.height / 2, display.width, display.height);
    target.setTransform(1, 0, 0, 1, 0, 0);
  }

  async function screenshot() {
    if (!latest || !display) { setState('error', 'No picture yet'); return; }
    try {
      const size = core.uprightSize(display.width, display.height, rotation);
      const surface = new OffscreenCanvas(size.width, size.height);
      paint(surface.getContext('2d'), latest);
      const blob = await surface.convertToBlob({ type: 'image/png' });
      post({ type: 'shot', png: base64(new Uint8Array(await blob.arrayBuffer())) });
    } catch (error) {
      setState('error', "Couldn't take the screenshot");
    }
  }

  // Slices of a multiple of 3 bytes encode on their own, so their base64 joins up; no huge argument lists.
  function base64(bytes) {
    const parts = [];
    for (let i = 0; i < bytes.length; i += 0x3000) {
      parts.push(btoa(String.fromCharCode.apply(null, bytes.subarray(i, i + 0x3000))));
    }
    return parts.join('');
  }

  // ---- Touch: one finger

  // Where a pointer is across the drawn picture: fractions, 0..1 inside it and beyond that outside; null without a
  // picture. The picture is letterboxed inside the canvas element (object-fit: contain), so this measures across the
  // drawn box, not the element.
  function across(event) {
    if (!latest) return null;
    const box = canvas.getBoundingClientRect();
    const scale = Math.min(box.width / canvas.width, box.height / canvas.height);
    const width = canvas.width * scale, height = canvas.height * scale;
    const fx = (event.clientX - box.left - (box.width - width) / 2) / width;
    const fy = (event.clientY - box.top - (box.height - height) / 2) / height;
    return Number.isFinite(fx) && Number.isFinite(fy) ? { fx, fy } : null;
  }

  const inside = (f) => f.fx >= 0 && f.fx <= 1 && f.fy >= 0 && f.fy <= 1;

  // On the panel (native orientation, 0..65535); toNative holds a point outside the picture at its edge.
  const panelPoint = (f) => core.toNative(f.fx, f.fy, rotation);

  function postTouch(type, p) {
    return send('/touch', { type, x: p.x, y: p.y });
  }

  // A touch starts only on the picture; once started, it follows the pointer anywhere (held at the picture's edge).
  canvas.addEventListener('pointerdown', (event) => {
    if (event.button !== 0 || pointer !== null) return;
    canvas.focus({ preventScroll: true });
    const f = auth && across(event);
    if (!f || !inside(f)) return;
    event.preventDefault();
    try { canvas.setPointerCapture(event.pointerId); } catch (error) { /* the drag stops at the canvas edge */ }
    const p = panelPoint(f);
    pointer = event.pointerId;
    point = p;
    inLane('touch', () => postTouch('contact', p));
  });

  canvas.addEventListener('pointermove', (event) => {
    if (event.pointerId !== pointer || !follow(event)) return;
    if (!frameAsked) {
      frameAsked = true;
      requestAnimationFrame(() => { frameAsked = false; queueMove(); });
    }
  });

  // Takes the pointer's new position as the next move; false when there is none (or it didn't change on the panel).
  function follow(event) {
    const f = across(event);
    if (!f) return false;
    const p = panelPoint(f);
    if (p.x === point.x && p.y === point.y) return false;
    point = moved = p;
    return true;
  }

  // At most one move waits to be sent, and it carries the newest position when its turn comes.
  function queueMove() {
    if (!moved || moveQueued) return;
    moveQueued = true;
    inLane('touch', () => {
      moveQueued = false;
      const p = moved;
      moved = null;
      return p ? postTouch('contact', p) : undefined;
    });
  }

  function endTouch(event) {
    if (pointer === null || (event && event.pointerId !== pointer)) return;
    pointer = null;
    queueMove();
    const p = point;
    laneState.owe(p);
    inLane('touch', () => { laneState.settle(p); return postTouch('release', p); });
  }

  // Released where the pointer is let go, which may be outside the picture (held at its edge).
  canvas.addEventListener('pointerup', (event) => {
    if (event.pointerId === pointer) follow(event);
    endTouch(event);
  });
  canvas.addEventListener('pointercancel', endTouch);
  canvas.addEventListener('lostpointercapture', endTouch);

  // ---- Keys: by physical key, while the picture has the focus; the app's shortcuts go to the app

  canvas.addEventListener('keydown', (event) => {
    event.preventDefault();
    const chord = shortcutFor(event);
    if (chord) {
      // The page may be left by this command: the device lets go of every held key before the app hears of it.
      letGo();
      post({ type: 'key', command: chord.command });
    } else sendKeys(held.down(event.code));
  });

  canvas.addEventListener('keyup', (event) => {
    event.preventDefault();
    sendKeys(held.up(event.code));
  });

  // As the editor matches them: Windows virtual key and modifiers. AltGr (Ctrl+Alt to the page) types characters.
  function shortcutFor(event) {
    if (event.getModifierState && event.getModifierState('AltGraph')) return null;
    return shortcuts.find((k) => event.keyCode === k.keyCode &&
      event.ctrlKey === k.ctrl && event.shiftKey === k.shift && event.altKey === k.alt) || null;
  }

  function sendKeys(usages) {
    if (usages && auth) inLane('key', () => send('/key', { usages }));
  }

  function setKeyboard(on) {
    if (on === keyboardOn) return;
    keyboardOn = on;
    post({ type: 'keyboard', on });
  }

  // Focus gone, or the page hidden or left: the device lets go of every key and the finger.
  // The releases go out at once, with keepalive, never behind the lanes (a queued request may never start).
  function letGo() {
    const touching = pointer !== null;
    const plan = laneState.letGo(held.clear(), touching, point);
    if (plan.usages && auth) send('/key', { usages: plan.usages }, true).catch(() => {});
    if (touching) pointer = null;
    if (plan.clearMove) {
      moved = null;
      moveQueued = false;
    }
    if (plan.touch && auth) postTouchNow('release', plan.touch);
  }

  function postTouchNow(type, p) {
    return send('/touch', { type, x: p.x, y: p.y }, true).catch(() => {});
  }

  // The view itself losing the focus (a click elsewhere in the app) counts as the picture losing it.
  canvas.addEventListener('focus', () => setKeyboard(true));
  canvas.addEventListener('blur', () => { letGo(); setKeyboard(false); });
  window.addEventListener('focus', () => setKeyboard(document.activeElement === canvas));
  window.addEventListener('blur', () => { letGo(); setKeyboard(false); });
  document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'hidden') letGo(); });
  window.addEventListener('pagehide', letGo);

  post({ type: 'ready' });
})();
