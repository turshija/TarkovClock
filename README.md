# TarkovClock

A tiny Windows tray app that shows the current **Escape from Tarkov** in-game time right next to the taskbar clock.

Tarkov runs two clocks 12 hours apart, so TarkovClock adds two tray icons:

- ☀ amber icon: the "left" time
- ☾ blue icon: the "right" time (+12h)

Each icon draws the time in a crisp pixel font, with an optional sun/moon symbol. Hovering either icon shows both times.

## Download

Grab `TarkovClock.exe` from the [latest release](../../releases/latest). It only needs .NET Framework 4.x, which is built into Windows 10 and 11. No installer, just run it.

## Usage

Right-click either tray icon for options:

- **Show time in tray icons** (on by default)
- **Single-line icon (11:08)** instead of hours over minutes
- **Show sun/moon in icon**
- **Show time box in taskbar**: an optional text box embedded in the taskbar, left of the tray
- **Show seconds** (for the taskbar box)
- **Start with Windows**
- **Exit**

Tip: drag the icons out of the hidden-icons overflow onto the taskbar so they are always visible.

Settings are stored in `%APPDATA%\TarkovClock\settings.txt`; errors, if any, go to `error.txt` in the same folder.

## How the time is calculated

Tarkov time runs 7x faster than real time and is offset to Moscow time:

```
tarkov_ms = (3h [+12h for the right clock] + unix_ms * 7) mod 24h
```

## Building

Double-click `build.bat`. It uses the `csc.exe` compiler that ships with Windows (.NET Framework 4), so nothing needs to be installed.

Releases are built by GitHub Actions (`.github/workflows/build.yml`): every push builds the exe as an artifact, and pushing a tag like `v1.0.0` (or running the workflow manually with a version) publishes a release.

## Code signing policy

Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org) (application pending).

Release binaries are built from this repository by GitHub Actions and every signing request is approved manually.

Team roles:

- Committers and reviewers: [turshija](https://github.com/turshija)
- Approvers: [turshija](https://github.com/turshija)

### Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. It computes the time locally and makes no network connections. The only files it writes are its settings in `%APPDATA%\TarkovClock`.

To uninstall, choose Exit from the tray menu (and turn off "Start with Windows" first if you enabled it), then delete `TarkovClock.exe` and the `%APPDATA%\TarkovClock` folder.

## License

[MIT](LICENSE). Not affiliated with Battlestate Games.
