# 随手投屏 Air

在 Windows 电脑上接收 iPhone 或 iPad 的「屏幕镜像」。手机使用系统自带的控制中心，无需安装 App。

**当前测试版 v1.0.0-beta.2** · Windows 10 / 11 x64 · .NET Framework 4.8

[下载 Windows 便携包](https://github.com/PurpleScorpion/SuiShouAir/releases/download/v1.0.0-beta.2/SuiShouAir-v1.0.0-beta.2-win-x64.zip) · [查看便携版目录](./便携版/) · [测试指南](./iPhone%20测试指南.txt) · [反馈问题](https://github.com/PurpleScorpion/SuiShouAir/issues)

> 修复了四位码正确仍反复要求输入的问题，输错后可直接重试。已用本机协议客户端验证配对和重连。仍需 iPhone / iPad 真机确认设备发现、连接、音画同步和旋转。当前仅提供镜像接收，暂不支持键鼠反控。

![随手投屏 Air v1.0.0-beta.2 的接收首页](docs/home.png)

## 第一次投屏

1. 完整解压 ZIP，打开「便携版」里的 **随手投屏 Air v1.0.0-beta.2.exe**。也可以下载仓库 ZIP，直接使用其中的「便携版」文件夹。
2. 手机与电脑连到同一可信局域网。电脑可以使用网线。点击 **开始接收**，等电脑显示接收名称和四位验证码。
3. 在 iPhone 或 iPad 的控制中心点 **屏幕镜像**（两个重叠的矩形），选择与电脑显示一致的 `SuiShouAir-xxxx`，按提示输入验证码。
4. 先试照片和自己拍的有声视频，再试横竖屏切换、断开和重连。结束后在手机点 **停止镜像**，或从电脑托盘停止接收。

首次接收时程序会把内置组件解压到 `%LOCALAPPDATA%\SuiShouAir`。建议预留 300 MB 空间。只在可信专用网络使用。若安全软件报警，请停止运行并记录提示。

## 使用提示

- **投屏置顶** 可以在连接前开启，也可以在投屏中切换。关闭主窗口会收进托盘，右键托盘图标可完全退出。
- **老板键** 默认为 Alt+Q，首次启动遇到占用会尝试 Ctrl+Alt+Q。看右上角的实际按键，点击即可修改。隐藏窗口时声音仍可播放。
- **黑屏或无声** 可以先换到主屏幕或照片。部分应用会限制镜像。停止接收后可切换软件解码或电脑声音，再重新接收。
- **蓝牙自检** 只检查电脑的 BLE 外设能力和 HID 服务创建结果，无需蓝牙配对。自检通过也不能证明可以控制手机。
- **复制诊断信息** 可用于反馈问题。请补充机型、系统版本、失败步骤，并检查内容后再发送。无需提供验证码或个人照片。程序不会自动上传诊断信息。

## 从源码构建

Windows x64 需具备 .NET Framework 4.8、Windows 运行时元数据、PowerShell 7、tar、Git 和 MSYS2 UCRT64 工具链。依赖和操作步骤见[构建说明](AirPlay.md)。构建时核对上游文件 SHA-256，应用随附补丁并编译 UxPlay，默认输出到 `.build`。

```powershell
pwsh -File ./build.ps1 -Package
pwsh -File ./build.ps1 -Test
.\.build\Check.exe
```

在可信网络上执行 `.\.build\Check.exe receiver` 可额外启动真实接收服务并运行蓝牙自检。测试无需连接手机。详见 [接收端与构建说明](AirPlay.md)。

## 许可

本项目原创代码使用 [MIT 许可证](LICENSE)。独立运行的 UxPlay 使用 GPL-3.0，随包提供其源码、许可和 Windows 构建资料。其他组件保留各自许可，详见 [第三方声明](第三方声明.txt)。转发时请保留完整便携包。

AirPlay 是 Apple Inc. 的商标。本项目由社区独立开发，与 Apple 无隶属关系。
