# LinkE-HS

适用于本次实测的 WCH-LinkE R0-1v3（CH32V305）。保留 WCH 原厂 IAP，替换应用固件。电脑端包含 C# 图形切换器、命令行和 x86 .NET Framework 类库。

项目资料和源码入口为 [Z-o-o-d/WCHLinkE-HS](https://github.com/Z-o-o-d/WCHLinkE-HS)。首次使用可直接看[刷固件](#给下载器刷固件)和[电源设置](#电源和-rst)。

## 从 USB 找到项目资料

自研固件使用 USB `1209:0001`。工具可读取标准字符串描述符获取项目链接和功能列表，无需进入 IAP、打开串口或访问目标 MCU。识别同型号的不同探针请用序列号。

| USB 字段 | 返回内容 |
| --- | --- |
| iManufacturer | `LinkE-HS \| Docs: https://github.com/Z-o-o-d/WCHLinkE-HS` |
| iProduct | `LinkE-HS CMSIS-DAP` |
| iSerialNumber | 从探针芯片 UID 生成的 10 位 ID |
| iConfiguration | `CMSIS-DAP v2 / SWD / JTAG / WCH-SDI / UART / HID Power + RST` |

Windows 下的 HID 枚举也能读到厂商字段。Linux 可用 `lsusb -v -d 1209:0001`。本项目提供[描述符检查脚本](PCSoftware/tests/usb_descriptors.py)，使用 Python、pyusb 和 libusb-package。关闭占用调试接口的软件后，运行 `python PCSoftware/tests/usb_descriptors.py --id AEDF581EB6`，将 ID 换成本机的探针序列号。脚本会校验短请求和跨 64 字节数据包的完整响应。

## 目录说明

日常使用直接打开 [dist/LinkE-Switcher.exe](dist/LinkE-Switcher.exe)。命令行使用 [dist/linkectl.exe](dist/linkectl.exe)。以下示例从仓库根目录运行。

| 目录 | 用途 | 常用入口 |
| --- | --- | --- |
| [Openocd](Openocd/) | OpenOCD 接口配置、HPM5E31 板级配置和烧录脚本 | [JTAG](Openocd/linke.cfg)、[SWD](Openocd/swd.cfg)、[WCH SDI](Openocd/wch-sdi.cfg)、[HPM 烧录](Openocd/flash-hpm5e31.ps1) |
| [WCHLink-Mul](WCHLink-Mul/) | 下载器固件。src 下有启动代码、USB、调试协议、电源、复位和 CMSIS-DAP 源码 | [编译固件](WCHLink-Mul/build.ps1) |
| [PCSoftware](PCSoftware/) | C# 上位机。src 下有图形界面、命令行、API、IAP 和 MCU 识别。tests 下为回归测试 | [编译上位机](PCSoftware/build-host.ps1)、[运行检查](PCSoftware/check.ps1)、[复制原厂工具](PCSoftware/package-wch.ps1) |
| [dist](dist/) | 可直接运行的程序、固件、DLL、芯片对照表及配套工具 | [下载器固件](dist/LinkE-HS.bin)、[上位机](dist/LinkE-Switcher.exe)、[芯片对照表](dist/chip-id.csv) |

### dist 下的文件夹

- `OpenOCD/` 存放项目使用的 HPM OpenOCD 可执行文件和依赖，配合 dist 下的 CFG 使用。
- `OpenOCD-RV/` 存放原厂 RV 模式的 OpenOCD、双核配置和依赖。
- `WCH/` 存放 WCH-LinkUtility、WCHLinkEJtagUpdTool、驱动和原厂固件。
- `stage/` 由原厂升级入口按需创建，保存临时升级目录。
- `packages/` 保存本地生成的 ZIP。LinkE-HS-Windows.zip 解压后直接运行，LinkE-HS.zip 包含源码、README 和 dist。分发运行程序时，保留 dist 下的程序、配置、DLL 和前三个工具目录即可。

两个项目的 `build/` 分别存放本地编译或测试产物。它们和 stage、packages 均不进入 Git。修改 OpenOCD 配置时编辑 Openocd 下的源文件，再运行固件构建脚本同步到 dist。

## 先看如何使用

1. Windows 下打开 [dist/LinkE-Switcher.exe](dist/LinkE-Switcher.exe)。保留旁边的 DLL、BIN 和 WCH 目录。若用压缩包，先完整解压。
2. 已刷 LinkE-HS 的设备点“刷新”，按 **ID / COM 口** 选择。USB 高速枚举后可同时用 CMSIS-DAP v2、串口和 HID 电源控制。
3. **默认 3.3 V 和 5 V 都打开，RST 释放并跟随 JTAG nTRST**。先核实供电接线，避免与外部电源并联，勿将两路输出短接。目标板有独立供电时，可先不接供电线，在上位机关闭对应输出并保存默认值。
4. HPM5E31 使用 JTAG。SWD 目标使用同一份固件，OpenOCD 选 swd.cfg。两种调试方式复用时钟和数据线，一次选择一种，无需重刷。串口可独立工作。

本机在仓库根目录打开 PowerShell 7。下文示例中的 ID 和串口号换成自己看到的值。

```powershell
$ctl = '.\dist\linkectl.exe'
& $ctl list
& $ctl read AEDF581EB6
& $ctl read COM20
```

## 给下载器刷固件

升级会使探针重启，目标板可能短时掉电。先退出 OpenOCD 和占用串口的软件。每次仅让一只设备进入 IAP，另一只可保持正常工作。IAP 下原来的序列号暂时不可用。

- **首次从原厂切换**：按住探针的 IAP 键插入 USB，蓝灯闪烁后松开。刷新确认 IAP 数量为 1。
- **从 LinkE-HS 升级或恢复原厂**：先选中要操作的 ID，点“进入 IAP”。如无法软件进入，使用按键方式。
- 在“应用固件”选择 LinkE-HS、原厂 RV/ARM 或原厂高速 JTAG，然后点“直接写入”。程序检查应用头，写入后按数据包校验，成功才发重启命令。结束后刷新列表，确认新模式。
- 也可以点“原厂升级工具”。程序在 dist/stage 生成带目标固件的独立目录，再调用随附的 WCHLinkEJtagUpdTool。检查文件路径后点 UPDATE FIRMWARE。原厂工具窗口关闭后才能直接写入。
- 原厂 RV/ARM 共用 stock 镜像。仅连接一只处于原厂 RV/ARM 模式的下载器，用“切到 RV”“切到 ARM”切换，也可打开 WCH-LinkUtility。原厂 JTAG 是单独的镜像。
- 直接写入使用 Windows WCH CH375 驱动及 32 位 CH375DLL.dll。若 IAP 显示为 0、缺 DLL 或无法打开 4348:55E0，请检查驱动、关闭其他升级工具，必要时用原厂升级工具恢复。正常运行时 CMSIS-DAP v2 使用 WinUSB，串口使用系统 CDC 驱动，控制接口使用 HID。

```powershell
# 从自研固件软件进入 IAP。已手动进入时跳过这一行。
& $ctl iap AEDF581EB6
& $ctl list
# 仅在 IAP 1 且已确认设备后执行
& $ctl flash hs
& $ctl list
```

| 操作 | 命令 | 说明 |
| --- | --- | --- |
| 检查 IAP | `identify-iap` | 初始化升级缓冲区并检查 EP2 应答，勿在其他工具写入时执行 |
| 直接写入 | `flash hs`、`flash stock`、`flash jtag` | 每次只选一种，命令行直接执行 |
| 只生成目录 | `stage hs` | 可将 hs 换成 stock 或 jtag |
| 调用原厂窗口 | `update hs` | 同样支持 stock 和 jtag，仍需在窗口点升级 |
| 原厂模式切换 | `rv`、`arm` | 仅用于原厂 RV/ARM 固件 |

这里的命令均接在 `& $ctl` 后面。自动化脚本应检查每一步的 `$LASTEXITCODE`，非零时停止。升级中断时保持在 IAP 或重新按键进入，确认镜像后重试。**不要把 APP-IAP 整包当应用写入**。本项目镜像从偏移 0x2000 启动，前 8 KiB 仍由 WCH 引导程序使用。

## 电源和 RST

- **当前状态** 只读显示探针当前的输出和复位设置。点“重新读取”刷新。
- **设置状态** 点“立即应用”即刻修改当前输出，保留上电设置。
- **上电状态** 点“保存上电状态”将配置写入探针 Flash，下次上电生效。

保存过的值优先于固件内置默认值，升级应用后也可能保留。希望立即生效且重启后保持时，两行都设置。命令参数依次是 ID、3.3 V、5 V、RST 拉低、路由。1 表示勾选，0 表示取消。

```powershell
& $ctl apply AEDF581EB6 1 1 0 JTAG
& $ctl save  AEDF581EB6 1 1 0 JTAG
& $ctl read  AEDF581EB6
```

| 需要的动作 | 示例 |
| --- | --- |
| 仅打开 5 V，跟随 MCU 复位 | `apply COM19 0 1 0 MCU` |
| 立即关闭两路输出，释放 RST | `apply COM19 0 0 0 Manual` |
| 双路开启，手动保持复位 | `apply COM19 1 1 1 Manual` |
| 双路开启，手动释放复位 | `apply COM19 1 1 0 Manual` |
| 拉低 10 ms 后释放 | `pulse COM19 10`，支持 1–50 ms |

板上只有一根 PC8 开漏 RST。Manual 忽略调试器复位命令，MCU 响应 nRESET，JTAG 响应 nTRST。选择路由后要把这根线实际接到相应目标复位脚。Released 表示停止主动拉低，PC8 显示引脚采样值。如一直为低，检查外部上拉、接线和目标端。电源读回表示使能状态，未测量输出电压。

## 给 HPM5E31 烧录应用

连接公共 GND、TCK、TMS、TDI、TDO，确认目标板供电。下列脚本使用项目自带的 openocd-wch-20260815、SDK 的 soc/hpm5e00.cfg 和仓库内的 hpm5e31_ec_io.cfg。默认使用 dist/OpenOCD 及本机 HighPerformRemoteIO/buildtool/toolchain 里的 HPM SDK。单独克隆后，传入 `-OpenOcd` 指定 EXE，`-Scripts` 指定包含 soc 子目录的 hpm_sdk/boards/openocd。

```powershell
# 只扫描，预期 0x1000563d
.\Openocd\flash-hpm5e31.ps1 -Id AEDF581EB6
.\Openocd\flash-hpm5e31.ps1 -Id B235087A48

# 确认是本项目 HPM5E31 DO 槽 A 应用，再选一只写入
.\Openocd\flash-hpm5e31.ps1 -Id AEDF581EB6 -Image C:\Private\do-app.bin -Write
```

**仅适用于本次 DO 布局**。脚本不备份。使用 3750 kHz JTAG，自动擦除涉及的扇区并从 0x80040000 写入 BIN，执行 verify_image，打印 DO_VERIFY_OK 和序列号后复位运行。测试范围为 159744 字节（0x27000），最后一个字节位于 0x80066FFF。脚本限制镜像不超过此范围。不能使用整片镜像或其他分区的程序。DO 应用属于目标项目，镜像请放在仓库外并传入 -Image，不纳入 Git。其他布局请按目标项目的链接地址和 Flash 配置操作。

常规 OpenOCD 接口文件为 [linke.cfg](Openocd/linke.cfg)（JTAG）和 [swd.cfg](Openocd/swd.cfg)（SWD）。同时连接两只时务必传入 `adapter serial`。下面的命令只扫 JTAG 链。

```powershell
$ocd = '.\dist\OpenOCD\openocd.exe'
& $ocd -f .\Openocd\linke.cfg -c "adapter serial AEDF581EB6" -c "jtag newtap hpm5e00 cpu -irlen 5 -expected-id 0x1000563D; init; scan_chain; shutdown"
```

SWD 将接口文件换为 swd.cfg，再加载对应 MCU 的目标配置。用 SWCLK、SWDIO 和 GND，若接目标 nRESET 则选 MCU 路由。SWD、JTAG 已分别在 GD32 和 HPM5E31 实板验证。

## 串口回环与 WCH-SDI 并发测试

先断开目标板的 UART 信号，短接下载器自己的 TX 和 RX。并发测试时保留 CH32H417 的 SWIO、GND 和正常供电。退出其他串口程序和 OpenOCD。从仓库根目录运行，使用 Python 3.9 或更新版本并安装 pyserial。脚本会核对 COM 口和序列号。

```powershell
New-Item -ItemType Directory -Force PCSoftware/build | Out-Null
python PCSoftware/tests/serial_loopback.py COM19 --id AEDF581EB6 --json PCSoftware/build/loopback.json
python PCSoftware/tests/serial_sdi.py COM19 --id AEDF581EB6 --json PCSoftware/build/sdi.json
python PCSoftware/tests/serial_sdi.py COM19 --id AEDF581EB6 --long --json PCSoftware/build/sdi-long.json
```

实测 1200 至 3000000 波特共 17 档，另测 5 档长包。两组共 66 轮，全部通过。[逐档结果](PCSoftware/tests/loopback-results.md) 包含同一探针并发访问目标的读数统计。

## HPM DO 应用串口验证

先拆除回环短接线。探针 TX 接目标 RX，RX 接 TX，共地。按 list 显示的 COM 号打开 115200、8N1，发送 `log` 并附加 CRLF。以下 PowerShell 示例在收到结束标记后释放端口。

```powershell
$port = [System.IO.Ports.SerialPort]::new('COM19',115200)
$port.ReadTimeout = 3000
try {
    $port.Open()
    $port.DiscardInBuffer()
    $port.Write("log`r`n")
    $port.ReadTo('[LOG END]')
} finally { $port.Dispose() }
```

## 序列号和 C# API

原厂 JTAG 镜像内的 3333333333 是固定字符串。旧测试版只取了 UID 最后一个字，实测两只均为 E339E339。现版从 0x1FFFF7E8 读取完整 96 位 UID，按内存字节顺序计算 FNV-1a 64 位散列，取高 40 位作为 10 位大写十六进制 ID。USB、DAP_Info 0x03、HID 和串口沿用同一 ID。调试时可在 CMSIS-DAP Bulk 接口发送单字节 0x80，返回 0x80 和 12 个 UID 字节。短 ID 不保证绝对无碰撞，重号时控制接口可按 COM 号区分。

在 x86 .NET Framework 工程引用 dist/LinkE.dll。下例以当前状态为基础单独修改默认路由。

```csharp
using LinkE;
using System.Linq;

// 放入方法内
var p = Probe.Find().Single(x => x.Serial == "AEDF581EB6");
var settings = p.Read().Defaults;
settings.Route = ResetRoute.JTAG;
p.SaveDefaults(settings);
```

[LinkApi.cs](PCSoftware/src/LinkApi.cs) 提供 Read、Apply、SaveDefaults、SetPower、SetReset、SetRoute、Pulse 和 EnterIap。[Firmware.cs](PCSoftware/src/Firmware.cs) 提供原厂工具调用和模式切换。[LinkIap.cs](PCSoftware/src/LinkIap.cs) 提供直接写入和校验。

## 识别 MCU 和查表

选好探针和接口，点“读取并猜测”。日志先显示原始 Chip ID 或 TAP ID，再显示所有匹配的候选型号。点“查看 ID 对照表”可按型号、ID 或地址搜索。多款芯片可能共用一个 ID，**烧录前仍需确认型号、Flash 算法和分区**。读取 ID 可能短暂停核。

| 接口 | 读取方式 | 结果与限制 |
| --- | --- | --- |
| WCH-SDI | 单线 SWIO，读取 0x1FFFF704 | 实测 0x4172052D，推测 CH32H417WEU |
| JTAG | 单 TAP、IR 长度 5，读取 IDCODE | HPM5E31 实测 0x1000563D，多款 Andes 内核共用 |
| ARM-SWD | 按 Cortex-M CPUID 尝试对应的 ID 地址，取首个非零且非全 1 的值 | GD32 板实测 0x22020419，也匹配部分 STM32。读取范围见 [arm-id.cfg](Openocd/arm-id.cfg) |
| RV-SWD | WCH 双线 CLK 和 IO，使用 WCH 系列 ID 表 | 实验功能，短帧协议尚未在适配的双线目标板实测 |

```powershell
# 按实际接线选一条
& $ctl detect COM19 WCH-SDI
& $ctl detect B235087A48 JTAG
& $ctl detect COM19 ARM-SWD
& $ctl detect COM19 RV-SWD
# 另有原厂 RV 对照命令，仅接一只原厂 RV 探针时使用
& $ctl detect-rv
# 离线查表
& $ctl lookup WCH-SDI 0x4172052D
& $ctl lookup ARM-SWD 0x22020419
```

[chip-id.csv](dist/chip-id.csv) 收录 241 条规则，覆盖 ST、GD、HPM、WCH、AT32、Nordic、Microchip 等。UTF-8 文件每行依次为接口、匹配值、掩码、候选、说明、寄存器地址、验证状态，字段内避免英文逗号。匹配条件为 `(ID & mask) == value`。在线识别还会核对地址，跳过标记“离线”的规则。参考规则仅供推测，收录到表中的型号并非都已实测。旧版五列格式仍可读。

规则参考本机 MounRiver SDK 的 DBGMCU 源码、HPM SDK 的 boards/openocd/soc 配置、[OpenOCD Flash 驱动](https://github.com/openocd-org/openocd/tree/master/src/flash/nor)、[Black Magic STM32/GD32/AT32 识别](https://github.com/blackmagic-debug/blackmagic/blob/main/src/target/stm32f1.c) 和 [AT32F43x 识别](https://github.com/blackmagic-debug/blackmagic/blob/main/src/target/at32f43x.c)。双线协议参考 [WCH 链路说明](https://github.com/ch32-riscv-ug/wch-protocols/blob/main/protocols/link-to-target.ja.md)。

## 用 HPM OpenOCD 连接 CH32H417

1. 下载器使用本仓库带 SDI 的 LinkE-HS.bin。接 GND、SWDIO → 目标 SWIO，核对目标供电。单线模式不使用 SWCLK。原厂和自研握手已在 CH32H417WEU 实测。参考 [CH32H417 数据手册](https://ch32-riscv-ug.github.io/CH32H417/datasheet_en/CH32H417DS0.PDF#page=30)。
2. 关闭其他占用 CMSIS-DAP 的工具。在仓库根目录运行下列命令。识别时若核 0 正在运行，脚本短暂停核读取 ID 后恢复。调试会影响实时任务。
3. 确认两个核显示 Examination succeed，Chip ID 为本板的 4172052d。需要 GDB 时用第二条命令保持服务器运行，核 0、核 1 分别使用本机 3333、3334 端口。

```powershell
$ocd = '.\dist\OpenOCD\openocd.exe'
& $ocd -f .\dist\wch-sdi.cfg -c 'adapter serial AEDF581EB6; gdb port disabled; tcl port disabled; telnet port disabled; init; wch_chip_id; echo [targets]; shutdown'
& $ocd -f .\dist\wch-sdi.cfg -c 'adapter serial AEDF581EB6; bindto 127.0.0.1; tcl port disabled; telnet port disabled; init'
```

[wch-sdi.cfg](Openocd/wch-sdi.cfg) 使用 HPM OpenOCD 已有的 CMSIS-DAP JTAG 驱动，通过 `cmsis-dap cmd 0x81 4` 选择探针内置的虚拟 JTAG DTM。[dtm.c](WCHLink-Mul/src/dtm.c) 将 DMI 请求交给 [sdi.c](WCHLink-Mul/src/sdi.c)，由 SWIO 访问目标。断开、USB 复位或新 DAP_Connect 会清除模式。换回 HPM 时退出当前 OpenOCD，再用 linke.cfg 启动。固件不用切换。原厂 RV 模式使用的 WCH OpenOCD 单独在 dist/OpenOCD-RV。

此配置支持 CH32H417 双核调试和读 ID。未配置 CH32H417 Flash 驱动，未在该芯片执行擦写。请勿套用 HPM XPI 的烧录命令。CH32H415/416 仅有离线型号规则。早期 LinkE-HS 若提示连接失败或返回 FF，先更新探针固件。

## GD32 SWD 实测

本次只验证了所接 Cortex-M4 板的 SWD 和既有应用布局。使用 GD32 工程原有的 gd32f450.cfg，在 0x08010000 读出 192 KiB，写入临时测试程序并校验，恢复原应用后重新读取，SHA-256 一致。Bootloader、环境区和 OTA 区没有擦写。其他 GD32 型号需要各自的目标配置和分区信息。

## 构建和依赖

```powershell
.\WCHLink-Mul\build.ps1
.\PCSoftware\build-host.ps1
.\PCSoftware\package-wch.ps1
```

- 固件依赖 CH32V307EVT/EXAM 和 MounRiver 的 RISC-V Embedded GCC12。路径不同可传 -Exam 和 -Gcc，后者为以 riscv-wch-elf- 结尾的路径前缀。
- 上位机使用 Windows .NET Framework 4.x 自带的 csc.exe。dist 已含运行文件。package-wch.ps1 可通过 -Jtag 和 -Utility 从已安装的 WCH 套件重新复制并逐文件比对 SHA256。
- WCHLink-Mul/src/cmsis 目录为 Arm CMSIS-DAP，许可证见 [cmsis/LICENSE](WCHLink-Mul/src/cmsis/LICENSE)。HPM 配置保留原版权说明。dist/WCH 内含本机 WCH 原厂程序、驱动和固件，供本地使用。对外发布前核对第三方分发许可。

请在本地运行 `.\PCSoftware\check.ps1` 做识别回归和 Git 路径检查。目标板的 HEX、ELF、BIN、回读文件、测试日志均不应放入仓库。生成本地包用 `.\PCSoftware\package.ps1`，只包含已提交内容。随包 OpenOCD 和 WCH 二进制仅供本机使用，分发前需核对许可证和对应源码。

## 本次实测结果

| 下载器 ID | 串口 | USB | 159744 字节写入 | OpenOCD 校验 | 串口应答 |
| --- | --- | --- | --- | --- | --- |
| AEDF581EB6 | COM19 | HS | 2.782 s | 通过 | 两次完整 log |
| B235087A48 | COM20 | HS | 2.881 s | 通过 | 两次完整 log |

两只探针都通过软件进入 WCH IAP 并写入同一份 LinkE-HS，应用写入校验成功。两块 HPM5E31 均重启到 EM2420HF 3.6.17。DO 日志仍报告 PHY 初始化失败。后续仅 AEDF581EB6 在线，已验证切回原厂 RV，再恢复带 SDI 的新固件。B235087A48 仍是先前的 SWD/JTAG 版。原厂 ARM、原厂 JTAG 暂只验证了镜像准备。
