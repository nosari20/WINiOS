'use strict';
// Pure, DOM-free key routing for the terminal page. Works as a classic <script>
// (globalThis.TerminalCore) and under Node require (module.exports).
(function () {
  const KEY_C = 67;
  const KEY_V = 86;

  // shortcuts: [{keyCode, ctrl, shift, alt, command}] from the host: only the keys that stay with the app.
  // Everything else belongs to the shell, AltGr (Ctrl+Alt) characters included.
  function routeKey(event, shortcuts, hasSelection) {
    const ctrl = !!event.ctrlKey;
    const shift = !!event.shiftKey;
    const alt = !!event.altKey;
    if (ctrl && alt) return { kind: 'shell' };
    const bound = (shortcuts || []).find(
      (k) => event.keyCode === k.keyCode && ctrl === !!k.ctrl && shift === !!k.shift && alt === !!k.alt);
    if (bound) return { kind: 'app', command: bound.command };
    if (ctrl && !alt && event.keyCode === KEY_C) {
      if (shift) return { kind: 'copy' };
      return hasSelection ? { kind: 'copy' } : { kind: 'shell' };
    }
    if (ctrl && !alt && event.keyCode === KEY_V) return { kind: 'paste' };
    return { kind: 'shell' };
  }

  // What xterm's custom key handler asks for every key event. Only keydown is routed; keyup and keypress always
  // go to xterm. No state is kept between events: the page cancels a handled keydown with preventDefault(), so the
  // browser sends no keypress for it, and a keyup that never arrives (focus left the page) can't swallow a later key.
  function routeEvent(event, shortcuts, hasSelection) {
    if (event.type !== 'keydown') return { kind: 'shell' };
    return routeKey(event, shortcuts, hasSelection);
  }

  const api = { routeKey, routeEvent };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else globalThis.TerminalCore = api;
})();
