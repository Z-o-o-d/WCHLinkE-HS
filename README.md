# WCHLinkE-HS

[![GitHub Actions](https://github.com/Z-o-o-d/WCHLinkE-HS/actions/workflows/build.yml/badge.svg)](https://github.com/Z-o-o-d/WCHLinkE-HS/actions/workflows/build.yml)
[**下载最新版 Windows 整包**](https://github.com/Z-o-o-d/WCHLinkE-HS/releases/latest/download/LinkE-HS-Windows.zip) · [只下载固件](https://github.com/Z-o-o-d/WCHLinkE-HS/releases/latest/download/LinkE-HS.bin) · [历史版本](https://github.com/Z-o-o-d/WCHLinkE-HS/releases) · [芯片 ID 表](PCSoftware/data/chip-id.csv) · [串口测试数据](PCSoftware/tests/loopback-results.md)

**一只 WCH-LinkE，同时承担调试、串口日志和目标板供电控制。** LinkE-HS 保留 WCH 原厂 IAP，将应用固件换成 USB 高速复合设备。已验证的硬件为 **WCH-LinkE R0-1v3，主控 CH32V305**。其他板型请先核对引脚与硬件版本。

[快速开始](#快速开始) · [刷入与恢复](#给下载器刷固件) · [电源与复位](#电源和-rst) · [识别芯片](#识别-mcu-和查表) · [自动构建](#github-actions-自动构建) · [目录结构](#目录说明)

## 为什么用 LinkE-HS

| 使用场景 | 这个项目提供的能力 |
| --- | --- |
| 同一工位调试多种 MCU | 用同一份固件切换 JTAG、ARM-SWD 和 WCH-SDI。调试引脚复用，一次选择一种接口 |
| 下载时还要看串口 | CMSIS-DAP v2、CDC 串口和 HID 控制可并行。实测 WCH-SDI 持续读寄存器时，UART 回环最高测试到 3 Mbaud |
| 反复做上电、复位测试 | 独立控制 3.3 V 和 5 V，实时输出与下次上电设置分开保存。RST 可手动控制或跟随 nRESET、nTRST |
| 两块板并排测试 | 从下载器的 96 位 UID 派生短 ID。上位机按 ID 和 COM 口选择，OpenOCD 按序列号绑定 |
| 板卡型号不明 | 先看原始 Chip ID 或 TAP ID，再从 241 条规则中列出候选。共用 ID 的系列可能同时出现 |
| 接入自动化工位 | C# 窗口、命令行和 .NET 类库共用一套控制接口。保留原厂 IAP，可切回原厂应用 |

## 接口与实测范围

| 目标 | 上位机选择 | 信号线，另接 GND | 验证范围 |
| --- | --- | --- | --- |
| [HPM5E31](#给-hpm5e31-烧录应用) | JTAG | TCK、TMS、TDI、TDO | 两块板分别写入并校验 159744 字节，均收到应用日志 |
| [GD32 Cortex-M4](#gd32-swd-实测) | ARM-SWD | SWCLK、SWDIO | 回读 192 KiB、试写、恢复，回读哈希一致 |
| [CH32H417WEU](#用-hpm-openocd-连接-ch32h417) | WCH-SDI | SWDIO 接 SWIO | 单线读 ID、双核调试、串口并发。暂未提供 H417 Flash 驱动 |
| WCH 双线调试目标 | RV-SWD | CLK、IO | 实验功能，待实板验证 |

> [!WARNING]
> 固件出厂设置会同时打开 **3.3 V 和 5 V**，RST 释放并跟随 JTAG nTRST。首次连接先断开两路电源线，确认电压和供电来源。禁止把两路输出短接，也要避免与板上独立电源并联。软件显示的是输出使能状态，实际电压需要仪表测量。

## 快速开始

1. **准备工具**　从 [Releases](https://github.com/Z-o-o-d/WCHLinkE-HS/releases/latest) 下载 **LinkE-HS-Windows.zip**，完整解压后打开 `LinkE-HS/LinkE-Switcher.exe`。首次发布完成后下载链接才会生效。GitHub 的 Source code 包只含源码。
2. **装入固件**　首次使用原厂探针，按住 IAP 键插入 USB，蓝灯闪烁后松开。确认只出现一只 IAP，选择 LinkE-HS 并点“直接写入”。已安装自研固件的设备可以直接点“进入 IAP”。
3. **核对设备**　刷新并选择探针。标题栏显示设备当前固件版本，“应用固件”显示本地 BIN 的版本。旧版未报告版本时会显示“版本未知”。
4. **连接目标**　确认供电后按表接线，选择接口，点“读取并猜测”。例如 CH32H417WEU 使用 WCH-SDI，实测读到 `0x4172052D`。
5. **调试或烧录**　核对芯片、Flash 布局和应用起始地址后，按相应板卡章节操作。仅查看串口日志可直接使用系统分配的 COM 口。

解压后在包含 `linkectl.exe` 的目录打开 PowerShell 7。以下命令里的序列号和 COM 口请替换为本机值。源码构建用户可从仓库根目录把 `$ctl` 改为 `.\dist\linkectl.exe`。

```powershell
$ctl = '.\linkectl.exe'
& $ctl list
& $ctl read COM19
& $ctl detect COM19 WCH-SDI
```

### 用蓝灯确认选中了哪只探针

在上位机选择探针 ID，勾选 **蓝灯定位**，可选单闪、双闪（默认）或三闪。蓝灯每秒闪一组。取消勾选、切换探针或关闭窗口时，原探针恢复调试指示。选项为灰色时，请确认探针已连接并使用支持定位的固件。

脚本或 AI 工具可以先执行 `list`，再按序列号或 COM 口定位一只探针。请在确认实物后再进行烧录。

```powershell
& $ctl locate COM19 2 10       # 每组闪两次，持续 10 秒
& $ctl locate AEDF581EB6 3     # 每组闪三次，默认持续 5 秒
```

`locate` 的闪烁次数可选 1、2、3，持续时间为 1 至 300 秒。上位机每 200 毫秒通过 HID 发送一次定位命令。固件连续 1 秒未收到定位命令就自动恢复调试指示，即使程序异常退出也不会一直闪烁。定位不改变供电、RST、调试接口或串口配置。

## 给下载器刷固件

> [!NOTE]
> Windows 便携包包含自研固件、上位机、命令行、芯片表和 HPM OpenOCD。使用直接写入需先安装 WCH 的 CH375 驱动和 32 位 CH375DLL.dll。**恢复原厂、调用原厂升级工具和原厂 RV 识别** 需要另行导入本机的 WCH 文件，步骤见[原厂工具](#导入原厂工具)。

升级会使探针重启，目标板可能短时掉电。先退出 OpenOCD 和占用串口的软件。每次仅让一只设备进入 IAP，另一只可保持正常工作。IAP 下原来的序列号暂时不可用。

- **首次从原厂切换**：按住探针的 IAP 键插入 USB，蓝灯闪烁后松开。刷新确认 IAP 数量为 1。
- **从 LinkE-HS 升级或恢复原厂**：先选中要操作的 ID，点“进入 IAP”。如无法软件进入，使用按键方式。
- 在“应用固件”选择 LinkE-HS、原厂 RV/ARM 或原厂高速 JTAG，然后点“直接写入”。程序检查应用头，写入后按数据包校验，成功才发重启命令。结束后刷新列表，确认新模式。
- 也可以点“原厂升级工具”。程序在 dist/stage 生成带目标固件的独立目录，再调用已导入的 WCHLinkEJtagUpdTool。检查文件路径后点 UPDATE FIRMWARE。原厂工具窗口关闭后才能直接写入。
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

[chip-id.csv](PCSoftware/data/chip-id.csv) 收录 241 条规则，覆盖 ST、GD、HPM、WCH、AT32、Nordic、Microchip 等。UTF-8 文件每行依次为接口、匹配值、掩码、候选、说明、寄存器地址、验证状态，字段内避免英文逗号。匹配条件为 `(ID & mask) == value`。在线识别还会核对地址，跳过标记“离线”的规则。参考规则仅供推测，收录到表中的型号并非都已实测。旧版五列格式仍可读。

规则参考本机 MounRiver SDK 的 DBGMCU 源码、HPM SDK 的 boards/openocd/soc 配置、[OpenOCD Flash 驱动](https://github.com/openocd-org/openocd/tree/master/src/flash/nor)、[Black Magic STM32/GD32/AT32 识别](https://github.com/blackmagic-debug/blackmagic/blob/main/src/target/stm32f1.c) 和 [AT32F43x 识别](https://github.com/blackmagic-debug/blackmagic/blob/main/src/target/at32f43x.c)。双线协议参考 [WCH 链路说明](https://github.com/ch32-riscv-ug/wch-protocols/blob/main/protocols/link-to-target.ja.md)。

## 给 HPM5E31 烧录应用

Windows 整包已附带 [HPM5E00 配置](Openocd/hpm/soc/)和 HPM XPI 驱动，不需要另装 HPM SDK。连接 GND、TCK、TMS、TDI、TDO，确认目标板供电。在解压后的 LinkE-HS 目录执行以下命令，按实际探针 ID 选择。默认仅扫描，只有加上 `-Write` 才会烧录。

```powershell
.\flash-hpm5e31.ps1 -Id AEDF581EB6
.\flash-hpm5e31.ps1 -Id B235087A48
```

**新版双板复测**　2026-12-16，探针 v2.0.0 在 3750 kHz 下分别用新编译的 OpenOCD 和原 HPM 工具连接两块板。两版均读到 `0x1000563D`、XLEN 32 和 `misa=0x4094112d`。两颗 CPU 都处于 running，配置中的两个 hpm_xpi Flash bank 均成功注册。本次只检查连接，未擦写目标。

以下示例从源码根目录运行。将发行包内的 `LinkE-HS` 目录放到仓库根目录并改名为 `dist`，或自行构建。脚本支持用 `-OpenOcd` 覆盖 EXE 路径，或用 `-Scripts` 指定另一个包含 soc 子目录的配置目录。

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

## HPM5E31 双板测试记录

| 下载器 ID | 串口 | USB | 159744 字节写入 | OpenOCD 校验 | 串口应答 |
| --- | --- | --- | --- | --- | --- |
| AEDF581EB6 | COM19 | HS | 2.782 s | 通过 | 两次完整 log |
| B235087A48 | COM20 | HS | 2.881 s | 通过 | 两次完整 log |

两块板都进入 DO 应用并输出完整日志，仍可见 PHY 初始化失败。烧录校验和串口应答已通过，网络功能需要单独排查。两只探针后来都已通过原厂 IAP 更新到 v2.0.0，USB 与 CMSIS-DAP 版本读回一致。

## GD32 SWD 实测

本次只验证了所接 Cortex-M4 板的 SWD 和既有应用布局。使用 GD32 工程原有的 gd32f450.cfg，在 0x08010000 读出 192 KiB，写入临时测试程序并校验，恢复原应用后重新读取，SHA-256 一致。Bootloader、环境区和 OTA 区没有擦写。其他 GD32 型号需要各自的目标配置和分区信息。

## 用 HPM OpenOCD 连接 CH32H417

1. 下载器使用本仓库带 SDI 的 LinkE-HS.bin。接 GND、SWDIO → 目标 SWIO，核对目标供电。单线模式不使用 SWCLK。原厂和自研握手已在 CH32H417WEU 实测。参考 [CH32H417 数据手册](https://ch32-riscv-ug.github.io/CH32H417/datasheet_en/CH32H417DS0.PDF#page=30)。
2. 关闭其他占用 CMSIS-DAP 的工具。在仓库根目录运行下列命令。识别时若核 0 正在运行，脚本短暂停核读取 ID 后恢复。调试会影响实时任务。
3. 确认两个核显示 Examination succeed，Chip ID 为本板的 4172052d。需要 GDB 时用第二条命令保持服务器运行，核 0、核 1 分别使用本机 3333、3334 端口。

```powershell
$ocd = '.\dist\OpenOCD\openocd.exe'
& $ocd -f .\dist\wch-sdi.cfg -c 'adapter serial AEDF581EB6; gdb port disabled; tcl port disabled; telnet port disabled; init; wch_chip_id; echo [targets]; shutdown'
& $ocd -f .\dist\wch-sdi.cfg -c 'adapter serial AEDF581EB6; bindto 127.0.0.1; tcl port disabled; telnet port disabled; init'
```

[wch-sdi.cfg](Openocd/wch-sdi.cfg) 使用 HPM OpenOCD 已有的 CMSIS-DAP JTAG 驱动，通过 `cmsis-dap cmd 0x81 4` 选择探针内置的虚拟 JTAG DTM。[dtm.c](WCHLink-Mul/src/dtm.c) 将 DMI 请求交给 [sdi.c](WCHLink-Mul/src/sdi.c)，由 SWIO 访问目标。断开、USB 复位或新 DAP_Connect 会清除模式。换回 HPM 时退出当前 OpenOCD，再用 linke.cfg 启动。固件不用切换。原厂 RV 模式使用另行导入的 dist/OpenOCD-RV。

此配置支持 CH32H417 双核调试和读 ID。未配置 CH32H417 Flash 驱动，未在该芯片执行擦写。请勿套用 HPM XPI 的烧录命令。CH32H415/416 仅有离线型号规则。早期 LinkE-HS 若提示连接失败或返回 FF，先更新探针固件。

## 串口回环与 WCH-SDI 并发测试

先断开目标板的 UART 信号，短接下载器自己的 TX 和 RX。并发测试时保留 CH32H417 的 SWIO、GND 和正常供电。退出其他串口程序和 OpenOCD。从仓库根目录运行，使用 Python 3.9 或更新版本并安装 pyserial。脚本会核对 COM 口和序列号。

```powershell
New-Item -ItemType Directory -Force PCSoftware/build | Out-Null
python PCSoftware/tests/serial_loopback.py COM19 --id AEDF581EB6 --json PCSoftware/build/loopback.json
python PCSoftware/tests/serial_sdi.py COM19 --id AEDF581EB6 --json PCSoftware/build/sdi.json
python PCSoftware/tests/serial_sdi.py COM19 --id AEDF581EB6 --long --json PCSoftware/build/sdi-long.json
```

实测 1200 至 3000000 波特共 17 档，另测 5 档长包。两组共 66 轮，全部通过。[逐档结果](PCSoftware/tests/loopback-results.md) 包含同一探针并发访问目标的读数统计。

## 从 USB 找到项目资料

项目入口为 [Z-o-o-d/WCHLinkE-HS](https://github.com/Z-o-o-d/WCHLinkE-HS)。以下用 v2.0.0 举例。自研固件使用 USB `1209:0001`。工具可读取标准字符串描述符获取项目链接和功能列表，无需进入 IAP、打开串口或访问目标 MCU。识别同型号的不同探针请用序列号。

| USB 字段 | 返回内容 |
| --- | --- |
| iManufacturer | `LinkE-HS v2.0.0 \| Docs: https://github.com/Z-o-o-d/WCHLinkE-HS` |
| iProduct | `LinkE-HS CMSIS-DAP` |
| iSerialNumber | 从探针芯片 UID 生成的 10 位 ID |
| iConfiguration | `CMSIS-DAP v2 / SWD / JTAG / WCH-SDI / UART / HID Power + RST` |

Windows 下的 HID 枚举也能读到厂商字段。Linux 可用 `lsusb -v -d 1209:0001`。本项目提供[描述符检查脚本](PCSoftware/tests/usb_descriptors.py)，使用 Python、pyusb 和 libusb-package。关闭占用调试接口的软件后，运行 `python PCSoftware/tests/usb_descriptors.py --id AEDF581EB6`，将 ID 换成本机的探针序列号。脚本会校验短请求、跨 64 字节数据包的完整响应和 DAP_Info 固件版本。默认对照仓库中的 VERSION，检查其他版本时追加 `--version 2.0.1`。

## 序列号和 C# API

固件从 0x1FFFF7E8 读取完整 96 位 UID，按内存字节顺序计算 FNV-1a 64 位散列，取高 40 位作为 10 位大写十六进制 ID。USB、DAP_Info 0x03、HID 和串口沿用同一 ID。调试时可在 CMSIS-DAP Bulk 接口发送单字节 0x80，返回 0x80 和 12 个 UID 字节。短 ID 不保证绝对无碰撞，重号时控制接口可按 COM 号区分。

在 x86 .NET Framework 工程引用发行目录中的 LinkE.dll。下例以当前状态为基础单独修改默认路由。

```csharp
using System;
using LinkE;
using System.Linq;

// 放入方法内
var p = Probe.Find().Single(x => x.Serial == "AEDF581EB6");
Console.WriteLine(p.FirmwareVersion ?? "版本未知");
var settings = p.Read().Defaults;
settings.Route = ResetRoute.JTAG;
p.SaveDefaults(settings);
```

[LinkApi.cs](PCSoftware/src/LinkApi.cs) 提供 Read、Apply、SaveDefaults、SetPower、SetReset、SetRoute、Pulse 和 EnterIap。[Firmware.cs](PCSoftware/src/Firmware.cs) 提供原厂工具调用和模式切换。[LinkIap.cs](PCSoftware/src/LinkIap.cs) 提供直接写入和校验。

## 版本规则

- **本机编译**　从 `2.0.0` 开始，运行 [WCHLink-Mul/build.ps1](WCHLink-Mul/build.ps1) 成功后，末位依次变为 `2.0.1`、`2.0.2`。最后一次成功构建的版本保存在 [VERSION](WCHLink-Mul/VERSION)，随源码提交。生成的 `dist/LinkE-HS.bin` 留在本机。编译失败、只编译上位机或重新打包不会加号。
- **设备读回**　`linkectl list` 和 `linkectl read COM19` 显示设备实际报告的版本。USB 的 iManufacturer 与 CMSIS-DAP 的 `DAP_Info 0x09` 返回同一固件版本。`0x04` 仍表示 CMSIS-DAP 协议版本。升级固件不会改变同一只探针的序列号。
- **云端构建**　GitHub 托管运行器单独用工作流的 [run_number](https://docs.github.com/en/actions/reference/workflows-and-actions/variables) 作为末位，首次为 `2.0.1`，新运行递增，重跑同一次沿用原号。失败的运行也会占用编号。本地和云端可能同号，请同时核对提交号和 SHA-256。

## GitHub Actions 自动构建

[工作流运行记录](https://github.com/Z-o-o-d/WCHLinkE-HS/actions/workflows/build.yml) · [构建配置](.github/workflows/build.yml) · [所有发行版](https://github.com/Z-o-o-d/WCHLinkE-HS/releases)

每次推送和手动运行都会从源码构建。普通分支在 Actions 中保留构建产物。**默认分支**的两个编译任务都成功后，工作流会检查整包、创建对应提交的版本标签，并发布到 GitHub Releases。已发布的同版本不会被重跑覆盖。

| Release 文件 | 适用情况 |
| --- | --- |
| `LinkE-HS-Windows.zip` | 推荐。包含 Switcher、CLI、DLL、探针固件、芯片对照表、配置文件、Windows x64 OpenOCD 和脚本 |
| `LinkE-HS.bin` | 只升级下载器时使用。应用从 0x2000 开始，保留原厂 IAP |
| `SHA256SUMS` | 用 `Get-FileHash .\LinkE-HS-Windows.zip` 比对下载文件 |
| GitHub 自动生成的 Source code | 二次开发。构建输出 `dist/` 不再进入 Git |

固件和 OpenOCD 均直接使用本仓库的源码。WCH SDK、Jim Tcl、libusb、HIDAPI、libftdi 和 libjaylink 随仓库固定，无需初始化 submodule。CI 只为编译环境准备工具链，包含校验过 SHA-256 的 xPack RISC-V GCC 13.2 和 MinGW-w64 GCC。编译流程不需要另一个项目目录。

[OpenOCD 子项目](Openocd/README.md) 使用保留 HPM XPI 和 CH347 的 0.12.0+dev 源码，保留 28 个适配器，包含 CMSIS-DAP HID、USB bulk、TCP、J-Link、FTDI 和 ST-Link。发布前检查 IAP 应用头、固件版本和 241 条芯片 ID 规则，解压后再次测试驱动列表和 Flash 配置。已实测的板卡范围见[接口表](#接口与实测范围)。驱动注册检查无法代替每款硬件的实测。

## 目录说明

| 位置 | 用途 | 常用入口 |
| --- | --- | --- |
| [WCHLink-Mul](WCHLink-Mul/) | CH32V305 探针固件、USB 和调试协议 | [构建](WCHLink-Mul/build.ps1) · [版本](WCHLink-Mul/VERSION) |
| [Openocd](Openocd/) | OpenOCD 独立子项目、四个库的源码、接口与板级配置 | [独立构建](Openocd/README.md) · [JTAG](Openocd/linke.cfg) · [SWD](Openocd/swd.cfg) · [SDI](Openocd/wch-sdi.cfg) |
| [PCSoftware](PCSoftware/) | C# 窗口、命令行、类库、ID 表和回归测试 | [构建](PCSoftware/build-host.ps1) · [芯片表](PCSoftware/data/chip-id.csv) · [检查](PCSoftware/check.ps1) |
| `dist/` | 仅本地生成。放置可运行文件、固件、OpenOCD、可选原厂工具和 packages 压缩包 | 初次使用直接下载 [Windows 版](https://github.com/Z-o-o-d/WCHLinkE-HS/releases/latest) |

修改配置请编辑 Openocd 下的源文件。修改型号规则请编辑 PCSoftware/data/chip-id.csv。重新编译上位机后会同步到 dist。

## 导入原厂工具

有原厂 RV、ARM、JTAG 切换需求时，先在本机安装 WCHLinkEJtagUpdTool 和 MounRiver Studio。Windows 包附带 [package-wch.ps1](PCSoftware/package-wch.ps1)，在解压后的程序目录执行以下命令。它会将已安装的工具和原厂镜像复制到当前目录的 WCH 子目录，并在找到原厂双核配置时复制 OpenOCD-RV。

```powershell
.\package-wch.ps1 -Destination $PWD.Path
```

安装路径不同时，用 `-Jtag` 指定 WCHLinkEJtagUpdTool 所在目录，`-Utility` 指定 WCH-LinkUtility.exe 所在目录，`-Rv` 指定原厂 OpenOCD 的 bin 目录。操作前请关闭相关程序。自研固件的串口、HID 控制和 CMSIS-DAP 调试不依赖这些原厂应用。

## 本地构建和依赖

在源码根目录运行 PowerShell 7。固件默认使用仓库中的 [CH32V307 EVT 文件](WCHLink-Mul/vendor/CH32V307/EXAM/) 和本机 MounRiver RISC-V Embedded GCC12。需要其他版本时可用 `-Exam` 指定 CH32V307EVT 的 EXAM 目录，用 `-Gcc` 指定含结尾连字符的 GCC 工具前缀。上位机依赖 Windows .NET Framework 4.x 的 csc.exe。

```powershell
.\WCHLink-Mul\build.ps1
.\PCSoftware\build-host.ps1
.\PCSoftware\check.ps1
# 可选，在源码目录导入本机的原厂工具
.\PCSoftware\package-wch.ps1
```

OpenOCD 可从 Windows 发行包复制到 `dist/OpenOCD`，也可自行编译。安装 64 位 MinGW-w64 GCC、CMake、Ninja 和 Python 3 后，从仓库根目录运行以下命令。无需另行克隆 OpenOCD 或安装 USB 开发库。

```powershell
.\Openocd\build-windows.ps1
```

准备好 OpenOCD 且已提交源码后，运行 `.\PCSoftware\package.ps1` 在 `dist/packages` 生成源码 ZIP、Windows ZIP、独立 BIN 和 SHA256SUMS。打包按明确的文件清单进行，不收集本机 WCH 目录、stage、测试日志或目标板回读。目标板 HEX、ELF 和 BIN 请保存在仓库外。

CMSIS-DAP 许可证见 [Arm CMSIS-DAP LICENSE](WCHLink-Mul/src/cmsis/LICENSE)。HPM 配置保留原版权说明。OpenOCD 对应源码和依赖见上面的构建配置。原厂程序与驱动按各自许可使用。
