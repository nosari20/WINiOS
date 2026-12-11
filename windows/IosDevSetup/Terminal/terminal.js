'use strict';
// The terminal page: one xterm.js instance per shell tab, only the shown one visible. Talks to the app through
// the WebView2 bridge (see TerminalProtocol.cs for the messages).
(function () {
  // Plain objects, like the editor page: the host reads WebMessageAsJson, where a JSON.stringify'd message would
  // arrive as a JSON string and be ignored.
  const webview = window.chrome && window.chrome.webview;
  const post = (message) => { if (webview) webview.postMessage(message); };

  const THEMES = {
    dark: {
      background: '#1E1E1E', foreground: '#D4D4D4', cursor: '#AEAFAD', cursorAccent: '#1E1E1E',
      selectionBackground: '#264F78',
      black: '#000000', red: '#CD3131', green: '#0DBC79', yellow: '#E5E510', blue: '#2472C8', magenta: '#BC3FBC', cyan: '#11A8CD', white: '#E5E5E5',
      brightBlack: '#666666', brightRed: '#F14C4C', brightGreen: '#23D18B', brightYellow: '#F5F543', brightBlue: '#3B8EEA', brightMagenta: '#D670D6', brightCyan: '#29B8DB', brightWhite: '#FFFFFF',
    },
    light: {
      background: '#FFFFFF', foreground: '#000000', cursor: '#000000', cursorAccent: '#FFFFFF',
      selectionBackground: '#ADD6FF',
      black: '#000000', red: '#CD3131', green: '#00800B', yellow: '#795E00', blue: '#0451A5', magenta: '#BC05BC', cyan: '#0598BC', white: '#555555',
      brightBlack: '#666666', brightRed: '#CD3131', brightGreen: '#14800B', brightYellow: '#B5890A', brightBlue: '#0451A5', brightMagenta: '#BC05BC', brightCyan: '#0598BC', brightWhite: '#A5A5A5',
    },
  };

  const FONT_FAMILY = "'Cascadia Mono', Consolas, monospace";
  const ACK_BATCH = 65536; // chars parsed before the page acknowledges them to the host (sooner when idle)
  const host = document.getElementById('terminals');
  const menu = document.getElementById('menu');
  const terms = new Map(); // id -> { term, fit, el, cols, rows }
  let theme = 'dark';
  let fontSize = 14;
  let shortcuts = [];
  let shownId = null;
  const acks = TerminalCore.createAckCounter((id, chars) => post({ t: 'ack', id, chars }), ACK_BATCH);

  function applyTheme(name) {
    theme = name === 'light' ? 'light' : 'dark';
    document.body.className = theme;
    for (const t of terms.values()) t.term.options.theme = THEMES[theme];
  }

  function reportSize(id, t) {
    if (t.term.cols !== t.cols || t.term.rows !== t.rows) {
      t.cols = t.term.cols;
      t.rows = t.term.rows;
      post({ t: 'size', id, cols: t.cols, rows: t.rows });
    }
  }

  function fitShown() {
    const t = terms.get(shownId);
    if (!t) return;
    if (!host.clientWidth || !host.clientHeight) return; // collapsed panel: fitting would post 2x1
    try { t.fit.fit(); } catch (e) { return; }
    reportSize(shownId, t);
  }

  function copySelection(t) {
    const text = t.term.getSelection();
    if (!text) return false;
    post({ t: 'copy', text });
    return true;
  }

  function openTerminal(id) {
    if (terms.has(id)) return;
    const el = document.createElement('div');
    el.className = 'term';
    host.appendChild(el);
    const term = new Terminal({
      scrollback: 10000, fontFamily: FONT_FAMILY, fontSize, theme: THEMES[theme],
      cursorBlink: true, allowProposedApi: true,
    });
    const fit = new FitAddon.FitAddon();
    term.loadAddon(fit);
    term.open(el);
    const t = { term, fit, el, cols: 0, rows: 0 };
    term.attachCustomKeyEventHandler((e) => {
      const route = TerminalCore.routeEvent(e, shortcuts, term.hasSelection());
      switch (route.kind) {
        case 'app':
          post({ t: 'cmd', command: route.command });
          break;
        case 'copy':
          copySelection(t);
          if (!e.shiftKey) term.clearSelection();
          break;
        case 'paste':
          post({ t: 'pasteRequest', id });
          break;
        default:
          return true;
      }
      e.preventDefault();
      return false;
    });
    term.onData((data) => post({ t: 'in', id, data }));
    el.addEventListener('contextmenu', (e) => {
      e.preventDefault();
      showMenu(e.clientX, e.clientY, t, id);
    });
    terms.set(id, t);
  }

  function showTerminal(id) {
    const t = terms.get(id);
    if (!t) return;
    shownId = id;
    for (const [other, o] of terms) o.el.classList.toggle('shown', other === id);
    fitShown();
    t.term.focus();
  }

  // Output from the host. Acknowledged once xterm has parsed it (flow control: the host holds the rest back until
  // then); output for a terminal the page doesn't have, or that xterm refused, is acknowledged at once.
  function writeOutput(id, data) {
    if (typeof data !== 'string' || !data) return;
    const t = terms.get(id);
    if (!t) { post({ t: 'ack', id, chars: data.length }); return; }
    acks.written(id);
    try { t.term.write(data, () => acks.parsed(id, data.length)); }
    catch (e) { acks.parsed(id, data.length); }
  }

  function closeTerminal(id) {
    const t = terms.get(id);
    if (!t) return;
    acks.forget(id);
    t.term.dispose();
    t.el.remove();
    terms.delete(id);
    if (shownId === id) shownId = null;
  }

  // The page's own right-click menu (WebView2's default menus are off).
  let menuTarget = null;
  function showMenu(x, y, t, id) {
    menuTarget = { t, id };
    document.getElementById('menuCopy').disabled = !t.term.hasSelection();
    menu.hidden = false;
    menu.style.left = Math.max(0, Math.min(x, window.innerWidth - menu.offsetWidth)) + 'px';
    menu.style.top = Math.max(0, Math.min(y, window.innerHeight - menu.offsetHeight)) + 'px';
  }
  function hideMenu() {
    menu.hidden = true;
    const target = menuTarget;
    menuTarget = null;
    return target;
  }
  document.getElementById('menuCopy').addEventListener('click', () => { const m = hideMenu(); if (m) { copySelection(m.t); m.t.term.focus(); } });
  document.getElementById('menuPaste').addEventListener('click', () => { const m = hideMenu(); if (m) { post({ t: 'pasteRequest', id: m.id }); m.t.term.focus(); } });
  document.getElementById('menuClear').addEventListener('click', () => { const m = hideMenu(); if (m) { m.t.term.clear(); m.t.term.focus(); } });
  document.addEventListener('mousedown', (e) => { if (!menu.hidden && !menu.contains(e.target)) hideMenu(); }, true);
  window.addEventListener('blur', hideMenu);
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape') hideMenu(); }, true);

  new ResizeObserver(fitShown).observe(host);

  window.chrome.webview.addEventListener('message', (event) => {
    let m = event.data;
    if (typeof m === 'string') { try { m = JSON.parse(m); } catch (e) { return; } }
    if (!m || typeof m !== 'object') return;
    switch (m.t) {
      case 'init':
        fontSize = m.fontSize || fontSize;
        shortcuts = Array.isArray(m.keys) ? m.keys : [];
        applyTheme(m.theme);
        for (const t of terms.values()) t.term.options.fontSize = fontSize;
        fitShown();
        break;
      case 'theme': applyTheme(m.theme); break;
      case 'open': openTerminal(m.id); break;
      case 'show': showTerminal(m.id); break;
      case 'out': writeOutput(m.id, m.data); break;
      case 'close': closeTerminal(m.id); break;
      case 'clear': { const t = terms.get(m.id); if (t) t.term.clear(); break; }
      case 'paste': { const t = terms.get(m.id); if (t) t.term.paste(m.text); break; }
      case 'focus': { const t = terms.get(shownId); if (t) t.term.focus(); break; }
    }
  });

  post({ t: 'ready' });
})();
