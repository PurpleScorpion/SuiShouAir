# 随手投屏 Air v1.0.0-beta.1 · iPhone 镜像测试版

本次在 Windows x64 上验证接收 iPhone / iPad 的画面和声音。使用流程见「iPhone 测试指南.txt」。这是供真机验证的测试包。请连同组件资料一起转交。

## 工作方式

- 只有点「开始接收」后，程序才会校验并展开独立接收组件，启动 UxPlay。接收端仅在当前用户的本次会话中运行。用户缓存位于 %LOCALAPPDATA%\SuiShouAir\AirPlay-1.73.7-103。
- 使用本次生成的名称和四位码。只在可信局域网中使用。Windows DNS-SD 发布 AirPlay 和 RAOP 服务。无需安装 Bonjour。程序不会修改系统防火墙、蓝牙设置或注册自启动。接收时局域网内的设备可发现此服务。
- 接收器自行创建视频窗口，负责音视频解码。随手投屏 Air 按进程和窗口跟踪状态。点击「结束投屏」、镜像断开或退出托盘时清理接收器。主窗口关闭时收进托盘。老板键只隐藏画面，不静音。
- 若无画面，先尝试手机主屏幕和本地照片，排除视频平台内容保护。系统需要支持 D3D11 视频输出。软件解码切换的是解码器，仍使用 D3D11 显示。网络需允许局域网设备互访和 mDNS 组播。
- 蓝牙自检只在手动点击时检查 Windows BLE 外设角色与 HID 服务对象创建结果。没有启动广播、读写手机或实现反向控制。诊断信息由用户主动复制，不会自动上报。
- 此版本不支持 iPhone 键鼠映射、反向点按或手机息屏。iPhone 实际连接、声音、旋转与断线恢复需要真机确认。

## 组件与构建

WPF 程序与本项目的 air-dnssd.c 按 MIT 授权。UxPlay 是独立的 GPL-3.0 接收进程。软件包随附其源代码、许可、Windows 构建脚本和组件版本清单。第三方组件不适用本项目的 MIT 授权。AirPlay 是 Apple 的商标，本项目与 Apple 无隶属关系。

- [UxPlay 1.73.7](https://github.com/FDH2/UxPlay/tree/v1.73.7) 和 [Windows 构建及源码](https://github.com/mbologna/uxplay-windows/releases/tag/v1.0.3%2Bup1.73.7)。Windows 包未经修改，构建时校验 SHA-256。GStreamer、GLib、FFmpeg、libplist、OpenSSL 等依赖的构建信息见 VERSIONS.txt、随附打包脚本和 [MSYS2 包源](https://github.com/msys2/MINGW-packages)。[GStreamer 源码](https://gitlab.freedesktop.org/gstreamer/gstreamer) · [GLib](https://gitlab.gnome.org/GNOME/glib) · [FFmpeg](https://ffmpeg.org/download.html) · [libplist](https://github.com/libimobiledevice/libplist) · [OpenSSL](https://github.com/openssl/openssl)。
- 本项目以独立组件实现 UxPlay 在 Windows 上需要的 DNS-SD 注册接口。编译命令为 `gcc -m64 -O2 -shared -Wall -Wextra -o dnssd.dll air-dnssd.c -lws2_32`。只用于接收器自己的 bin 目录，不能替换系统文件。
- 构建需要 Windows x64、Windows 运行时元数据、.NET Framework 4.8、PowerShell 7、Windows tar 和 x64 GCC。在项目根目录运行 `pwsh -File ./build.ps1 -Package`。若另选缓存目录，加 `-Cache 路径`。
- 使用同一缓存和 `-Test` 构建测试程序。运行 `Check.exe` 可验证界面和模拟窗口。`Check.exe receiver` 会短时启动真实接收端、检查服务注册并执行蓝牙自检，仅在可信网络运行，不会自动连接任何手机。
