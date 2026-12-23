AltSpace - Windows tile launcher (Alt + Space)
===============================================

REQUIREMENTS
------------
- Windows 10/11, 64-bit (x64).
- Microsoft .NET Desktop Runtime 10 (x64) is required.
  - Download: https://dotnet.microsoft.com/download/dotnet/10.0
  - If AltSpace does not start, install that runtime first.
- Framework-dependent single-file build; the .NET runtime is not bundled.

HOW TO USE
----------
- Double-click AltSpace-framework-dependent-win-x64.exe. It starts HIDDEN
  (look for the tray icon, bottom-right).
- Press Alt + Space to show/hide the launcher, or double-click the tray icon.
- Drag .exe / .lnk files onto the window to add tiles, or use "+ Add tile".
- Drag tiles to rearrange them on the grid. Right-click a tile to remove it.
- Press Esc or click away to hide. "Settings" lets you change theme, transparency,
  and Kill App.

FIRST-RUN NOTES
---------------
- Windows SmartScreen may warn ("Windows protected your PC"). Click
  "More info" -> "Run anyway". Or: right-click the .exe -> Properties -> check
  "Unblock" -> OK.
- If Alt + Space is already used by another app, open it from the tray icon.

DATA / RESET
------------
- Your tiles, layout and settings are stored per-user in:
  %LocalAppData%\AltSpace   (tiles.json, settings.json)
- Delete that folder to reset to a clean state.
- No installer is needed; the app is portable. Move/delete the .exe freely.
