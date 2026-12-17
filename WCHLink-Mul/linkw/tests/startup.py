"""Optional RISC-V smoke test of the packaged app (unicorn, pyelftools).
The Flash register page is simulated as idle RAM. No chip or USB I/O.
"""
from pathlib import Path
import ctypes
import struct
from unicorn import Uc, UC_ARCH_RISCV, UC_MODE_RISCV32, UC_HOOK_MEM_WRITE, UC_PROT_ALL
from unicorn.riscv_const import UC_RISCV_REG_PC
from elftools.elf.elffile import ELFFile

build = Path(__file__).resolve().parents[1] / "build"
with (build/"LinkW.elf").open("rb") as f:
    elf = ELFFile(f)
    syms = {s.name: s.entry.st_value for s in elf.get_section_by_name(".symtab").iter_symbols()}
    initialized = elf.get_section_by_name(".data").data()
image = (build/"packed.bin").read_bytes()
body = (build/"body.bin").read_bytes()
base = 0x2000
target = 0x20000
ram = 0x20000000
size = (len(body)+255) & ~255
# Run up to, but not including, the vendor-specific pipeline control CSR.
stop = base + image.index(bytes.fromhex("739002bc"), 120, 1024)
assert struct.unpack_from("<I",image,56)[0] == base
flash = ctypes.create_string_buffer(0x78000)
cpu = Uc(UC_ARCH_RISCV, UC_MODE_RISCV32)
for addr in [0,0x08000000]:
    cpu.mem_map_ptr(addr, len(flash), UC_PROT_ALL, ctypes.addressof(flash))
cpu.mem_map(ram, 65536)
cpu.mem_map(0x40022000, 4096)
cpu.mem_map(0x40010000, 0x3000)
cpu.mem_map(0x40021000, 4096)
cpu.mem_map(0xe000e000, 4096)
cpu.mem_write(0x40010808, struct.pack("<I",16))
cpu.mem_write(base,image)
recover = False
writes = set()
def check_write(cpu, access, address, n, value, user):
    address &= ~0x08000000
    if recover:
        assert 0x77f00 <= address and address+n <= 0x78000
        return
    assert target <= address and address+n <= target+size,hex(address)
    writes.add(address//256)
for addr in [0,0x08000000]:
    cpu.hook_add(UC_HOOK_MEM_WRITE,check_write,begin=addr,end=addr+len(flash)-1)

def run():
    writes.clear()
    cpu.mem_write(ram,b"\xa5"*65536)
    cpu.emu_start(base,stop,timeout=15000000)
    pc=cpu.reg_read(UC_RISCV_REG_PC)
    assert pc==stop,hex(pc)
    assert cpu.mem_read(target,len(body)) == body
    assert cpu.mem_read(ram,len(initialized)) == initialized
    assert not any(cpu.mem_read(syms["_sbss"],syms["_ebss"]-syms["_sbss"]))
    print(f"PASS startup to {pc:#x}, {len(writes)} extended pages, .data and .bss correct")
run()
run()
assert not writes
cpu.mem_write(target+273,bytes([body[273]^1]))
run()
assert writes=={target//256+1}
# Verify the physical recovery path with a synthetic boot selection record.
recover = True
saved=bytearray(range(256))
saved[8:14]=b"@WCH\x01\x5a"
cpu.mem_write(0x77f00,bytes(saved))
cpu.mem_write(0x40010808,bytes(4))
def reset(cpu,access,address,n,value,user):
    assert value==0xbeef0080
    cpu.emu_stop()
cpu.hook_add(UC_HOOK_MEM_WRITE,reset,begin=0xe000e048,end=0xe000e04b)
cpu.emu_start(base,stop,timeout=3000000)
saved[13]=0xa5
assert cpu.mem_read(0x77f00,256)==saved
assert cpu.reg_read(UC_RISCV_REG_PC)!=stop
print("PASS ModeS recovery changes only the boot selection byte")
