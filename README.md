# MiniFlyout

A tiny media flyout for Windows 11 that brings back the Windows 10 "now playing" controls, docked to the native volume indicator.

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
- Shows on volume and media keys, and optionally when the track changes
- Same acrylic material, size and position as the Windows 11 volume indicator
- Width follows the text, so there is no empty space
- Never takes focus away from the window you are using
- Tray icon: show, "show on track change", "start with Windows", exit

## Lightweight

- Single 34 KB executable, no installer, no dependencies
- Uses the .NET Framework 4.8 that ships with Windows, so nothing needs to be installed
- No polling: it only reacts to Windows media events and the media keys
- Idle CPU usage: 0%

## Build

No SDK or Visual Studio needed, the C# compiler that ships with Windows is enough:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This produces `MiniFlyout.exe` next to the script. Run it and it sits in the tray. Use the tray menu's **Start with Windows** to launch it at login.

## Known issue

Games running in **exclusive fullscreen** may minimize when the flyout appears, because any topmost window over an exclusive fullscreen game takes it out of fullscreen. Running the game in **borderless windowed** mode avoids this.

## How it works

- Media info and controls: `GlobalSystemMediaTransportControlsSessionManager` (WinRT)
- Volume and media keys: a low-level keyboard hook that only watches those 7 keys and never blocks or records anything
- Background: the Windows 11 system acrylic backdrop (`DWMWA_SYSTEMBACKDROP_TYPE`)
- Text: WPF/DirectWrite with Segoe UI Variable

## License

[MIT](LICENSE)

---

## Türkçe

Windows 10'daki "şu an çalan" medya kontrollerini Windows 11'e geri getiren, ses göstergesinin hemen yanında duran küçük bir uygulama. Ses tuşuna basınca ses göstergesinin üstünde açılır, gösterge kaybolunca onun yerine kayar. Tek bir 34 KB'lık exe, ek kurulum gerektirmez, boştayken CPU kullanımı 0. Exe'yi [son sürümden](../../releases/latest) indirebilir ya da `build.ps1` ile kendin derleyebilirsin. Tam ekran (exclusive) oyunlarda açıldığında oyunu küçültebilir, oyunu çerçevesiz pencere modunda çalıştırmak bunu önler.
