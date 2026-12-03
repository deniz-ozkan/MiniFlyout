# Changelog

## 1.2.0

### Added
- **Move the flyout** by dragging it with the left mouse button. The new spot is remembered (on any monitor) and kept inside the screen. A short click still counts as a click, so the buttons work as before.
- Tray menu → **Lock position**: dragging is disabled so the flyout can't be moved by accident.
- Tray menu → **Reset position**: back to the default spot next to the Windows volume indicator.

### Changed
- When moved to a custom spot, the flyout no longer docks to the volume indicator. It keeps its bottom-center point, so it still grows upwards and stays centered when the text or the lyrics row changes size.

## 1.1.0

### Added
- **Synced lyrics.** The current line appears in a row under the controls, inside the same acrylic box, and follows the song. Lines change with a short slide-and-fade. Lyrics come from [LRCLIB](https://lrclib.net); sync uses the player's timeline position.
- Lyrics toggle button in the flyout, and **Show lyrics** in the tray menu.
- Tray menu → **When lyrics are on**: **Hide after 10 seconds** (default) or **Stay open**. With lyrics off the flyout still hides after 3 seconds.
- Status text in the lyrics row: loading, no lyrics found, no synced lyrics, instrumental. Instrumental parts show ♪.
- App icon for the exe (bold white note on a dark rounded square).

### Changed
- Bolder tray icon that reads better at 16 px.
- With lyrics on, the flyout keeps a fixed width so it doesn't jump with every line, and grows upwards to fit the lyrics row.

### Privacy
- While lyrics are on, the title, artist, album and duration of each new track are sent to lrclib.net (one request per track, cached). With lyrics off the app makes no network requests.

## 1.0.1

### Changed
- English user interface: tray menu, placeholder texts and error messages.
- Code comments and build script output translated to English.

## 1.0.0

First release.

- Track title, artist and album art with previous / play-pause / next controls.
- Docked to the Windows 11 volume indicator: appears above it on volume keys and slides into its place when it disappears.
- Windows 11 acrylic backdrop, WPF/DirectWrite text with Segoe UI Variable.
- Shows on volume and media keys, and optionally on track change.
- Tray menu with "Start with Windows".
