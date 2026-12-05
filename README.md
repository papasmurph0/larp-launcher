# LARP Launcher

A Windows launcher for [larp](https://github.com/gamingwithhomie/larp) with a guided first-run setup.

![Launcher](docs/launcher.png)

It is a front-end, not a fork: it runs the package's own `bin\larp.exe` with the same arguments and `LARP_*`
environment that `bin\launch.ps1` uses, and edits the same files larp reads. It contains no game files.

## What it does

**Setup, one step at a time.** Each step has to pass its check before the next one shows; steps that don't
apply to the PC are left out.

1. **Get larp** – finds the newest `larp-v*-windows-{nvidia|amd}-FULL.zip` in the larp releases (GitHub, with
   Codeberg as fallback), picks the build for the installed graphics card, verifies the published SHA-256, and
   unpacks it to `%LOCALAPPDATA%\Programs\Larp`. An existing Larp folder can be used instead.
2. **Game folder** – checks `game_scarlett_master.exe`, `appdata0.rpf` and
   `data\ttdb\graphics\ttdb_graphics.ttpf` (34,411,776 bytes), then writes `game-dir.txt`.
3. **Graphics card** – reads the card and its VRAM and recommends Series X or Series S.
4. **Shader heap** (NVIDIA only) – reads `larp nv-profile`; sets 1024 or 2048 MB with one click (UAC prompt).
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
- **Settings** – setup status and "Run setup again"; folders, `zip-logs`, `nv-profile`, clearing the shader
  cache; performance and troubleshooting switches; extra environment variables; the exact launch command.

Only switches the larp source actually reads are offered.

## Tested on

One PC: Windows 11, NVIDIA RTX 4080 SUPER, the Windows NVIDIA build of larp.

**Not tested:** AMD and Intel graphics cards (including the AMD release download), PCs with two graphics
chips, and Windows 10. Reports are welcome.

## Things to know

- **Network access.** The launcher calls the GitHub and Codeberg release APIs of `gamingwithhomie/larp` and
  downloads the release zip. Nothing else is contacted unless the option below is switched on.
- **MFG Unlocker.** The "Unlock DLSS frame generation" switch (shown on RTX 20/30/40 cards) downloads the
  unofficial third-party [MFG Unlocker](https://github.com/dashdogy/MFG-Unlocker) from its GitHub release,
  verifies its SHA-256 and installs it as `Larp\mfg\winmm.dll`. It is off by default.
- **Release naming.** Step 1 depends on the `larp-v<version>-windows-<vendor>-FULL.zip` asset names and on the
  zip having a top-level `Larp\` folder.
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
    Core.cs               package paths, comment-preserving INI editing, profiles
    Catalog.cs            the LARP_* switches offered, graphics help lines, key names
    Runner.cs             launch command and environment (mirrors launch.ps1)
  Setup/
    SetupWizard.cs        first-run setup steps
    Installer.cs          release lookup, download, checksum, unpack; nv-profile and save import
    Setup.cs              GPU and registry probes, setup overview page
  Ui/
    Pages.cs              Profiles, Game, Graphics, Display, Controls, Mods, Settings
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
