# TinyHand Windows 版

[English](README.md) · 简体中文

一只带杆的小手，方便你在演示和录屏时指点、画线。可选 36 款手型或激光点。

![TinyHand 手型指针与屏幕批注示意](docs/preview.png)

**[下载 Windows 11 x64 安装程序](https://github.com/Li-Yanzhi/tinyhand-win/releases/latest/download/TinyHand.Win-Setup-x64.exe)**

运行安装程序后，从开始菜单打开 **TinyHand**。安装程序尚未签名；只有系统缺少 .NET 10 桌面运行时时，才会从 Microsoft 下载。

启动后会自动检查 GitHub 上的最新稳定版，并在后台下载更新。下载完成后，托盘通知会等到指针关闭再显示。从**更新 → 重启以更新**确认后才会安装。

| 操作 | 用法 |
|---|---|
| 开关指针 | 按 `Ctrl+Alt+H` 或点击托盘图标 |
| 点击或画线 | 点击播放反馈，按住拖动可画线；画线时按住 `Ctrl` 添加箭头 |
| 点击底层应用 | 按住 `Alt` 临时穿透，或连按两次 `Shift` 切换穿透模式 |
| 撤销、清除或退出 | 从工具栏或托盘撤销，按 `Ctrl+Alt+X` 清除当前屏幕的批注，按 `Esc` 关闭指针 |

右键点击托盘图标可打开**快速入门**、**设置**和**更新**。屏幕共享时请选择**整个屏幕**，以便观众看到浮层。

[构建与自动化](docs/usage.md) · [MIT 许可证](LICENSE) · 基于 [nilbuild/tinyhand](https://github.com/nilbuild/tinyhand)
