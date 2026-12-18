# TinyHand for Windows

English · [简体中文](README.zh-CN.md)

A tiny hand on a stick for pointing and drawing during presentations and screen recordings. Choose from 36 hands or a laser dot.

![Illustration of the TinyHand pointer and on-screen annotation](docs/preview.png)

**[Download the Windows 11 x64 installer](https://github.com/Li-Yanzhi/tinyhand-win/releases/latest/download/TinyHand.Win-Setup-x64.exe)**

Run the unsigned installer, then open **TinyHand** from the Start menu. Setup downloads the .NET 10 Desktop Runtime from Microsoft only if it is missing.

On startup, TinyHand checks GitHub for a newer stable release and downloads it in the background. The tray notification waits until the pointer is off. Open **Updates → Restart to update** and confirm to install.

| What | How |
|---|---|
| Toggle the pointer | `Ctrl+Alt+H` or click the tray icon |
| Tap or draw | Click to tap, or hold and drag to draw. Hold `Ctrl` to add an arrowhead. |
| Click the app underneath | Hold `Alt` or double-tap `Shift` to toggle pass-through |
| Undo, clear, or exit | Use **Undo** from the toolbar or tray; `Ctrl+Alt+X` clears ink on this screen; `Esc` turns the pointer off |

Right-click the tray icon for **Quick start**, **Settings**, and **Updates**. Share your **entire screen** if you want viewers to see the overlay.

[Build and automation](docs/usage.md) · [MIT License](LICENSE) · Based on [nilbuild/tinyhand](https://github.com/nilbuild/tinyhand)
