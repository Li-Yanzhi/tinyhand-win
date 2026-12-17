# Build and automation

[English README](../README.md) · [中文 README](../README.zh-CN.md)

## Build on Windows

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Inno Setup 7.1 or later](https://jrsoftware.org/isinfo.php), then run these commands from the repository root in PowerShell 7.4 or later:

```powershell
dotnet run --project .\TinyHand.Win.csproj
dotnet run --project .\tests\TinyHand.Win.Tests.csproj -c Release
.\installer\Build-Installer.ps1 -Compiler 'C:\Path\To\ISCC.exe'
```

For native smoke checks, pass `-- --desktop` to the test command. Setup keeps all 36 hands and uses smaller PNGs generated from the source assets. Installed copies can be removed under **Settings → Apps → Installed apps**; preferences and imported hands are kept.

## Automation

Pass a command such as `"tinyhand://toggle"` to the installed `TinyHand.Win.exe`. To launch a command with `Start-Process "tinyhand://toggle"` or from another app, enable **Register tinyhand:// links** in TinyHand Settings.

| Command | Action |
|---|---|
| `tinyhand://on`, `tinyhand://off`, `tinyhand://toggle` | Control the pointer |
| `tinyhand://clear` | Clear drawings |
| `tinyhand://style/<id>` | Select and activate a pointer, e.g. `tinyhand://style/laser` |
| `tinyhand://sound/on`, `tinyhand://sound/off`, `tinyhand://sound/toggle` | Control tap sound |

`%LOCALAPPDATA%\TinyHand.Win\state.json` exposes `pid`, `active`, `style`, `soundOn`, and `styles` (each with `id`, `name`, and `type`). The app removes the file when it exits normally; check `pid` before relying on a file that survived a crash.

## Windows behavior

- The Windows cursor stays visible. TinyHand only intercepts clicks while its pointer is active.
- The overlay follows the current monitor and clears the drawing when you cross to another monitor. Secure desktops (including UAC prompts) and exclusive fullscreen are not supported. Single-window sharing may omit the overlay.
- To import a custom hand, use a transparent PNG of one upright hand with a raised finger and a flat wrist. Leave transparent padding and do not draw a stick.

Hand and audio assets are reused under Kamran Ahmed's original [MIT license](../LICENSE).
