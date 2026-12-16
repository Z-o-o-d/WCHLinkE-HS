ENTRY(_start)
MEMORY {
    FLASH (rx) : ORIGIN = 0x2000, LENGTH = 112K
    RAM (rwx)  : ORIGIN = 0x20000000, LENGTH = 32K
}
SECTIONS {
    .text : {
        KEEP(*(.init))
        *(.text .text.*)
        *(.rodata .rodata.* .srodata .srodata.*)
        . = ALIGN(4);
    } > FLASH
    .data : {
        _data = .;
        *(.data .data.* .sdata .sdata.*)
        . = ALIGN(4);
        _edata = .;
    } > RAM AT>FLASH
    _load = LOADADDR(.data);
    .bss (NOLOAD) : {
        _bss = .;
        *(.bss .bss.* .sbss .sbss.* COMMON)
        . = ALIGN(4);
        _end = .;
    } > RAM
    _stack = ORIGIN(RAM) + LENGTH(RAM);
    ASSERT(_end + 4096 <= _stack, "Stack too small")
    ASSERT(_start == 0x2000, "WCH IAP entry moved")
}
