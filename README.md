# COMMANDER

A Windows desktop utility suite built with .NET 10 / WPF. All apps share the
Commander visual identity (BIOS Blue default theme, Consolas, square corners)
and tray/hotkey behaviors, while remaining separate executables.

Copyright (c) 2026 Cobalt. All rights reserved. Proprietary; see [LICENSE](LICENSE).

## Apps

| App | What it does | Default hotkey |
|---|---|---|
| **Space Commander** | Dual-pane file manager | Alt+S |
| **Time Commander** | Alarms, events, calendar, clock | Alt+T |
| **Glyph Commander** | Tabbed text editor with syntax highlighting | Alt+G |
| **AltSpace** | Tile launcher | Alt+Space |
| **Calc Commander** | Tray popup calculator with tape | Alt+C |
| **Clip Commander** | Clipboard history (text + images) | Alt+V |
| **View Commander** | Image viewer: zoom/pan, rotate, flip, slideshow, copy/save-as | Alt+P |
| **Krypt Commander** | Local encrypted notes/password vault | Alt+X |

## Requirements

- Windows 10/11 (64-bit).
- Microsoft .NET Desktop Runtime 10.0 (x64), including WindowsDesktop.App.
  - Download: https://dotnet.microsoft.com/download/dotnet/10.0
  - winget: `winget install Microsoft.DotNet.DesktopRuntime.10`
- Framework-dependent single-file builds; the .NET runtime is not bundled.
- Glyph Commander additionally uses AvalonEdit (MIT); see
  `dist/GlyphCommander/THIRD-PARTY-NOTICES.txt`.

## Repository layout

```text
src/
  CommanderCore/      shared themes, dialogs, form helpers, startup manager
  SpaceCommander/
  TimeCommander/
  GlyphCommander/
  AltSpace/
  CalcCommander/
  ClipCommander/
  ViewCommander/
  KryptCommander/
dist/
  <App>/              published exe (ignored by git) + REQUIREMENTS.txt / notices
scripts/
  publish-all.ps1     publishes all apps into dist/<App>
```

## Build

```powershell
dotnet build COMMANDER.sln -c Release
```

## Publish

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\publish-all.ps1
```

Or publish one app:

```powershell
dotnet publish src\CalcCommander\CalcCommander.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o dist\CalcCommander
```

## Shared core (CommanderCore)

`src/CommanderCore` contains the code shared by the apps:

- `ThemePalette` / `ThemeManager` — four suite themes (Dark, Dark Blue, BIOS Blue, Light),
  derived brushes, syntax colors, diff and category brushes, opacity steps.
- `BiosUI`, `BiosWindow`, `BiosDialogs` — themed custom-chrome dialogs and frames.
- `FormHelpers` — themed input/button helpers.
- `StartupManager` — HKCU Run registration; configured per app in each `App.xaml.cs`.

Each app keeps its own namespace, icon, data folder, settings schema and
executable.

## Data locations

- Space Commander: `%APPDATA%\SpaceCommander`
- Time Commander: `%APPDATA%\TimeCommander`
- Glyph Commander: `%APPDATA%\GlyphCommander`
- AltSpace: `%LocalAppData%\AltSpace`
- Calc Commander: `%APPDATA%\CalcCommander`
- Clip Commander: `%APPDATA%\ClipCommander`
- View Commander: `%APPDATA%\ViewCommander`
- Krypt Commander: `%APPDATA%\KryptCommander`

## Krypt Commander notice

Krypt Commander uses AES-256-GCM and PBKDF2-HMAC-SHA256 and stores its vault
locally. It is not independently audited; keep backups of your vault and
recovery key. The KEY tier uses a 4-digit code and is intentionally weak;
UNIQUE notes have no recovery.
