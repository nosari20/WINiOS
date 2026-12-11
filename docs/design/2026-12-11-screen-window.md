# The screen's own window, in the IDE's style

Status: built, 2026-12-11 (small change on branch `device-remote`, checked by hand).

## Why

The screen's own window (View → "Screen in its own window", or the screen toolbar's "Open in its own window")
looks older than the IDE: a classic Windows title bar, and inside it the whole Screen page with its "Screen"
heading and description text above the device. The user asked for it to look modern, like the IDE.

## Goals

- The window draws its own title bar like the main window: content extended into the title bar, Mica, the
  app icon and the text "Screen" in the same style and height as the IDE's title bar, caption buttons
  following the app theme (light/dark).
- Below the title bar, only the screen: on iOS 27+ (live control) the device view with its toolbar, exactly
  as in the IDE's Device pane, the picture as large as fits; no page heading or description.
- On older iOS (ScreenCast) the same title bar, and the ScreenCast controls stay (they are needed there); the
  heading and description go.
- Unchanged: always on top, the default size (520×860 at 100 %), closing it puts the screen back on the
  Screen page, the device pane hides when popping out.

## Non-goals

- New buttons (pin toggle, compact mode), resizing to the device's shape, remembering the window position.

## Approach

One way fits: the pop-out window gets a root Grid with a title-bar row (`SetTitleBar` on it, as the main
window does with `AppTitleBar`) and a content row holding the Screen page; the Screen page, while
`PoppedOut`, collapses its heading row (title + description). Theme follows `ApplyTheme`'s logic for the
window's root element and caption buttons. Rebuilding the window around the Device pane's control alone was
set aside: the ScreenCast fallback lives in the page, and the page already switches modes.

## Testing

Build 0/0, whole suite. By hand (user): pop out on iOS 27 — title bar like the IDE, only the device view;
light and dark theme; close and reopen; the device keeps working (touch, keys, Home/Lock).
