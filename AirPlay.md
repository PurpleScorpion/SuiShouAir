# 随手投屏 Air v1.0.0-beta.5 · iPhone 镜像测试版

本次在 Windows x64 上验证接收 iPhone / iPad 的画面和声音。使用流程见「iPhone 测试指南.txt」。这是供真机验证的测试包。请连同组件资料一起转交。

## 工作方式

- 只有点「开始接收」后，程序才会校验并展开独立接收组件，启动 UxPlay。接收端仅在当前用户的本次会话中运行。用户缓存位于 %LOCALAPPDATA%\SuiShouAir\AirPlay-1.73.7-103-pin1-frame1。
- 使用本次生成的名称和四位码。只在可信局域网中使用。Windows DNS-SD 发布 AirPlay 和 RAOP 服务。无需安装 Bonjour。程序不会修改系统防火墙、蓝牙设置或注册自启动。接收时局域网内的设备可发现此服务。
- 接收器自行创建视频窗口，负责音视频解码。随手投屏 Air 按进程和窗口跟踪状态。点击「结束投屏」、镜像断开或退出托盘时清理接收器。主窗口关闭时收进托盘。老板键只隐藏画面，不静音。
- 若无画面，先尝试手机主屏幕和本地照片，排除视频平台内容保护。系统需要支持 D3D11 视频输出。软件解码切换的是解码器，仍使用 D3D11 显示。网络需允许局域网设备互访和 mDNS 组播。
- 「蓝牙自检」检查 Windows BLE 外设角色及 HID 服务创建结果，不开启广播。诊断信息由用户主动复制，不含手机名称、蓝牙地址或输入内容。

## beta.5 投屏窗口反控（实验）

- Windows 用加密的 BLE HID 服务发送键盘和鼠标报告。保留相对鼠标（ID 1）和键盘（ID 2），增加绝对指针（ID 3）。绝对报告包含一个按钮字节及两个小端 16 位坐标，范围为 0～32767。报告 ID 位于 GATT 报告引用描述符。
- 开启广播后，在 iPhone 的辅助触控中选择这台电脑。Windows 管理系统配对，应用不自动接受配对请求。蓝牙目标和 AirPlay 来源独立，必须自行核对。只在识别到单个已配对且已订阅的设备后才允许手动开启输入，通知只发送到选定的订阅者。
- 默认使用绝对定位。接收端通过 `uxplay-frame.patch` 从 GStreamer 视频输出端取得画面宽高及像素宽高比，只将尺寸信息传给界面。按窗口客户区等比居中换算坐标，排除播放器添加的黑边。视频内容自带的黑边无法自动识别。未收到尺寸或手机未订阅绝对通道时，面板提示改用相对定位。
- 移动、点击前定位和滚轮前定位使用绝对坐标。按键和滚轮通过鼠标通道发送。按住拖动沿用同一鼠标通道的相对位移，拖动距离会受手机指针速度影响。切回相对模式后电脑光标隐藏并回中。输入仅在投屏控制层获得焦点时发送。
- Esc、投屏最小化、失焦和连接变化会暂停，清空待发队列并尝试松开键鼠。关闭反控面板、老板键隐藏、主窗口收进托盘或结束镜像会停止广播。系统配对记录仍会保留。
- 仅在可信环境中执行 `Check.exe ble`。此命令会短时开启、停止并重新开启真实蓝牙广播，不会自动配对或向手机发送按键。普通测试用内存模拟发送。用 `-Test -NoBroadcast` 构建后运行 `Check.exe pairing ble` 可一并验证 AirPlay 配对。这里的 `-NoBroadcast` 只模拟局域网服务注册。
- Windows 的服务创建和广播测试无法验证 iOS 是否会识别、配对、订阅或响应输入。请按「iPhone 测试指南.txt」用真机验证。

## 组件与构建

WPF 程序与本项目的 air-dnssd.c 按 MIT 授权。UxPlay 是独立的 GPL-3.0 接收进程。软件包随附其源代码、许可、Windows 构建脚本和组件版本清单。第三方组件不适用本项目的 MIT 授权。AirPlay 是 Apple 的商标，本项目与 Apple 无隶属关系。

- [UxPlay 1.73.7](https://github.com/FDH2/UxPlay/tree/v1.73.7) 和 [Windows 构建及源码](https://github.com/mbologna/uxplay-windows/releases/tag/v1.0.3%2Bup1.73.7)。构建时校验上游 ZIP、源码和 DNS-SD 头文件的 SHA-256，保留原运行库，仅替换 ZIP 中的 bin/uxplay.exe。GStreamer、GLib、FFmpeg、libplist、OpenSSL 等依赖的构建信息见 VERSIONS.txt、随附打包脚本和 [MSYS2 包源](https://github.com/msys2/MINGW-packages)。[GStreamer 源码](https://gitlab.freedesktop.org/gstreamer/gstreamer) · [GLib](https://gitlab.gnome.org/GNOME/glib) · [FFmpeg](https://ffmpeg.org/download.html) · [libplist](https://github.com/libimobiledevice/libplist) · [OpenSSL](https://github.com/openssl/openssl)。
- 本项目以独立组件实现 UxPlay 在 Windows 上需要的 DNS-SD 注册接口。编译命令为 `gcc -m64 -O2 -shared -Wall -Wextra -o dnssd.dll air-dnssd.c -lws2_32`。只用于接收器自己的 bin 目录，不能替换系统文件。
- 构建需要 Windows x64、Windows 运行时元数据、.NET Framework 4.8、PowerShell 7、Windows tar、Git 和 MSYS2 UCRT64。请先在 MSYS2 中安装 `mingw-w64-ucrt-x86_64-{gcc,libplist,openssl,glib2,gstreamer,gst-plugins-base}`，再把 UCRT64 的 bin 目录放在 PowerShell 的 PATH 首位。在项目根目录运行 `pwsh -File ./build.ps1 -Package`。若另选缓存目录，加 `-Cache 路径`。
- 使用同一缓存和 `-Test` 构建测试程序。运行 `Check.exe` 可验证界面和模拟窗口。`Check.exe receiver` 会短时启动真实接收端、检查服务注册并执行蓝牙自检，仅在可信网络运行，不会自动连接任何手机。

## beta.2 配对修复与回归

本版以 1.73.7 为基础，按上游 [验证数据长度修复](https://github.com/FDH2/UxPlay/commit/60e643008adb7bdd8eb324ada63dc766af041841)、[前导零处理](https://github.com/FDH2/UxPlay/commit/28ed70a9876fe3f5864479f4e0d07abe4678383a)、[偏移修正](https://github.com/FDH2/UxPlay/commit/9c7af37f01393ce28e659a76a4bf1c5a3ae2ac0a)和[会话检查](https://github.com/FDH2/UxPlay/commit/3c4fb2a0013acc627911c221c8f68f12e9ff32e9)移植相关改动。保留四位 PIN 验证。补丁与接收端同为 GPL-3.0。单独重建接收端时，在「AirPlay 组件资料」目录运行 `pwsh -File ./build-receiver.ps1 -Cache .`，首次会下载 dns_sd.h。

在 Python 3.13 虚拟环境中安装测试依赖，确保 python.exe 指向该环境。以下测试只向本机请求配对，以模拟注册替代局域网广播，接收端仍会短时监听 TCP。只在可信环境中运行。

```powershell
python -m pip install pyatv==0.18.0 srptools==1.0.1
pwsh -File ./build.ps1 -Test -NoBroadcast
.\.build\Check.exe pairing
```

测试覆盖错误码被拒、正确码重试、服务端响应、配对确认与重启后重新配对。正式包始终使用 Windows DNS-SD。手机端请另测设备发现、输入正确码后能否直接出画面、声音和断开重连。
