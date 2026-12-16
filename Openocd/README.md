# 用 OpenOCD 连接目标芯片

[返回使用指南](../README.md) · [查看接线](../README.md#接口接线) · [下载 Windows 整包](https://github.com/Z-o-o-d/WCHLinkE-HS/releases/latest/download/LinkE-HS-Windows.zip)

## 选择探针

确认目标板已供电、探针与目标共地、**下载口高阻** 已取消。先关闭其他占用 CMSIS-DAP 的程序。以下命令都在解压后的 `LinkE-HS` 目录中用 PowerShell 执行。

```powershell
.\linkectl.exe list
$probeId = Read-Host '请输入列表中的 10 位探针 ID'
$ocd = '.\OpenOCD\openocd.exe'
.\linkectl.exe locate $probeId 2 5
```

确认选中的探针蓝灯每秒双闪。OpenOCD 的 `adapter serial` 和下方烧录脚本使用探针序列号，请勿填写 COM 口或目标芯片 ID。

| 目标 | 接线 | 使用入口 |
| --- | --- | --- |
| HPM5E31 | TCK、TMS、TDI、TDO、GND | [JTAG](#jtag) |
| STM32、GD32 等 Cortex-M | SWCLK、SWDIO、GND | [ARM-SWD](#arm-swd) |
| CH32H417 | SWDIO 接 SWIO，另接 GND | [WCH-SDI](#wch-sdi) |

## JTAG

### 扫描 HPM5E31

```powershell
.\flash-hpm5e31.ps1 -Id $probeId
```

不加 `-Write` 只扫描。查看输出中的探针序列号、`0x1000563D` 和 `HPM_SCAN_OK_`。多个型号可能共用同一 TAP ID，请另外核对目标板型号。

### 写入 HPM5E31 的指定分区

> [!WARNING]
> 脚本固定使用 HPM5E31IPB1 的 XPI0 配置，从 `0x80040000` 写入，最多 **159744 字节**，末地址 `0x80066FFF`。它会擦除涉及的扇区，且不会自动备份。只有在 BIN 的链接地址、Flash 类型和分区范围都匹配时才执行。整片镜像或其他分区请使用与板卡匹配的烧录配置。

把目标应用 BIN 路径替换为自己的文件。写入完成后脚本会校验内容并复位运行。请检查命令是否成功结束。

```powershell
.\flash-hpm5e31.ps1 -Id $probeId -Image .\application.bin -Write
```

## ARM-SWD

先读 ID。共用 ID 的器件可能出现多个候选型号。

```powershell
.\linkectl.exe detect $probeId ARM-SWD
```

调试时，使用 `swd.cfg` 选择探针，再加载目标芯片的 OpenOCD 配置。下例仅用于 **STM32F1**。使用其他系列时，先将配置替换为与实际芯片匹配的文件。外接 NRST 时，在管理工具中选择 **MCU · nRESET** 路由。

```powershell
& $ocd -s .\OpenOCD\scripts -f .\swd.cfg -c "adapter serial $probeId" -f target/stm32f1x.cfg -c 'bindto 127.0.0.1; tcl port disabled; telnet port disabled; init'
```

保持窗口运行。在兼容的 GDB 中执行 `target extended-remote 127.0.0.1:3333`。选择烧录算法前，核对芯片具体型号与 Flash 容量。

## WCH-SDI

CH32H417 使用单线连接，SWDIO 接目标 PB9，SWCLK 留空。读取 ID 时核 0 可能短暂停止。以下命令显示 Chip ID 和两个核的状态，完成后退出。

```powershell
& $ocd -f .\wch-sdi.cfg -c "adapter serial $probeId" -c 'gdb port disabled; tcl port disabled; telnet port disabled; init; wch_chip_id; echo [targets]; shutdown'
```

如需双核调试，运行以下命令并保持窗口打开。

```powershell
& $ocd -f .\wch-sdi.cfg -c "adapter serial $probeId" -c 'bindto 127.0.0.1; tcl port disabled; telnet port disabled; init'
```

| 目标 | 在对应的 RISC-V GDB 会话中执行 |
| --- | --- |
| 核 0 | `target extended-remote 127.0.0.1:3333` |
| 核 1 | `target extended-remote 127.0.0.1:3334` |

此配置支持读 ID 和双核调试，暂不包含 CH32H417 的 Flash 烧录驱动。

## 结束或切换调试

先在 GDB 中执行 `detach`，再回到 OpenOCD 窗口按 `Ctrl+C`。切换接口时，重新核对信号线和 RST 路由，再启动对应的配置。
