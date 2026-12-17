param(
 [string]$FactoryDir, [switch]$AppOnly,
 [string]$Sdk="$PSScriptRoot/../vendor/CH32V208",
 [string]$Gcc="C:\MounRiver\MounRiver_Studio3\resources\app\resources\win32\components\WCH\Toolchain\RISC-V Embedded GCC12\bin\riscv-wch-elf-"
)
$ErrorActionPreference='Stop'
if ($FactoryDir) {$FactoryDir=(Resolve-Path -LiteralPath $FactoryDir).Path}
Push-Location $PSScriptRoot
try {
 $commit='b375bbbc7dfe8642d6fb7c17e6d3207ee1c3c9c1'
 if(!(Test-Path "$Sdk/EVT/EXAM/BLE/LIB/libwchble.a")){throw "Need openwch/ch32v20x @ $commit in $Sdk"}
 $root=(Resolve-Path "$Sdk/EVT/EXAM").Path
 $ble="$root/BLE"
 $hw="$root/SRC"
 $src='../src'
 New-Item -ItemType Directory -Force build | Out-Null
 if($env:GITHUB_ACTIONS -eq 'true'){
    $v=$env:PROBE_VERSION
    if($v -cnotmatch '^2\.1\.(0|[1-9][0-9]*)$'){throw 'Missing or invalid PROBE_VERSION'}
    $label="v$v"
 }else{
    $now=[TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTime]::UtcNow,'China Standard Time')
    $v='local'+$now.ToString('yyyyMMddHHmmss',[Globalization.CultureInfo]::InvariantCulture)
    $label=$v
 }
 Write-Host "Building LinkW-BLE $label"
 Set-Content build/firmware_version.h "#define LINKE_VERSION ""$v""`n#define LINKE_LABEL ""$label""" -Encoding ascii
 if((Get-FileHash "$ble/LIB/libwchble.a").Hash -ne "30AE6BBE3F06283AA0E4091DB2B1F73A0E4E24D007ECEBE2D9D4593A847781D6"){throw 'Unexpected BLE SDK revision'}
 # Keep the factory 8 KiB bootloader. The configuration area starts at 0x1e000.
 # The WCH IAP loads the executable at 0x2000. Keep the vector table,
 # timing-critical BLE code, and the startup decoder in the 112 KiB window.
 $ld=Get-Content "$ble/HAL/Link.ld" -Raw
 $ld=$ld.Replace('FLASH (rx) : ORIGIN = 0x00000000, LENGTH = 448K',@'
 APP (rx) : ORIGIN = 0x00002000, LENGTH = 112K
 FLASH (rx) : ORIGIN = 0x00020000, LENGTH = 320K
'@)
 $ld=$ld.Replace('__stack_size = 2048;','__stack_size = 8192;')
 $ld=$ld.Replace('_einit = .;', 'KEEP(*(.text.handle_reset)) _einit = .;')
 # Use the alignment gap between the reset handler and fixed vector table.
 # Keep the flash helpers inside the uncompressed, cross-reference checked area.
 $ld=$ld.Replace('.vector :',@'
 .early :
 {
    *pages.o(.text.FLASH_Unlock_Fast .text.FLASH_ErasePage_Fast .text.FLASH_ProgramPage_Fast .text.FLASH_Lock_Fast .text.FLASH_Lock)
 } >APP
 ASSERT(ADDR(.early) + SIZEOF(.early) <= 0x2400, "Startup helpers overlap vector table")
 .vector :
'@)
 $split=$ld.IndexOf('.text :')
 if($split -lt 0 -or !$ld.Contains('LENGTH = 112K')){throw 'Unexpected SDK linker script'}
 $ld=$ld.Substring(0,$split).Replace('>FLASH AT>FLASH','>APP').Replace('.vector :','.vector 0x2400 :')+@'
 .expand :
 {
    *expand.o(.text .text.* .rodata .rodata.* .srodata .srodata.*)
    . = ALIGN(4);
    packed_image = .;
 } >APP
 ASSERT(LOADADDR(.vector) == ADDR(.vector), "Vector table not loaded at runtime address")
 ASSERT(LOADADDR(.highcode) == ADDR(.highcode), "Misplaced highcode")
 ASSERT(LOADADDR(.expand) == ADDR(.expand), "Misplaced decoder")
 ASSERT(ADDR(.vector) == 0x2400, "Bad vector base")
 ASSERT(ADDR(.init) == 0x2000 && SIZEOF(.init) <= 1024, "Invalid application entry")
'@ + "`n" + $ld.Substring($split)
 $ld+="`nNOCROSSREFS_TO(.text .expand .early)`nNOCROSSREFS_TO(.data .expand .early)`nNOCROSSREFS_TO(.bss .expand .early)`n"
 Set-Content build/Link.ld $ld -Encoding ascii
 $startup=(Get-Content "$hw/Startup/startup_ch32v20x_D8W.S" -Raw).Replace('_start:',"_start:`n    .option norelax`n    .option norvc")
 $startup=$startup.Replace('    .section    .vector',@'
    .rept 12
    nop
    .endr
    ebreak
    .word 0x2000,0,handle_reset,handle_reset,0,handle_reset
    .word 0x12345678,0x39373533
    .word handle_reset,handle_reset,0,0,handle_reset,0,handle_reset,0
    .word handle_reset,handle_reset
    .ascii "LinkW-BLE "
    .asciz LINKE_LABEL
    .balign 4
    .section    .vector
'@)
 $startup=$startup.Replace('/* Load data section from flash to RAM */',@'
    csrci mstatus, 8
    call expand_app
    /* Load data section from flash to RAM */
'@)
 if(!$startup.Contains('0x39373533') -or !$startup.Contains('call expand_app')){throw 'Unexpected startup code'}
 Set-Content build/start.S ("#include `"firmware_version.h`"`n"+$startup) -Encoding ascii
 $opts=@('-march=rv32imac_zicsr','-mabi=ilp32','-msmall-data-limit=0','-mrelax','-Os','-DDEBUG=0','-Wall','-ffunction-sections','-fdata-sections','-nostartfiles','-DLINKW','-DCH32V20x_D8W','-DCENTRAL_MAX_CONNECTION=0','-Ibuild','-Isrc',"-I$src","-I$src/cmsis","-I$ble/HAL/include","-I$ble/LIB","-I$ble/Peripheral/APP/include","-I$hw/Debug","-I$hw/Core","-I$hw/Peripheral/inc")
 if($Gcc -notmatch 'riscv-wch-elf-$'){
    # Upstream GCC splits FENCE.I out of the base ISA and names the RISC-V
    # machine interrupt ABI differently. Keep WCH's fast ABI on the WCH compiler.
    $opts[0]='-march=rv32imac_zicsr_zifencei'
    $opts+=@('-Dinterrupt(x)=interrupt','-Werror=attributes')
 }
 $files=@('build/start.S','src/board.c','src/channels.c','src/radio.c','src/usb.c',"$src/control.c","$src/cdc.c","$src/dap.c","$src/dtm.c","$src/sdi.c","$src/rvswd.c","$src/cmsis/DAP.c","$src/cmsis/SW_DP.c","$src/cmsis/JTAG_DP.c","$ble/LIB/ble_task_scheduler.S","$ble/HAL/MCU.c","$ble/HAL/RTC.c","$ble/Peripheral/APP/system_ch32v20x.c","$hw/Core/core_riscv.c")
 foreach($mod in 'adc','gpio','rcc','rtc','pwr','bkp','misc','exti','usart'){
    $file="$hw/Peripheral/src/ch32v20x_$mod.c"
    if(Test-Path $file){$files+=$file}
 }
 # Keep pre-initialization code self-contained. Do not let LTO move helpers
 # into the yet-to-be-expanded region. Cross references are checked below.
 & ($Gcc+'gcc.exe') @opts -ffreestanding -fno-builtin -fno-strict-aliasing -fstack-usage -c src/expand.c -o build/expand.o
 if($LASTEXITCODE){throw 'Decoder compilation failed'}
 & ($Gcc+'gcc.exe') @opts -c "$hw/Peripheral/src/ch32v20x_flash.c" -o build/pages.o
 if($LASTEXITCODE){throw 'Flash page support compilation failed'}
 & ($Gcc+'gcc.exe') @opts -flto @files build/expand.o build/pages.o "$ble/LIB/libwchble.a" -T build/Link.ld '-Wl,--gc-sections,-Map=build/LinkW.map' -o build/LinkW.elf
 if($LASTEXITCODE){throw 'LinkW compilation failed'}
 & ($Gcc+'size.exe') build/LinkW.elf
 & ($Gcc+'objcopy.exe') -O binary -j .init -j .early -j .vector -j .highcode -j .expand build/LinkW.elf build/prefix.bin
 if($LASTEXITCODE){throw 'Prefix extraction failed'}
 & ($Gcc+'objcopy.exe') -O binary -R .init -R .early -R .vector -R .highcode -R .expand build/LinkW.elf build/body.bin
 if($LASTEXITCODE){throw 'Body extraction failed'}
 $symbols=& ($Gcc+'nm.exe') -n build/LinkW.elf
 if($LASTEXITCODE){throw 'Symbol check failed'}
 if(!($symbols -match ' T BB_IRQHandler$') -or !($symbols -match ' T LLE_IRQHandler$') -or !($symbols -match ' T USBFS_IRQHandler$')){throw 'Missing BLE interrupt handler'}
 foreach($symbol in 'expand_app','FLASH_Unlock_Fast','FLASH_Lock_Fast','FLASH_Lock','FLASH_ErasePage_Fast','FLASH_ProgramPage_Fast','handle_reset','packed_image'){
    $line=$symbols | Where-Object { $_ -match " $symbol$" }
    if(!$line){throw "Missing $symbol"}
    $address=[Convert]::ToUInt32($line.Split(' ')[0],16)
    if($address -lt 0x2000 -or $address -ge 0x1e000){throw "$symbol outside IAP application"}
    if($symbol -eq 'packed_image' -and $address -ne (0x2000+(Get-Item build/prefix.bin).Length)){throw 'Payload address mismatch'}
 }
 & python pack.py build/prefix.bin build/body.bin build/packed.bin
 if($LASTEXITCODE){throw 'Packaging failed'}
 $dest='../../dist/LinkW'
 New-Item -ItemType Directory -Force $dest | Out-Null
 if(Test-Path "$dest/LinkW-Radio.bin"){throw "Move legacy LinkW-Radio.bin out of $dest before publishing a single image."}
    if (!$AppOnly) {
        $argsHex=@()
        if ($FactoryDir) {$argsHex=@('--factory',$FactoryDir)}
        & python "$PSScriptRoot/../isp_hex.py" LinkW build/packed.bin $dest @argsHex
        if ($LASTEXITCODE) {throw 'LinkW WCHISPStudio HEX generation failed'}
    }
 Copy-Item build/packed.bin "$dest/LinkW-BLE.bin"
 Set-Content "$dest/VERSION" $v -Encoding ascii
 Set-Content "$dest/SHA256SUMS" "$((Get-FileHash "$dest/LinkW-BLE.bin").Hash)  LinkW-BLE.bin" -Encoding ascii
 Write-Host "Experimental LinkW $label single application at 0x2000. Not flashed."
}finally{Pop-Location}
