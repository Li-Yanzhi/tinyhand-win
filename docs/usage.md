# Build and automation

[English README](../README.md) · [中文 README](../README.zh-CN.md)

## Build on Windows

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Inno Setup 7.1 or later](https://jrsoftware.org/isinfo.php), then run these commands from the repository root in PowerShell 7.4 or later:

```powershell
dotnet run --project .\src\TinyHand.Win\TinyHand.Win.csproj
dotnet run --project .\tests\TinyHand.Win.Tests.csproj -c Release
.\installer\Build-Installer.ps1 -Compiler 'C:\Path\To\ISCC.exe'
```

For native smoke checks, pass `-- --desktop` to the test command. Setup keeps all 36 hands and uses smaller PNGs generated from the source assets. Installed copies can be removed under **Settings → Apps → Installed apps**; preferences and imported hands are kept.

## Repository layout

- `src\TinyHand.Win\`: application source, project file, and Windows manifest.
- `tests\`: smoke tests referencing the application project.
- `assets\`: shared hand images and tap sounds, copied into `assets` in build and publish output.
- `installer\`: installer build script and Inno Setup definition.
- `docs\`: usage documentation and preview image.
- `artifacts\`: generated packages (not tracked by Git).

## Automatic updates

Each launch checks this repository's latest stable GitHub release. Newer versions of `TinyHand.Win-Setup-x64.exe` are downloaded to `%LOCALAPPDATA%\TinyHand.Win\updates` without blocking the pointer. The installer size and GitHub-provided SHA-256 digest are verified before it is offered and again before it runs; releases without a valid digest are rejected.

Open **Updates** from the tray menu for the installed version, download status, or **Check for updates** to retry. Once a download is ready, TinyHand waits until the pointer is off before notifying you. Click the notification or choose **Updates → Restart to update...** and confirm. Verified downloads are reused on the next launch. Setup waits for the old process to exit, updates the current application directory, and starts TinyHand again. Preferences and custom hands are preserved. Automatic network failures appear in the Updates menu without interrupting a presentation.

For releases, keep the `VERSION` file and GitHub tag (`v<major>.<minor>.<patch>`) consistent and attach the installer under the exact name above. Normal builds read `VERSION`; the installer build passes the same version explicitly. GitHub must provide the asset's `sha256:` digest.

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
- The first manual launch shows a quick guide; revisit it under **Quick start** in the tray. Dismissing it does not rewrite your preferences. Signing in with background startup enabled does not open the guide. The tray icon and tooltip distinguish whether the pointer is off, drawing, or passing clicks through.
- The overlay follows the current monitor. Its annotations reappear when you return to that monitor, until they fade or you turn the pointer off. **Undo** removes the latest stroke on the current monitor and can restore recently cleared ink for up to eight seconds. **Clear** affects the current monitor only. Use `Win+B` and the context-menu key to reach the TinyHand tray actions without activating the toolbar.
- Settings group appearance, controls, and general options. Preview a hand before saving, or select a favorite directly in the tray and find the rest under **Pointer → All pointers**. On a narrow display, use **More...** on the toolbar. In **Controls**, use **Record** to enter a shortcut; TinyHand's global shortcuts are paused during recording and resume when it ends. Language and custom hand imports or removals take effect immediately; other settings are saved with **Save**.
- Secure desktops (including UAC prompts) and exclusive fullscreen are not supported. Single-window sharing may omit the overlay.
- To import a custom hand, use a transparent PNG of one upright hand with a raised finger and a flat wrist. Leave transparent padding and do not draw a stick.

Hand and audio assets are reused under Kamran Ahmed's original [MIT license](../LICENSE).
