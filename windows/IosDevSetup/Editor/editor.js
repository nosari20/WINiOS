// The built-in editor page: one Monaco editor, one model per open tab. It talks to the app only through
// WebView2 messages (EditorProtocol.cs is the other half): file text arrives in messages and leaves in them.
'use strict';

(function () {
  const host = window.chrome && window.chrome.webview;
  const post = (message) => { if (host) host.postMessage(message); };

  const DEFAULT_FONT_SIZE = 14, MIN_FONT_SIZE = 8, MAX_FONT_SIZE = 32;
  const tabs = new Map();  // id -> { model, savedVersion, pendingVersion, dirty, readOnly, view }
  let editor = null, currentId = null, keys = [], fontSize = DEFAULT_FONT_SIZE, theme = 'vs';
  let compare = null;      // { id, diffEditor, diskModel }
  let cursorTimer = 0;
  const queue = [];

  // Messages can arrive before Monaco has loaded: keep them until it has.
  if (host) host.addEventListener('message', (event) => {
    if (editor) handle(event.data); else queue.push(event.data);
  });

  require.config({ paths: { vs: 'monaco/vs' } });
  require(['vs/editor/editor.main'], () => {
    editor = monaco.editor.create(document.getElementById('editor'), {
      model: null,
      automaticLayout: true,
      minimap: { enabled: false },
      links: false,
      accessibilitySupport: 'auto',
      fontFamily: "'Cascadia Mono', Consolas, monospace",
      fontSize: fontSize,
      scrollBeyondLastLine: false,
      renderWhitespace: 'selection',
      fixedOverflowWidgets: true,
    });
    editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.KeyS, () => save(currentId));
    editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.Equal, () => zoom(fontSize + 1));
    editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.NumpadAdd, () => zoom(fontSize + 1));
    editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.Minus, () => zoom(fontSize - 1));
    editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.NumpadSubtract, () => zoom(fontSize - 1));
    editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.Digit0, () => zoom(DEFAULT_FONT_SIZE));
    editor.onDidChangeCursorPosition(() => {
      clearTimeout(cursorTimer);
      cursorTimer = setTimeout(() => {
        const position = editor.getPosition();
        if (currentId !== null && position) post({ type: 'cursor', id: currentId, line: position.lineNumber, column: position.column });
      }, 150);
    });
    while (queue.length) handle(queue.shift());
  });

  // Ctrl+wheel changes the font size (the page's own zoom is off).
  document.addEventListener('wheel', (event) => {
    if (!event.ctrlKey) return;
    event.preventDefault();
    zoom(fontSize + (event.deltaY < 0 ? 1 : -1));
  }, { passive: false, capture: true });

  // App shortcuts work while the editor has the focus: they go to the app instead of Monaco. They match the
  // Windows virtual key (keyCode on Windows), like the app's own accelerators, on every keyboard layout.
  window.addEventListener('keydown', (event) => {
    // AltGr reaches the page as Ctrl+Alt: it types characters ({, [, @ on many layouts), never a shortcut.
    if (event.getModifierState && event.getModifierState('AltGraph')) return;
    const match = keys.find((k) => event.keyCode === k.keyCode &&
      event.ctrlKey === k.ctrl && event.shiftKey === k.shift && event.altKey === k.alt);
    if (!match) return;
    event.preventDefault();
    event.stopPropagation();
    post({ type: 'key', command: match.command });
  }, true);

  document.getElementById('compareClose').addEventListener('click', closeCompare);

  function handle(message) {
    if (!message || typeof message.type !== 'string') return;
    switch (message.type) {
      case 'init':
        theme = message.theme;
        monaco.editor.setTheme(theme);
        document.body.classList.toggle('dark', theme === 'vs-dark');
        keys = Array.isArray(message.keys) ? message.keys : [];
        setFontSize(message.fontSize);
        post({ type: 'ready' });
        break;
      case 'open': open(message); break;
      case 'show': show(message.id, message.line, message.column); break;
      case 'close': close(message.id); break;
      case 'reload': reload(message.id, message.text, message.force === true); break;
      case 'saved': saved(message.id); break;
      case 'markers': markers(message.id, message.markers); break;
      case 'theme':
        theme = message.theme;
        monaco.editor.setTheme(theme);
        document.body.classList.toggle('dark', theme === 'vs-dark');
        break;
      case 'fontSize': setFontSize(message.size); break;
      case 'keys': keys = Array.isArray(message.keys) ? message.keys : []; break;
      case 'focus':
        if (compare) compare.diffEditor.getModifiedEditor().focus();
        else if (editor) editor.focus();
        break;
      case 'compare': openCompare(message.id, message.diskText); break;
      case 'requestTexts': texts(message.requestId, message.ids); break;
    }
  }

  function open(message) {
    if (!tabs.has(message.id)) {
      const model = monaco.editor.createModel(message.text, message.language);
      model.setEOL(monaco.editor.EndOfLineSequence.LF);
      const tab = { model, savedVersion: model.getAlternativeVersionId(), pendingVersion: null, dirty: false, readOnly: !!message.readOnly, view: null, quiet: false };
      model.onDidChangeContent(() => { if (!tab.quiet) update(message.id, tab); });
      tabs.set(message.id, tab);
    }
    show(message.id, message.line, message.column);
  }

  function show(id, line, column) {
    const tab = tabs.get(id);
    if (!tab) return;
    if (currentId !== id) {
      const current = tabs.get(currentId);
      if (current) current.view = editor.saveViewState();
      editor.setModel(tab.model);
      editor.updateOptions({ readOnly: tab.readOnly });
      if (tab.view) editor.restoreViewState(tab.view);
      currentId = id;
    }
    if (line > 0) {
      const lineNumber = Math.min(line, tab.model.getLineCount());
      editor.setPosition({ lineNumber, column: Math.max(column, 1) });
      editor.revealLineInCenterIfOutsideViewport(lineNumber);
    }
    editor.focus();
  }

  function close(id) {
    const tab = tabs.get(id);
    if (!tab) return;
    if (compare && compare.id === id) closeCompare();
    if (currentId === id) {
      editor.setModel(null);
      currentId = null;
    }
    monaco.editor.setModelMarkers(tab.model, 'build', []);
    tab.model.dispose();
    tabs.delete(id);
  }

  // The file changed on disk: take the disk text, keeping undo. Unless forced, a tab with changes the app
  // hadn't heard of yet keeps them. Either way the app learns the outcome from 'changed'.
  function reload(id, text, force) {
    const tab = tabs.get(id);
    if (!tab) return;
    if (!force && tab.model.getAlternativeVersionId() !== tab.savedVersion) {
      tab.dirty = true;
      post({ type: 'changed', id, dirty: true });
      return;
    }
    tab.quiet = true;
    tab.model.pushStackElement();
    tab.model.pushEditOperations([], [{ range: tab.model.getFullModelRange(), text }], () => null);
    tab.model.pushStackElement();
    tab.quiet = false;
    tab.savedVersion = tab.model.getAlternativeVersionId();
    tab.pendingVersion = null;
    tab.dirty = false;
    post({ type: 'changed', id, dirty: false });
  }

  // The app wrote the text last sent for this tab; later typing stays dirty.
  function saved(id) {
    const tab = tabs.get(id);
    if (!tab) return;
    tab.savedVersion = tab.pendingVersion !== null ? tab.pendingVersion : tab.model.getAlternativeVersionId();
    tab.pendingVersion = null;
    update(id, tab);
  }

  function update(id, tab) {
    const dirty = tab.model.getAlternativeVersionId() !== tab.savedVersion;
    if (dirty === tab.dirty) return;
    tab.dirty = dirty;
    post({ type: 'changed', id, dirty });
  }

  function save(id) {
    const tab = tabs.get(id);
    if (!tab || tab.readOnly) return;
    tab.pendingVersion = tab.model.getAlternativeVersionId();
    post({ type: 'save', id, text: tab.model.getValue() });
  }

  function texts(requestId, ids) {
    const byId = {};
    for (const id of Array.isArray(ids) ? ids : []) {
      const tab = tabs.get(id);
      if (!tab) continue;
      tab.pendingVersion = tab.model.getAlternativeVersionId();
      byId[id] = tab.model.getValue();
    }
    post({ type: 'texts', requestId, byId });
  }

  function markers(id, list) {
    const tab = tabs.get(id);
    if (!tab) return;
    const model = tab.model;
    const lines = model.getLineCount();
    monaco.editor.setModelMarkers(model, 'build', (Array.isArray(list) ? list : []).map((m) => {
      const line = Math.min(Math.max(m.line, 1), lines);
      const max = model.getLineMaxColumn(line);
      let start = Math.min(Math.max(m.column, 1), max);
      let end = m.endColumn > 0 ? Math.min(m.endColumn, max) : max;
      if (end <= start) {
        start = model.getLineFirstNonWhitespaceColumn(line) || 1;
        end = max;
      }
      return { severity: m.severity, message: m.message, startLineNumber: line, startColumn: start, endLineNumber: line, endColumn: end };
    }));
  }

  function setFontSize(size) {
    if (typeof size !== 'number') return;
    fontSize = Math.min(Math.max(Math.round(size), MIN_FONT_SIZE), MAX_FONT_SIZE);
    if (editor) editor.updateOptions({ fontSize });
    if (compare) compare.diffEditor.updateOptions({ fontSize });
  }

  function zoom(size) {
    const before = fontSize;
    setFontSize(size);
    if (fontSize !== before) post({ type: 'fontSizeChanged', size: fontSize });
  }

  function openCompare(id, diskText) {
    const tab = tabs.get(id);
    if (!tab) return;
    if (compare) closeCompare();
    const overlay = document.getElementById('compare');
    overlay.hidden = false;
    const diffEditor = monaco.editor.createDiffEditor(document.getElementById('diff'), {
      readOnly: true,
      originalEditable: false,
      automaticLayout: true,
      renderSideBySide: true,
      minimap: { enabled: false },
      fontFamily: "'Cascadia Mono', Consolas, monospace",
      fontSize,
    });
    const diskModel = monaco.editor.createModel(diskText, tab.model.getLanguageId());
    diffEditor.setModel({ original: diskModel, modified: tab.model });
    compare = { id, diffEditor, diskModel };
    document.getElementById('compareClose').focus();
  }

  function closeCompare() {
    if (!compare) return;
    const { id, diffEditor, diskModel } = compare;
    compare = null;
    diffEditor.setModel(null);
    diffEditor.dispose();
    diskModel.dispose();
    document.getElementById('compare').hidden = true;
    if (editor) editor.focus();
    post({ type: 'compareClosed', id });
  }
})();
