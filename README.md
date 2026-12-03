# MiniFlyout

A tiny media flyout for Windows 11 that brings back the Windows 10 "now playing" controls, docked to the native volume indicator, with optional synced lyrics.

![MiniFlyout](docs/flyout.png)

When you press a volume key it appears right above the Windows volume indicator, and slides down into its place when the indicator disappears:

<p>
  <img src="docs/flyout-with-volume.png" alt="MiniFlyout above the Windows volume indicator">
  &nbsp;&nbsp;
  <img src="docs/slide.gif" alt="MiniFlyout sliding down when the volume indicator disappears">
</p>

## Download

Grab `MiniFlyout.exe` from the [latest release](../../releases/latest) and run it. It sits in the tray. Use the tray menu's **Start with Windows** to launch it at login.

The exe is not code-signed, so Windows SmartScreen may warn on first run ("More info" → "Run anyway"). If you prefer, build it yourself from source (see below).

## Features

- Song title, artist and album art of whatever is playing (Spotify, browsers, any app that reports to Windows media controls)
- Previous / Play-Pause / Next buttons
- **Synced lyrics** (optional): the current line appears under the controls and follows the song
- Shows on volume and media keys, and optionally when the track changes
- Drag it anywhere with the left mouse button, lock it there, or reset it to its default spot
- Same acrylic material, size and position as the Windows 11 volume indicator
- Width follows the text, so there is no empty space
- Never takes focus away from the window you are using

### Lyrics

Turn lyrics on with the lyrics button in the flyout or **Show lyrics** in the tray menu. Lyrics come from [LRCLIB](https://lrclib.net), a free and open lyrics database. Spotify's own lyrics are not available to other apps.

- With lyrics off the flyout hides after 3 seconds, as before
- With lyrics on it hides after 10 seconds, or stays open: tray menu → **When lyrics are on** → **Hide after 10 seconds** / **Stay open**
- Instrumental parts show ♪. When no synced lyrics exist for a track, the row says so

Privacy: while lyrics are on, the title, artist, album and duration of each new track are sent to lrclib.net to look up its lyrics (one request per track, cached). With lyrics off the app makes no network requests at all.

### Moving it

By default the flyout sits next to the Windows volume indicator. To put it somewhere else, drag it with the left mouse button; it opens there from then on, on any monitor. A short click still works as a click, so the buttons are not affected.

- **Lock position** (tray menu): dragging does nothing, so it can't be moved by accident
- **Reset position** (tray menu): back to the default spot next to the volume indicator

When moved, it no longer docks to the volume indicator.

### Tray menu

Show · Show lyrics · When lyrics are on (Hide after 10 seconds / Stay open) · Show on track change · Lock position · Reset position · Start with Windows · Exit

## Lightweight

- Single ~94 KB executable (most of it is the icon), no installer, no dependencies
- Uses the .NET Framework 4.8 that ships with Windows, so nothing needs to be installed
- No polling while hidden: it only reacts to Windows media events and the media keys
- CPU: 0% while hidden, about 1% of one core while showing lyrics

## Build

No SDK or Visual Studio needed, the C# compiler that ships with Windows is enough:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This produces `MiniFlyout.exe` next to the script. Run it and it sits in the tray. Use the tray menu's **Start with Windows** to launch it at login.

## Known issue

Games running in **exclusive fullscreen** may minimize when the flyout appears, because any topmost window over an exclusive fullscreen game takes it out of fullscreen. Running the game in **borderless windowed** mode avoids this. With lyrics set to **Stay open** the flyout is on screen all the time, so prefer borderless mode there.

## How it works

- Media info and controls: `GlobalSystemMediaTransportControlsSessionManager` (WinRT)
- Lyrics sync: the player's timeline position (Spotify reports it every few seconds), interpolated in between
- Volume and media keys: a low-level keyboard hook that only watches those 7 keys and never blocks or records anything
- Background: the Windows 11 system acrylic backdrop (`DWMWA_SYSTEMBACKDROP_TYPE`)
- Text: WPF/DirectWrite with Segoe UI Variable

See [CHANGELOG.md](CHANGELOG.md) for what changed in each version.

## License

[MIT](LICENSE)

---

## Türkçe

Windows 10'daki "şu an çalan" medya kontrollerini Windows 11'e geri getiren, ses göstergesinin hemen yanında duran küçük bir uygulama. Ses tuşuna basınca ses göstergesinin üstünde açılır, gösterge kaybolunca onun yerine kayar. İstersen kutunun altında çalan şarkının sözleri senkron şekilde akar. Sözler [LRCLIB](https://lrclib.net) üzerinden gelir. Sözler açıkken kutu 10 saniye açık kalır ya da hiç kapanmaz (tepsi menüsünden seçilir), kapalıyken eskisi gibi 3 saniyede kapanır. Kutuyu farenin sol tuşuyla sürükleyip istediğin yere taşıyabilir, tepsi menüsünden konumunu kilitleyebilir ya da varsayılan yerine döndürebilirsin. Tek bir exe, ek kurulum gerektirmez, gizliyken CPU kullanımı 0. Exe'yi [son sürümden](../../releases/latest) indirebilir ya da `build.ps1` ile kendin derleyebilirsin. Tam ekran (exclusive) oyunlarda açıldığında oyunu küçültebilir, oyunu çerçevesiz pencere modunda çalıştırmak bunu önler.
