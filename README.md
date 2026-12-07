# LARP Launcher

A Windows launcher for [larp](https://github.com/larpcity/larp) with a guided first-run setup.

![Launcher](docs/launcher.png)

It is a front-end, not a fork: it runs the package's own `bin\larp.exe` with the same arguments and `LARP_*`
environment that `bin\launch.ps1` uses, and edits the same files larp reads. It contains no game files.

## Stock by default

A fresh install launches exactly as larp's own `series-x.cmd` / `series-s.cmd` do. New profiles are built from
the installed package's `bin\launch.ps1` (the switches it sets, the `options.ini` it reads), not from values
copied into the launcher. Nothing beyond that is switched on until you switch it on.

The one exception is your graphics card. Setup applies what larp's docs recommend for its VRAM, read from
`docs/setup-and-quickstart.md` of the installed release: Series X or Series S, the stream budget, and the NVIDIA
shader heap. If the docs can't be read, the values from larp v1.2.0's docs are used.

**Settings › Problems** lists every place the active profile differs from a stock launch.

## New larp settings show up on their own

- **Graphics** is built from `data\7952987A\settings.ini` each time it opens. A setting larp adds to that file
  appears with its own description and values.
- **Settings › All larp switches** lists every `LARP_*` switch in `docs/environment-variables.md` for the
  installed release that the other pages don't cover. The launcher downloads that page once per release. Empty
  means larp's default.
- **Settings › larp package › Launcher match** compares the installed `bin\launch.ps1` with what the launcher
  copies (its switches, arguments and `options.ini` keys). If a larp release changes any of these, the launcher
  lists the change and warns before launching. The stock launch test still works.

## Launcher problem or larp problem?

larp's maintainers only want reports about larp itself. The launcher decides which side a failure is on:

| What happened | Whose |
|---|---|
| larp never started, or wrote no log | launcher |
| The Larp folder is missing files | launcher (Reinstall fixes it) |
| The profile fails, and the **stock launch test** works | launcher: one of the listed differences |
| The stock launch test fails too, and `larp.exe` is the released one | larp |
| The profile matches stock exactly, `larp.exe` is the released one, and it fails | larp |
| `larp.exe` differs from the one `BUILD.txt` names | neither yet: Reinstall, then test again |

- **Test with stock launch** runs larp's own `bin\launch.ps1` (what the `.cmd` files run, without the
  closing `pause`). None of the launcher's settings are used, and mods are switched back on as they are without
  the launcher.
- **Problem report** creates `logs\larp-launcher-report-<time>.zip` with the release asset name and
  SHA-256, the `larp.exe` checksum, the exact launch command, the differences from stock, the last launcher run
  and the last stock run, and larp's own `zip-logs` bundle. The Windows user name is removed. It then opens the
  tracker the verdict points to: this repo's issues for the launcher, larp's for larp. If it isn't known yet
  whose problem it is, it opens neither.

## Updates

- **larp.** Settings › larp package › Update downloads the newest FULL zip for your build and checks its
  SHA-256. It replaces `bin\` whole and larp's scripts (`.cmd`, `README.txt`, `BUILD.txt`,
  `controls.example.ini`). It keeps `game-dir.txt`, `options.ini`, `controls.ini`, `data\` (saves and
  settings), `cache\`, `logs\`, `mods\`, `mfg\` and `launcher\`. The old `bin\` stays in
  `launcher\backup\` until the next update, and goes back in place if the update fails. **Reinstall** does the
  same for a modified or incomplete package.
- **The launcher.** Settings › Launcher › Update replaces `LarpLauncher.exe` and restarts it. You can also run
  a newer `LarpLauncher.exe` from anywhere: it finds your install and replaces the old copy in it, so the
  shortcuts start the new one. Profiles and settings live in `Larp\launcher\` and don't move. Profile fields
  from another launcher version are kept when the profile is saved, so going back a version loses nothing.

## What it does

**Setup, one step at a time.** Each step has to pass its check before the next one shows; steps that don't
apply to the PC are left out.

1. **Get larp** – finds the newest Windows FULL zip in the larp releases on GitHub:
   `larp-v*-windows-FULL.zip` (NVIDIA; `-windows-nvidia-FULL.zip` before v1.2.0) or
   `larp-v*-windows-amd-FULL.zip`. It picks the build for the installed graphics card, verifies the published
   SHA-256, unpacks it to `%LOCALAPPDATA%\Programs\Larp`, and records which asset it came from. An existing
   Larp folder can be used instead.
2. **Game folder** – checks `game_scarlett_master.exe`, `appdata0.rpf` and
   `data\ttdb\graphics\ttdb_graphics.ttpf` (34,411,776 bytes), then writes `game-dir.txt`.
3. **Graphics card** – reads the card and its VRAM and applies larp's recommendation for it (see above).
4. **Shader heap** (NVIDIA only) – reads `larp nv-profile`; sets the size larp's docs recommend for the VRAM
   (1024 or 2048 MB) with one click (UAC prompt).
5. **Saves** (only when Darner or VIctory saves exist) – copies `saves` and `storage`, backing up existing ones.

On PCs with two graphics chips it sets the Windows "High performance" preference for `larp.exe` on its own.
After setup the launcher copies itself into the install folder and adds Start menu and desktop shortcuts.

**Launcher.** The Launch sign is always at the bottom of the window. The side bar folds to an icon strip.

![Side bar folded](docs/launcher-collapsed.png)

- **Profiles** – pick the active profile; new, rename, delete. A profile is the whole set of options on the
  Game, Display, Controls and Mods pages plus the larp options in Settings.
- **Game** – console model (Series X / Series S), frame rate, intro skip.
- **Graphics** – every option in `data\7952987A\settings.ini`, the same settings as the in-game F10 menu.
  Shared by all profiles.
- **Display** – window mode, HDR, DLSS model, frame generation options, VRAM budgets.
- **Controls** – input options, DualSense options with a light bar colour picker, and click-to-bind keys
  saved to `controls.ini`.
- **Mods** – per-profile on/off (off mods are renamed to `.disabled` at launch) and `mods\*.ini` editing.
- **Settings** – setup status and "Run setup again"; the larp package (version, files, launcher match,
  updates); the launcher's version and updates; problems (differences from stock, the stock launch test, the
  problem report); folders, `zip-logs`, `nv-profile`, clearing the shader cache; performance and
  troubleshooting switches; extra environment variables; the exact launch command; all larp switches.

## Tested on

One PC: Windows 11, NVIDIA RTX 4080 SUPER, the Windows NVIDIA build of larp.

**Not tested:** AMD and Intel graphics cards (including the AMD release download), PCs with two graphics
chips, and Windows 10. Reports are welcome.

## Things to know

- **Network access.** The launcher calls GitHub's release API for larp and downloads the release zip. It
  fetches two pages of larp's docs for the installed tag (`docs/environment-variables.md`,
  `docs/setup-and-quickstart.md`). If GitHub can't be reached, it takes those two pages from the `main` branch of
  larp's [Radicle mirror](https://app.radicle.xyz/nodes/iris.radicle.xyz/rad:z2nvNqdyYH5xcH1zYiBKDdUS7C2cn),
  marks them as such, and swaps in the tag's pages once GitHub answers. The release zips are only on GitHub. It
  checks this repo's latest release for launcher updates. The problem report opens a GitHub issue page in your
  browser only when you click it; nothing is sent on its own. Nothing else is contacted unless the option below
  is switched on.
- **MFG Unlocker.** The "Unlock DLSS frame generation" switch (shown on RTX 20/30/40 cards) downloads the
  unofficial third-party [MFG Unlocker](https://github.com/dashdogy/MFG-Unlocker) from its GitHub release,
  verifies its SHA-256 and installs it as `Larp\mfg\winmm.dll`. It is off by default.
- **Release naming.** Setup and updates depend on the Windows FULL asset names above and on the zip having a
  top-level `Larp\` folder.
- **Finding larp.** larp moved from `gamingwithhomie/larp` to `larpcity/larp` on 2026-12-06. The launcher
  looks larp up by GitHub's repository number, which stays the same through renames and moves, and by its
  current name second.
- **Registry.** The GPU preference is written under
  `HKCU\Software\Microsoft\DirectX\UserGpuPreferences`, the same value Windows Settings writes.

## Requirements

- Windows 10/11 x64
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) to run
- .NET 8 SDK to build

## Build

```
build.cmd
```

or `dotnet publish src/LarpLauncher.csproj -c Release -o publish`. The result is a single `publish\LarpLauncher.exe`.

Put the exe anywhere and run it. If a Larp package is next to it (same folder, a `Larp` folder beside it, or
one level up) it uses that one; otherwise it starts setup.

Command-line switches: `--root <Larp folder>`, `--setup` (run setup again), `--install-parent <folder>`
(default install location, for testing).

## Where it keeps its own data

| What | Where |
|---|---|
| Profiles, launcher settings, setup progress | `Larp\launcher\` |
| Which release asset is installed | `Larp\launcher\install.json` |
| larp's docs for the installed release | `Larp\launcher\larp-docs\<tag>\` |
| Last launcher run and last stock run | `Larp\launcher\last-profile-run.json`, `last-stock-run.json` |
| `bin\` before the last larp update | `Larp\launcher\backup\` |
| Install location pointer | `%LOCALAPPDATA%\LARP Launcher\location.txt` |

Everything else is larp's own files.

## Layout

```
README.md  LICENSE  build.cmd
docs/                     screenshots
src/
  LarpLauncher.csproj
  App.xaml(.cs)           theme (palette, control templates), startup
  MainWindow.xaml(.cs)    window shell, profiles, launch, run state
  Core/
    Core.cs               package paths, BUILD.txt, comment-preserving INI editing, profiles
    Catalog.cs            the LARP_* switches on the main pages, graphics help lines, key names
    Runner.cs             launch command and environment (mirrors launch.ps1)
    LarpRepo.cs           where larp lives: GitHub repository number and name, Radicle mirror
    Stock.cs              reads launch.ps1, differences from stock, larp's docs, GPU advice
    Diagnostics.cs        install record, package integrity, launcher-or-larp verdict, problem report
  Setup/
    SetupWizard.cs        first-run setup steps
    Installer.cs          release lookup, download, checksum, unpack; nv-profile and save import
    Updates.cs            in-place larp update, launcher self-update
    Setup.cs              GPU and registry probes, setup overview page
  Ui/
    Pages.cs              Profiles, Game, Graphics, Display, Controls, Mods, Settings
    Support.cs            Settings: larp package, launcher, problems, updates, all larp switches
    ColorPicker.cs        light bar colour chart
    UiKit.cs  Fx.cs       row builders, neon lettering, pointer light, motion
  Assets/
    launcher.ico          app icon (see launcher.ico.provenance.txt)
    Fonts/                Tilt Neon and its licence
```

## Licence

GPL-3.0-or-later, the same as larp. See [LICENSE](LICENSE).

The bundled typeface, Tilt Neon (`src/Assets/Fonts/TiltNeon.ttf`), is under the SIL Open Font License; see
`src/Assets/Fonts/OFL-TiltNeon.txt`. The icon is drawn from that typeface; see
`src/Assets/launcher.ico.provenance.txt`.

Not affiliated with or endorsed by the game's developer or publisher.
