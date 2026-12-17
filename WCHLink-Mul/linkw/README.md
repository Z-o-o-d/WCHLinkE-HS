# WCH-LinkW 无线调试（实验版）

LinkE 和 LinkW 共用 `WCHLink-Mul` 工程。用 `-Board` 选择板型，调试协议在连接目标时再选择。

> **实板验证范围**　已通过 WCHISPStudio 原厂界面完整 HEX 写入和校验、原厂 IAP 应用写入、启动、USB FS 复合设备枚举、HID 状态读取和 OpenOCD 有线 SWD、JTAG 接口初始化。USB 串口已测试打开和切换 11 档波特率。已在 Windows 完成 LinkW 蓝牙配对、加密读取 ID、保存绑定，使用独立日志 HID 验证了配对事件。在 HPM 上读到 JTAG TAP `0x1000563D`、DTMCS `0x00007071` 和芯片 ID `0x11708141`。USB 和蓝牙同时在线时，已交替读取 JTAG 并验证调试口互斥。串口物理回环和无线烧写仍待验证。原厂固件及 ISP 模式不能使用下述 BLE 服务。

## 下载发布版

使用 [Windows 整包](https://github.com/Z-o-o-d/WCHLinkE-HS/releases/latest/download/LinkE-HS-Windows.zip) 时请完整解压，保留 `LinkW/LinkW-BLE.bin`、`LinkW/VERSION` 和 `LinkW/SHA256SUMS`。在根目录执行 `.\linkectl.exe ble verify` 可离线检查版本、文件头和 SHA-256。打开 **LinkE-GUI → 探针维护 → 下载器管理**，核对型号和待写版本后更新。

[单独下载 LinkW-BLE.bin](https://github.com/Z-o-o-d/WCHLinkE-HS/releases/latest/download/LinkW-BLE.bin) 适用于原厂引导的在线升级。可对照同一 [Release](https://github.com/Z-o-o-d/WCHLinkE-HS/releases/latest) 的 `SHA256SUMS` 核验。这个 BIN 从 `0x2000` 开始运行。需要从地址零烧录时，请用原厂引导在本地生成完整 HEX。

## 选择板型

GitHub Actions 与 LinkE 使用同一正式版本号。本地版本为 `local年月日时分秒`。从仓库根目录运行 PowerShell。默认工具链是 MounRiver Studio 3 的 RISC-V GCC 12，芯片 SDK 已放入 `WCHLink-Mul/vendor`。

```powershell
.\WCHLink-Mul\build.ps1 -Board LinkE
.\WCHLink-Mul\build.ps1 -Board LinkW
```

| 板型 | USB | 生成文件 |
| --- | --- | --- |
| LinkE · CH32V305（默认） | HS、串口 | `dist/LinkE-HS.bin` |
| LinkW · CH32V208 | FS、串口、蓝牙调试 | `dist/LinkW/LinkW-BLE.bin` |

## 选择烧录方式

| 目的 | 在 GUI 中选择 | 文件 |
| --- | --- | --- |
| 更新已有原厂引导的 LinkW，保留读保护 | 探针维护 → 下载器管理 | `LinkW-BLE.bin` |
| 给未保护的 LinkW 恢复引导及应用 | 探针维护 → USB ISP | `LinkW-BLE-CH32V208-WCHISP.hex` |

### 用 WCHISPStudio 写入完整 HEX

在 **探针维护 → USB ISP** 点 **LinkW 烧录指引**，可边看步骤边操作 **原厂工具**。点 **复制 HEX 路径** 可将完整路径粘贴到 WCHISPStudio 的文件选择框。

1. **进入 BOOT。** 按住 BOOT 接入 USB 后松开。只让一只下载器进入 BOOT。
2. **先点「一键烧录」。** 默认出厂版和官方原装版操作相同。核对芯片、UID 和固件版本后确认写入。校验成功直接到第 5 步。
3. **仅在提示读保护时处理。** 官方原装版可能开启读保护。在原厂工具中选择 `CH32V208GBU` 和 USB，搜索并核对 UID，再点 **解除代码保护**。**解除保护会整片擦除**，需要保留保护请使用原厂 IAP。其他报错请检查日志。
4. **解除成功后重插。** 拔下 USB，按住 BOOT 重新插入后松开，再点 **一键烧录** 并核对同一 UID。如果原厂命令行先报告解除成功再报告代码 5，重插后在 WCHISPStudio 中重新搜索并选中同一 UID。只选 `LinkW-BLE-CH32V208-WCHISP.hex`，点击 **下载**，等待编程和校验均成功。
5. **成功后不要拔插。** 保持 USB 连接和供电。LinkW 首次启动会解压固件，电脑暂时看不到探针属于正常现象。等待 LinkE-GUI 显示探针 ID 和 COM 口后核对固件版本。

> 若命令行报 `Deprotect succeed` 后跟 `Code 5`，仅表示复位后未找到设备，不能认定烧录成功。按第 4 步重插，用原厂界面继续完成下载和校验。

<details>
<summary>本地导入原厂工具与编译 HEX</summary>

1. 在仓库根目录运行 `.\PCSoftware\package-wch.ps1 -IspOnly`，从本机 MounRiver Studio 导入 WCHISPStudio。非默认安装位置可指定 `-Isp`，指向包含 `WchIspStudio.exe` 的目录。
2. 编译时默认读取 `dist/WCH/WCH-LinkUtility/Firmware_Link` 或本机 MounRiver 的 `SWDTool/default/Firmware_Link`。可用 `-FactoryDir` 指定目录，或用 `-AppOnly` 仅构建 BIN。生成 HEX 需要 Python 3 和匹配的原厂在线、离线文件。脚本校验前 8 KiB 引导程序并从 `0x2000` 放置新应用，保留地址间隔。

</details>

## 使用原厂在线更新布局

LinkW 的原厂在线升级使用应用文件 `dist/LinkW/LinkW-BLE.bin`。版本号与校验值保存在同目录的 `VERSION` 和 `SHA256SUMS`。上版的 `LinkW-Radio.bin` 已停用。编译使用 Python 3 标准库的 lzma 模块。

> [!WARNING]
> **写入校验后再检查启动。** 等待 Windows 安装复合设备，在 `dist` 目录运行 `.\linkectl.exe list`，确认显示探针 ID、COM 口和新版本。运行 `.\linkectl.exe read 探针ID`，确认显示 `USB FS`。绿灯慢闪表示有线接口已就绪。

### 准备独立工具目录

在仓库根目录运行。需要已有 `dist/WCH/WCH-LinkUtility`，也可以通过 `-Utility` 指定原厂目录。

```powershell
.\WCHLink-Mul\linkw\stage-wch.ps1
```

脚本核对原厂整包与在线应用之间的 8 KiB 偏移，校验自研应用并在 `dist/LinkW-WCH-版本号/` 创建专用副本。只替换副本中的 `Firmware_Link/FIRMWARE_CH32V208.bin`，不启动软件，不写设备。工具本身、原厂版本提示和离线恢复整包均保留原样，实际应用版本请以 `READ-ME-FIRST.txt` 为准。

- 该文件仅供 **LinkW 在线应用更新** 适配验证。不要在目标 MCU 下载框中选择它，不要从地址 0 写入，不要用 LinkE 的升级按钮。
- 原厂在线更新流程见 [WCH-Link 使用说明第 6.2 节](../../WCH-LinkUserManual.pdf#page=14)。看到 ROM ISP（1A86:55E0）、解除读保护、全片擦除或目标 MCU 写入提示时应停止。
- 应用从 `0x2000` 启动，保留低 8 KiB 原厂引导区与 `0x1E000–0x1FFFF` 设置区。应用启动时先校验扩展区，内容不匹配时从 `0x20000` 开始按页展开代码，逐页比对并校验整体 CRC32。解压由应用执行，无需修改原厂引导。展开会覆盖扩展区中相应的用户 Flash 页。
- 无线版支持 USB CDC 串口，暂不支持蓝牙串口透传或通过蓝牙控制电源与 RST。

### 区分三种 USB 模式

| 设备标识 | 含义 |
| --- | --- |
| `1A86:8010` | 原厂 RV 运行模式，需查询型号确认 LinkW |
| `4348:55E0` | 原厂在线 IAP。LinkE 和 LinkW 共用这一标识，写入前核对板型与端口 |
| `1A86:55E0` | 芯片 ROM ISP。保持读保护时不要在此模式写入 |

已运行 LinkW-BLE 时，选择 **探针维护 → 下载器管理**，核对当前版本和待写版本。将 `LinkW-BLE.bin`、`VERSION` 和 `SHA256SUMS` 放入程序旁的 `LinkW` 目录。点击 **写入探针固件** 并确认，程序会自动进入 IAP 并校验写入内容。保持 USB 连接，完成后刷新。只有 LinkE 提供原厂恢复菜单。若启动程序时探针已在 IAP，无法通过共享 USB 标识判定型号，请勿把 LinkE 固件写入 LinkW。

自研应用已枚举时，可用 `linkectl ble iap ID` 请求进入原厂 IAP。应用未正常启动时，断开全部供电 5 秒，按住 ModeS 插入 USB，看到蓝灯闪烁后松开。不要按 BOOT。只有确认设备变为 `4348:55E0` 后才能按在线 IAP 路径处理。

### 离线检查

编译后在 `WCHLink-Mul/linkw` 目录执行。第一项需要本机 GCC，第二项需要 Python 的 unicorn 和 pyelftools。两项都不会访问下载器。

```powershell
gcc -O2 -fno-strict-aliasing tests/expand.c -o build/test-expand.exe
.\build\test-expand.exe build/prefix.bin build/body.bin build/packed.bin
python tests/startup.py
```

C 测试覆盖损坏输入、中断续写和重启。RISC-V 测试执行实际应用入口至芯片专用 CSR 初始化之前，检查写入范围、展开内容和 RAM 初始化。模拟中 Flash 控制器按普通内存处理。检查实物时请另外核对 USB 枚举和蓝牙连接。

## 使用 USB 串口

用 USB 数据线接电脑，按探针 ID 找到对应 COM 口。串口与 CMSIS-DAP 共用 USB 复合设备，独立控制高阻。蓝牙独立供电模式不提供 COM 口。

| LinkW 引脚 | 接目标板 |
| --- | --- |
| JP1 1 · RX（PA3） | TX |
| JP1 3 · TX（PA2） | RX |
| JP1 6 · GND | GND |

默认 115200、8N1。固件接受 1200 至 3000000 波特，实际可靠速率待实测。使用前关闭“串口高阻”。做回环时先断开目标板串口，仅短接下载器 JP1 的 1、3 脚。引脚位置见 [原理图第 4 页](../../WCH-LinkSCH.pdf#page=4)。

如需复测有线接口，关闭串口终端，在项目根目录执行下列命令。把示例 ID 换成要测的 LinkW。测试并发执行 300 次 HID 状态读取和 110 次串口参数切换，结束时设为 115200、8N1，全程不发送串口数据。

```powershell
New-Item -ItemType Directory -Force PCSoftware/build | Out-Null
$cs="$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
& $cs /nologo /platform:x86 /r:dist\LinkE.dll /out:PCSoftware\build\LinkWiredTest.exe PCSoftware\tests\LinkWiredTest.cs
if($LASTEXITCODE){throw 'compile'}
Copy-Item dist/LinkE.dll PCSoftware/build -Force
& ./PCSoftware/build/LinkWiredTest.exe ABCDEF1234
```

## 下载器日志

接入 USB 后，在主窗口选中 LinkW，点右上角 **下载器日志**。保持窗口打开，再到 **探针维护 → 蓝牙** 配对。检查配对结束和保存绑定两条事件是否均为 `0x00`。连接断开时可查看 BLE 原因码。日志使用独立 HID，不占用 COM 口，切换到独立供电后停止接收。

## 配对和重连

编译 Windows 工具需要 .NET SDK、.NET Framework 4.7.2 开发包、Windows SDK，以及用于 OpenOCD 的 CMake、Ninja 和 MinGW-w64。

```powershell
.\PCSoftware\build-host.ps1
.\Openocd\build-windows.ps1
Set-Location .\dist
.\linkectl.exe ble isp
```

最后一条只读取 ISP 芯片信息。**ISP UID 和运行固件显示的 10 位探针 ID 不通用。** 以下命令均在 `dist` 下运行。

### 首次配对

1. 开启电脑蓝牙，用 **USB 数据线** 连接运行 LinkW-BLE 固件的探针，在 `LinkE-GUI.exe` 顶部选中它。
2. 在 **探针维护 → 蓝牙** 核对 ID 和蓝牙地址，确认配对。**自动配对** 默认关闭，点 **USB 配对** 可手动发起。开启后选中未配对的 USB LinkW 时提示确认。请保持 USB 连接，直到程序验证蓝牙返回的 ID 并将记录保存到当前 Windows 用户。
3. 以后在顶部列表或蓝牙页都能选中已保存的 LinkW，包括离线的设备。两处选择同步，同一只探针只列一次。顶部下拉框把在线设备列在虚线上方，离线设备以灰色显示在下方。USB 标识右边的蓝牙标识连上后为绿色，断开后为灰色。

### 连接和断开

**遗忘单只设备**　先结束这只下载器的调试，在 **探针维护 → 蓝牙** 选中它，点击 **遗忘**，核对 ID 和地址后确认。程序会关闭该设备的 TCP 和蓝牙，移除 Windows 配对及本机绑定，保留历史和端口。重新配对需要 USB。若由独立 CLI 管理，先退出该会话。取消配对失败时，请在 Windows 蓝牙设置中移除对应地址后重试。

**以 Windows 配对为准。** 在 Windows 删除设备后，GUI 停止重连。USB 仍连接时显示未配对，拔掉 USB 后保留灰色历史记录。Windows 已配对但缺少本机核对记录时，接入 USB 后点击 **USB 核对**。新版固件仅在收到有线配对指令后开放 30 秒，配对成功或 USB 断开后关闭。重新配对不主动清除旧绑定。

GUI 启动后会连接所有已核对的 LinkW，并在运行期间保持连接。切换选择只改变当前操作对象。USB 和蓝牙 TCP 可以同时在线。点击顶部 **设备监视** 可批量查看连接、信号和端口。

| 蓝牙状态 | 操作 |
| --- | --- |
| 已连接 | 点 **断开** 仅断开所选 LinkW，保留配对记录。该设备的 TCP 服务也会停止 |
| 已断开 | 点 **连接** 恢复自动重连。下次启动 GUI 也会重新连接 |
| 连接中 / 离线 | 检查探针供电和电脑蓝牙。程序会自动重试，可点 **取消** 或 **暂停重连** |
| 需重新配对 | 用 USB 数据线接入原探针，核对 ID 和地址，点 **USB 配对** |

**无线调试**　蓝牙连接成功后默认自动启动 TCP 服务。各探针按 ID 记住端口，新设备从 `4441` 起分配。关闭自动启动时请点 **启动服务**。等端口显示监听后即可连接 OpenOCD。USB 线可以一直插着。在 **目标 MCU** 选好接口，分别点 **USB 读取** 或 **蓝牙读取** 即可核对两路。停止服务会保留蓝牙连接。GUI 和 CLI 只需启动一处服务。

**连接质量**　新版 LinkW 通过加密 GATT 返回最近的 RSSI，主界面、批量监视器和 `linkectl status` 都能查看。若固件不支持或数据过期，信号栏显示横线。重传次数统计当前蓝牙连接中的额外尝试。

上位机使用带确认的 GATT 写入。新版固件按事务序号、偏移和内容判断重复分片。写入未确认时最多重试两次。回复丢失时，主机发送序号和请求的 CRC16，让探针重发缓存的回复，最多两次。超限后结束本次调试，先确认目标状态再继续。断线或切换 USB 后不自动重做上一次命令。旧固件没有应用层重传功能。

**同时在线时怎么用**　选择 USB 或蓝牙建立调试会话。第一个接通调试口的客户端使用引脚，另一路仍可保持连接。更换调试通道时先退出原来的 OpenOCD。插拔 USB 不会让蓝牙会话自动切换通道。要保持无线调试，拔线时探针和目标板都要持续供电。探针掉电重启后，GUI 会重新连接，需要重启调试客户端。旧版固件在 USB 在线时会拒绝蓝牙调试命令，请先同步更新探针和上位机。

也可以只使用 CLI。将下方示例 ID 换成 `ble list` 列出的 USB 探针 ID。

```powershell
.\linkectl.exe ble list
.\linkectl.exe ble pair ABCDEF1234
.\linkectl.exe ble
```

最后一条会列出已绑定设备。输入序号或 ID 后，等待蓝牙连上并开始监听。按 Ctrl+C 停止。也可以按需单独运行以下命令。

| 操作 | 命令 |
| --- | --- |
| 指定探针和本机 TCP 端口 | `.\linkectl.exe ble serve ABCDEF1234 4441` |
| 通过蓝牙读取 JTAG ID | `.\linkectl.exe ble detect ABCDEF1234 JTAG` |
| 遗忘单只设备，保留连接历史和端口 | `.\linkectl.exe ble forget ABCDEF1234 --yes` |
| 只连接蓝牙 | `.\linkectl.exe ble connect ABCDEF1234` |
| 蓝灯三闪定位 5 秒 | `.\linkectl.exe ble locate ABCDEF1234 3 5` |

## 用 OpenOCD 访问探针

保持 GUI 的 **蓝牙** 服务或 `linkectl ble` 运行。看到 `127.0.0.1:4441` 开始监听后，在另一个终端进入 `dist`，按目标选择一条。GUI 或 CLI 把本机 OpenOCD 的 CMSIS-DAP 请求通过 BLE 转发给选中的探针。每个端口同时只接收一个调试客户端。

```powershell
# JTAG 扫描链
.\OpenOCD\openocd.exe -c "set LINKW_PORT 4441" -f linke.cfg -c "init; scan_chain; shutdown"

# ARM-SWD 读取 ID
.\OpenOCD\openocd.exe -c "set LINKW_PORT 4441" -f arm-id.cfg -c "init; arm_ids; shutdown"

# WCH-SDI，适用于 CH32H417
.\OpenOCD\openocd.exe -c "set LINKW_PORT 4441" -f wch-sdi.cfg -c "init; wch_chip_id; shutdown"
```

更换端口时同步修改 `LINKW_PORT`。走 USB 时去掉 `-c "set LINKW_PORT 4441"`，多只 USB 探针可加 `-c "adapter serial ABCDEF1234"` 指定设备。使用自己的目标配置时，JTAG 选择 `linke.cfg`，ARM-SWD 选择 `swd.cfg`。

## 指示灯

| 绿灯 | 含义 |
| --- | --- |
| 慢闪，亮灭各 1 秒 | USB 已枚举，蓝牙未连接 |
| 每秒单闪 | 蓝牙已连接 |
| 每秒双闪 | 本机 TCP 服务已监听 |
| 常亮 | TCP 客户端已连接 |
| 熄灭 | 无 USB 数据连接且蓝牙未连接 |

TCP 状态超过 3 秒未刷新且蓝牙仍连接时，绿灯回到单闪。蓝灯沿用 LinkE 的调试和定位逻辑，支持单闪、双闪、三闪。定位命令每 200 ms 发送一次，停止 1 秒后恢复调试指示。
