/* WCH-LinkE IAP enters the application via a software interrupt. */
.section .init,"ax",@progbits
.global _start
.option norvc
_start:
    j reset
    .rept 12
    nop
    .endr
    ebreak
    .word _start, 0, fault, fault, 0, fault
    /* IAP checks these two reserved vector slots before jumping. */
    .word 0x12345678, 0x39373533
    .word fault, fault, 0, 0, fault, 0, fault, 0
fault:
    j fault
reset:
    csrci mstatus, 8
    la sp, _stack
    la t0, fault
    csrw mtvec, t0
    la a0, _load
    la a1, _data
    la a2, _edata
1:  bgeu a1, a2, 2f
    lw t0, 0(a0)
    sw t0, 0(a1)
    addi a0, a0, 4
    addi a1, a1, 4
    j 1b
2:  la a1, _bss
    la a2, _end
3:  bgeu a1, a2, 4f
    sw zero, 0(a1)
    addi a1, a1, 4
    j 3b
4:  li t0, 0x1f
    csrw 0xbc0, t0
    li t0, 0x1800
    csrw mstatus, t0
    la t0, main
    csrw mepc, t0
    mret
