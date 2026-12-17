# TinyHand for Windows

An independent Windows 11 port of [TinyHand](https://github.com/nilbuild/tinyhand): a tiny hand on a stick that points at things on your screen. It runs in the notification area and is meant for demos, screen recordings, and live presentations.

## Run it

Download [TinyHand.Win-win-x64.zip](https://github.com/Li-Yanzhi/tinyhand-win/releases/latest/download/TinyHand.Win-win-x64.zip), extract the whole archive, then launch `TinyHand.Win.exe`. Keep the `assets` folder next to the executable. The portable build is unsigned.

To build locally, install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows:

```powershell
dotnet run --project .\TinyHand.Win.csproj
dotnet run --project .\tests\TinyHand.Win.Tests.csproj -c Release
dotnet publish .\TinyHand.Win.csproj -c Release -r win-x64 --self-contained -o .\artifacts\win-x64
```

## Controls

| Action | Default |
|---|---|
| Turn the pointer on/off | Click the TinyHand notification icon or press `Ctrl+Alt+H` |
| Tap without clicking the underlying app | Click while the pointer is on |
| Draw on the screen | Hold and drag the left mouse button |
| Add an arrowhead | Hold `Ctrl` while drawing |
| Interact with the underlying app | Hold `Alt` (Windows still delivers the modifier), or tap `Shift` twice to toggle click-through |
| Clear ink | `Ctrl+Alt+X` |
| Turn off the pointer and clear ink | `Esc` |
| Open Settings or quit | Right-click the TinyHand notification icon |

The toolbar appears briefly when the pointer turns on and reappears near the bottom of the current monitor. Use it to change pinned styles, mute, clear, or exit. The tray menu lists all 36 hand styles and the laser dot. Settings include shortcut editing, pinning, pointer size, stick shadow, drawing color and fade, 15 tap sounds, sign-in startup, and transparent PNG import. A custom PNG should contain a single upright hand with a raised finger and a flat wrist; leave transparent padding and do not draw a stick.

## Automation

From PowerShell you can run `.\TinyHand.Win.exe "tinyhand://toggle"`, even when the app is already running. Enable **Register tinyhand:// links** in Settings if you also want to use `Start-Process "tinyhand://toggle"` or open those links from another app.

- `tinyhand://on`, `tinyhand://off`, `tinyhand://toggle`, and `tinyhand://clear`
- `tinyhand://style/<id>` selects a pointer and turns it on, for example `tinyhand://style/laser`
- `tinyhand://sound/on`, `tinyhand://sound/off`, and `tinyhand://sound/toggle`

`%LOCALAPPDATA%\TinyHand.Win\state.json` exposes `pid`, `active`, `style`, `soundOn`, and `styles` (each with `id`, `name`, and `type`). The app removes the file when it exits normally; check `pid` before relying on a file that survived a crash. Preferences and imported hands are stored in the same folder. Disable sign-in startup and URL registration before deleting the portable app if you enabled either.

## Windows differences

- The normal Windows cursor stays visible. TinyHand does not replace system cursors, need administrator rights, upload input, or record keystrokes or clicks. Interception is active during presentation; captured button releases are drained when leaving presentation.
- Like the macOS app, the overlay follows the current monitor and clears the drawing when you cross to another monitor. Secure desktops (including UAC prompts) and exclusive fullscreen are not supported. Share the **entire display** if you need viewers to see the overlay; sharing only another application's window can omit it.
- There's no Sparkle updater or built-in prompt generation. Download published builds from [GitHub Releases](https://github.com/Li-Yanzhi/tinyhand-win/releases). Custom images are loaded from local files.

For native smoke checks on a Windows desktop, run `dotnet run --project .\tests\TinyHand.Win.Tests.csproj -c Release -- --desktop`. It creates an off-screen overlay, exercises drawing and rendering, and installs the hooks with interception disabled. For interactive checks, try tapping a button in another application with the pointer on (the button should not activate), repeat while holding `Alt` or with click-through enabled, check `Esc` restores ordinary clicks, and test monitors with different scaling and the screen-sharing app you use.

## Credits and license

Based on [nilbuild/tinyhand](https://github.com/nilbuild/tinyhand/tree/69c5afc08f010a51f0b4154158d73f91d30508ae) by Kamran Ahmed. Hand and audio assets are reused under the original [MIT license](LICENSE); the original notice is retained.
