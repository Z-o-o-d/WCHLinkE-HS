# 串口回环指南

[返回串口接线](../../README.md#串口) · [下载 Windows 整包](https://github.com/Z-o-o-d/WCHLinkE-HS/releases/latest/download/LinkE-HS-Windows.zip)

## 不写脚本，先检查收发

1. 将探针的 **TX、RX 与目标板断开**，短接探针自己的 **JP1 1 脚 RX 和 3 脚 TX**。不要接到旁边的电源针脚。
2. 在管理工具里选中探针，取消 **串口高阻**，点击 **立即应用**，记下 COM 口。
3. 打开串口终端，选对应 COM 口，设置 `115200 / 8N1`，关闭硬件流控和本地回显。
4. 发送 `LinkE-123`，检查接收窗口是否原样收到一次。若想验证回显来源，拔掉短接线后再发送，此时应收不到回环数据。

## 批量检查多个波特率

保留 TX、RX 短接，关闭串口终端。下载 [回环脚本](serial_loopback.py)，使用 Python 3.9 或更高版本，在脚本所在目录打开 PowerShell。把 COM 口和探针 ID 改为管理工具中同一只探针的值。

```powershell
python -m pip install pyserial
$port = 'COM7'
$probeId = Read-Host '请输入探针 ID'
python .\serial_loopback.py $port --id $probeId --rates 9600 115200 921600 --json loopback.json
```

省略 `--rates` 时依次检查 1200 至 3000000 波特的 17 个档位。默认每档 3 轮，可通过 `--rounds` 指定轮数，通过 `--size` 指定每轮字节数。

## 同时检查 WCH-SDI 和串口

此项使用 **CH32H417WEU**。保留探针自身的串口短接，目标板串口继续断开。将探针 SWDIO 接目标 PB9，接好 GND 并给目标板供电。取消下载口高阻，关闭其他调试工具。

在源码根目录下将 Windows 整包中的 `LinkE-HS` 文件夹解压为 `dist`，确认有 `dist\OpenOCD\openocd.exe` 和 `dist\wch-sdi.cfg`。在同一个 PowerShell 窗口切换到源码根目录，沿用上方的 `$port` 和 `$probeId`。

```powershell
python .\PCSoftware\tests\serial_sdi.py $port --id $probeId --json serial-sdi.json
python .\PCSoftware\tests\serial_sdi.py $port --id $probeId --long --json serial-sdi-long.json
```

第二条命令使用 5 档高速波特率，每轮收发 256 KiB。按需选择一条执行。

## 看懂输出

| 字段 | 正常结果 | 异常时先检查 |
| --- | --- | --- |
| `tx`、`rx` | 收发字节数相等 | TX/RX 短接、串口高阻和 COM 口 |
| `bad`、`missing`、`extra` | 均为 0 | 跳线接触、目标板串口是否已断开 |
| `failed_rounds` | 每档均为 0 | 单独重试失败的波特率 |
| `dmi_pairs`、`bad_pairs` | 并发时每档有读取记录，错误数为 0 | SWIO、共地、目标供电及芯片型号 |

完成后关闭串口并**拆掉短接线**，再把探针 TX 接目标 RX，探针 RX 接目标 TX。
