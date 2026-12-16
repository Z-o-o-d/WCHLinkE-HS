# OpenOCD Windows x64 子项目

从本目录即可构建。源码、Jim Tcl、四个 USB 相关库和 Windows 编译配置已纳入 Git，未使用 submodule。CMake 不联网下载依赖。首次构建需要本机提供 64 位 MinGW-w64 GCC、CMake 3.20 或更新版本、Ninja、Python 3 和 PowerShell 7。

## 构建与检查

```powershell
# 当前目录为 Openocd
.\build-windows.ps1 -Destination .\build\release
# 临时指定编译器和并发数
.\build-windows.ps1 -Gcc C:\msys64\mingw64\bin\gcc.exe -Jobs 6
# 复查已解压的发行包
.\test-windows.ps1 -Directory ..\dist\OpenOCD
```

默认安装到主项目的 `dist/OpenOCD`。中间文件在 `Openocd/build`，后续编译由 Ninja 按需更新。部署时保留 EXE、四个 DLL、scripts 和许可证目录。检查脚本会从 PATH 移除开发工具，加载 CMSIS-DAP USB bulk、注册 hpm_xpi 测试 Flash bank，并用 [接口基准表](windows/adapters.txt) 比较全部 28 个适配器和传输模式。此过程不连接目标板。通过检查表示驱动已编入且能注册，各种探针仍需各自的硬件验证。

## 固定的源码版本

| 目录 | 版本与来源 | 用途 |
| --- | --- | --- |
| [source](source/) | [WCHLinkExHPM 6f65b9c](https://github.com/Z-o-o-d/WCHLinkExHPM/tree/6f65b9c192a7c929b771d83f43cbeb42a0984d7d)，基于 OpenOCD 0.12.0+dev | HPM XPI、CH347、CMSIS-DAP 和其他适配器 |
| [source/jimtcl](source/jimtcl/) | [Jim Tcl f160866](https://github.com/msteveb/jimtcl/tree/f160866171457474f7c4d6ccda70f9b77524407e) | 内置脚本解释器 |
| [third_party/libusb](third_party/libusb/) | [libusb 1.0.28](https://github.com/libusb/libusb/tree/v1.0.28) | USB 通信 |
| [third_party/hidapi](third_party/hidapi/) | [HIDAPI 0.15.0](https://github.com/libusb/hidapi/tree/hidapi-0.15.0) | HID 通信 |
| [third_party/libftdi](third_party/libftdi/) | [libftdi 1.5](https://www.intra2net.com/en/developer/libftdi/download.php) | FTDI 设备 |
| [third_party/libjaylink](third_party/libjaylink/) | [libjaylink 0.4.0](https://gitlab.zapb.de/libjaylink/libjaylink/-/tree/0.4.0) | J-Link 通信 |

本项目保留已验证的 HPM 分支。官方 v0.12.0 缺少这套 hpm_xpi Flash 驱动和 CH347 适配器。当前 Windows 构建使用 [CMakeLists.txt](CMakeLists.txt) 以及 [Windows 配置](windows/)，源文件列表来自已通过测试的 MinGW 构建。内置 Tcl 脚本在编译时从源文件生成。保留上游许可证，去除了无关的示例二进制、嵌套 CI 和预编译镜像。ULINK 和 ANGIE 等需要额外设备固件的适配器仍可能需要自行提供相应文件。

[hpm/soc](hpm/soc/) 收录 HPM SDK v1.12.1 中本板所需的 4 个 Tcl 配置文件，保留 [HPMicro BSD-3-Clause 许可](hpm/LICENSE)。

## 维护

升级源码时同时复核 [源文件列表](windows/sources.cmake)、[OpenOCD 配置](windows/openocd/config.h)、Jim Tcl 的静态扩展和各库版本。版本固定在当前主仓库提交内，构建不跟踪上游分支。默认保留原有的 28 个适配器配置，变更驱动集合时须复核测试基准。项目的接口和板卡配置保存在本目录顶层，通用 Tcl 配置位于 source/tcl。
