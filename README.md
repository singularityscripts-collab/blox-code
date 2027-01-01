<p align="center"><img src="docs/icon.png" width="96" alt="Bit, the Blox Code mascot"></p>

<h1 align="center">Blox Code</h1>

<p align="center">
  An open source Roblox launcher for <b>Windows</b> and <b>Linux</b>.<br>
  Graphics presets, Fast Flags, mods and one-click tuning, and three looks to choose from.
</p>

<p align="center">
  <a href="https://github.com/singularityscripts-collab/blox-code/releases/latest"><img src="https://img.shields.io/github/v/release/singularityscripts-collab/blox-code?label=version&color=4ADE9A" alt="Latest version"></a>
  <a href="https://github.com/singularityscripts-collab/blox-code/actions/workflows/build.yml"><img src="https://github.com/singularityscripts-collab/blox-code/actions/workflows/build.yml/badge.svg?branch=main" alt="Build status"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/singularityscripts-collab/blox-code" alt="MIT license"></a>
</p>

<p align="center"><b>English</b> · <a href="README.pt-BR.md">Português</a></p>

<p align="center"><img src="docs/images/launch.gif" width="560" alt="The launch window: Bit is built piece by piece while Roblox downloads"></p>

## Download

| System | File | How Roblox runs |
| --- | --- | --- |
| **Windows** 10/11 | [**BloxCode.exe**](https://github.com/singularityscripts-collab/blox-code/releases/latest/download/BloxCode.exe) | Blox Code downloads and opens Roblox for Windows |
| **Linux** (Arch, CachyOS, Manjaro, Ubuntu, Mint, Debian…) | [**BloxCode-x86_64.AppImage**](https://github.com/singularityscripts-collab/blox-code/releases/latest/download/BloxCode-x86_64.AppImage) | Through [Sober](https://sober.vinegarhq.org/), which Blox Code installs for you |

No admin rights needed. What changed in each version is in the [changelog](CHANGELOG.md) (in Portuguese).

> **Windows says "Windows protected your PC"?** `BloxCode.exe` isn't code-signed yet, so SmartScreen
> doesn't know it. Click **More info → Run anyway**. See the [code signing policy](#code-signing-policy).

## What it does

### Three looks

Like the instructions of a building toy, like a level of a pixel game, or like New Year's Eve by the sea, with
fireworks and a few secrets to find. Change it in **Look → Style**; all of them come in light and dark.

<p align="center">
  <img src="docs/images/home.png" width="410" alt="Home in the building manual style: 1, choose the game; 2, play it">
  <img src="docs/images/home-level.png" width="410" alt="Home in the level style: Bit, a sign that says Play and the games on floating islands">
  <img src="docs/images/home-newyear.png" width="410" alt="Home in the New Year's Eve style: a full moon, fireworks, the Sugarloaf and Bit in a party hat, with a countdown to 2027">
</p>

### Optimize for your PC (Windows)

Pick a goal (Recommended, Max FPS, Potato PC or Battery) and one click suggests what helps on your hardware,
shows every change before applying it, and undoes all of it with another click. It points out what holds the
PC back, such as full memory or an old graphics driver, and after a game it says whether the graphics card,
the processor or the memory was the limit. **Measure FPS** counts the game's real frames, so you can check
whether a change helped instead of taking our word for it. No admin.

<p align="center"><img src="docs/images/optimize.png" width="760" alt="The Optimize page listing the changes it would make, each with a checkbox"></p>

### Graphics and Fast Flags

Auto, Potato, Lowest, Low, Medium and High, made only of flags on
[Roblox's allowlist](https://devforum.roblox.com/t/allowlist-for-local-client-configuration-via-fast-flags/3966569).
The editor adds, imports, exports, searches and checks flags, and warns about the ones Roblox ignores.
Save sets as profiles.

<p align="center"><img src="docs/images/flags.png" width="760" alt="The Graphics page with the quality choices and a suggestion for the graphics card"></p>

### Mods without digging through folders

Old cursors, old character sounds and emoji styles in one click, or your own cursor, sounds and font.
**Reset** brings the originals back.

<p align="center"><img src="docs/images/mods.png" width="760" alt="The Mods page with cursor, sound and emoji presets"></p>

### Tools for while you play

Find out whether the problem is your internet or Roblox, see why you were disconnected, keep timers and notes for each
game, and hear when your games change. On Windows there is also a bar with the time and how the PC is doing, a microphone
test, a volume just for Roblox and a way to keep a guide over the game. None of it goes inside Roblox or plays for you.

On Windows the same page downloads two separate programs: **Blox Turbo**, which makes the PC lighter, and **Blox Contas**,
which keeps several accounts. Opening several accounts at once goes against Roblox's rules and can get them banned; it is off by default.

### And also

| | Windows | Linux |
| --- | :---: | :---: |
| Opens `roblox://` links from the browser | ✓ | ✓ |
| Updates itself from this repository's releases | ✓ | ✓ |
| Recent and pinned games, time played | ✓ | ✓ |
| Choose a server, save Fast Flag profiles | ✓ | ✓ |
| Shows where the server is after you join | ✓ | ✓ |
| Discord Rich Presence | ✓ | through Sober |
| Several windows, pinned Roblox version | ✓ | |
| Roblox Studio | ✓ | |
| Sober's own options, explained | | ✓ |
| Backup of settings, flags, profiles and mods in one file | ✓ | ✓ |
| Dark and light themes | ✓ | ✓ |
| Interface in English and Portuguese | ✓ | ✓ |

## Install

**Windows:** open `BloxCode.exe` and click **Install**. It goes to `%LocalAppData%\BloxCode`, gets shortcuts
and an entry in Apps, and starts opening Roblox links. To remove it, use Settings → Apps.
Without installing it works too, as a portable copy that doesn't update itself.

**Linux:** make the AppImage executable and open it:

```bash
chmod +x BloxCode-x86_64.AppImage && ./BloxCode-x86_64.AppImage
```

Then click **Install**, and **Install Sober** if you don't have it yet. If the AppImage doesn't open, FUSE is
missing: `sudo pacman -S --needed fuse3` (Arch) or `sudo apt install fuse3` (Debian/Ubuntu), or run it with
`--appimage-extract-and-run`. Sober needs Flatpak.

## Questions

**Is it allowed by Roblox?** Blox Code is a fan project, not affiliated with Roblox. The presets
only use Fast Flags on Roblox's own allowlist. Replacing Roblox's files (mods), opening several windows and pinning an old version go
against [Roblox's notice on third-party launchers](https://devforum.roblox.com/t/5027773); all of them are off until
you turn them on, and using them is your call.

**Does it collect anything?** No accounts, ads, analytics or telemetry. See [Privacy](#privacy).

**Something broke?** [Open an issue](https://github.com/singularityscripts-collab/blox-code/issues/new/choose).
In English or Portuguese, both are fine.

## Building and contributing

You need the .NET 10 SDK.

```bash
dotnet run --project windows
```

```bash
dotnet publish windows/BloxCode.csproj -c Release -o dist
```

The AppImage is built on Linux with `bash linux/packaging/build-appimage.sh`. Start with
[CONTRIBUTING.md](CONTRIBUTING.md); how the project is laid out and how a version is released is in
[docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) (in Portuguese).

If you like Blox Code, a star helps other people find it.

## Code signing policy

`BloxCode.exe` doesn't have a code signing certificate yet, which is why SmartScreen shows a warning the first time.

- **Updates** come over HTTPS from the latest release here, and only install if their size and SHA-256
  match the ones GitHub recorded when the release was published.
- **Where the files come from:** only the releases in
  [this repository](https://github.com/singularityscripts-collab/blox-code/releases), built by
  [GitHub Actions](.github/workflows/build.yml) from this code.
- **Maintainer, reviewer and approver of every release:** [singularityscripts-collab](https://github.com/singularityscripts-collab)
- **Changes to your system:** the installer says what it will do before doing it (the folder in
  `%LocalAppData%\BloxCode`, Start menu and desktop shortcuts, `roblox://` links and an entry in Apps).
  Uninstall it in Settings → Apps or on the app's Settings page.

## Privacy

Blox Code has no accounts, ads, analytics or telemetry, and sends no personal data anywhere. It only
connects to these services, to do what you ask it to:

- **GitHub** (`github.com`, `api.github.com` and GitHub's download servers): to check for and download
  Blox Code updates. You can turn this off in Settings. Only when you ask: the emoji styles on the Mods page,
  and on Windows the separate programs Blox Turbo and Blox Contas.
- **Roblox**, on Windows: `clientsettingscdn.roblox.com` / `clientsettings.roblox.com` to find the
  current Roblox version, and Roblox's download mirrors (`setup.rbxcdn.com`, `setup-aws.rbxcdn.com`,
  `setup-ak.rbxcdn.com`, `s3.amazonaws.com/setup.roblox.com`) to
  download the Roblox player.
- **Flathub** (`dl.flathub.org`), on Linux: only when you click Install Sober, through Flatpak.
- **While you play**, on Windows: Roblox's public game APIs (`apis.roblox.com`, `games.roblox.com`,
  `thumbnails.roblox.com`) for the name and icon of the game you joined, and `ipinfo.io` with the
  Roblox server's address (not yours) to say where that server is. Rich Presence talks only to the
  Discord app on your own computer. Each of these can be turned off in Settings. On Linux the same
  happens from Sober's log, and the server notice is a desktop notification (`notify-send`).
- **Only when you ask**: `games.roblox.com` for a game's public servers (Choose a server…) and, at most once an
  hour, for when the games you marked on the Tools page changed; the connection test, which pings `1.1.1.1` and
  Roblox and asks `www.roblox.com`. On Windows also the game's icon from Roblox for a desktop shortcut, and
  Roblox's status page (`api.status.io`) when a launch fails, to say whether Roblox itself is down.
- **While you play**, on Windows, if "Update while you play" is on: the same
  Roblox addresses as a normal update, to fetch a newer version ahead of time (on a weak PC, once you
  stop playing).

These requests carry nothing about you beyond what any download does (your IP address and a
`BloxCode/<version>` user agent). Roblox and Sober, once started, are separate programs with their
own privacy policies. Logs and the Linux diagnostics zip stay on your computer unless you share them.

## Credits

A fan project under the [MIT license](LICENSE), not affiliated with Roblox Corporation, Anthropic, the Bloxstrap team,
MultiBloxy (Zgoly) or VinegarHQ (Sober). The update and launch flow was studied in Bloxstrap 2.11.4, and opening several
windows in MultiBloxy; both were rewritten from scratch (see
[docs/REVERSE_ENGINEERING.md](docs/REVERSE_ENGINEERING.md), in Portuguese). The mod preset files come from
[Bloxstrap](https://github.com/bloxstraplabs/bloxstrap) (MIT, license in [shared/ModPresets](shared/ModPresets)). The fonts
[Archivo](https://github.com/Omnibus-Type/Archivo), [Jersey](https://github.com/scfried/soft-type-jersey),
[Rubik](https://github.com/googlefonts/rubik), [Inter](https://github.com/rsms/inter) and
[JetBrains Mono](https://github.com/JetBrains/JetBrainsMono) are under the SIL Open Font License 1.1 (licenses in [shared/Fonts](shared/Fonts)).
