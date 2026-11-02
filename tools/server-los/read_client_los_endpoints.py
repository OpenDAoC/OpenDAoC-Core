"""Read-only game1127 endpoint inspection for an explicitly selected test client.

Pointer decoding runs in a local Unicorn emulator; no code or memory is written
to the client. Layout is specific to the SHA256 below. It does not invoke LoS.
"""
import argparse
import ctypes
import ctypes.wintypes as wt
import hashlib
import json
import struct
from pathlib import Path
import pefile
from unicorn import Uc, UC_ARCH_X86, UC_MODE_32, UC_HOOK_MEM_INVALID
from unicorn.x86_const import UC_X86_REG_ESP, UC_X86_REG_EAX, UC_X86_REG_EIP

parser = argparse.ArgumentParser()
parser.add_argument('--pid', type=int, required=True)
parser.add_argument('--ids', type=int, nargs='+', required=True)
parser.add_argument('--binary', type=Path, default=Path(r'C:\games\btnew\game1127.dll'))
args = parser.parse_args()
digest = hashlib.sha256(args.binary.read_bytes()).hexdigest()
if digest != '1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb':
    raise RuntimeError('Unverified client image')
k = ctypes.WinDLL('kernel32', use_last_error=True)
k.OpenProcess.restype = wt.HANDLE
k.ReadProcessMemory.argtypes = [wt.HANDLE, wt.LPCVOID, wt.LPVOID, ctypes.c_size_t, ctypes.POINTER(ctypes.c_size_t)]
k.CloseHandle.argtypes = [wt.HANDLE]
handle = k.OpenProcess(0x410, False, args.pid)
if not handle:
    raise OSError(ctypes.get_last_error())

def read(address, size):
    data = ctypes.create_string_buffer(size)
    count = ctypes.c_size_t()
    if not k.ReadProcessMemory(handle, ctypes.c_void_p(address), data, size, ctypes.byref(count)) or count.value != size:
        raise OSError(f'Cannot read {address:#x}+{size}')
    return data.raw

def u32(address):
    return struct.unpack('<I', read(address, 4))[0]

try:
    pe = pefile.PE(str(args.binary), fast_load=True)
    base = pe.OPTIONAL_HEADER.ImageBase
    image = pe.get_memory_mapped_image()
    size = (len(image) + 4095) & ~4095
    uc = Uc(UC_ARCH_X86, UC_MODE_32)
    uc.mem_map(base, size)
    uc.mem_write(base, image)
    def invalid_memory(machine, access, address, length, value, user):
        print(f'Emulator unmapped access {address:#x}+{length} at {machine.reg_read(UC_X86_REG_EIP):#x}', flush=True)
        return False
    uc.hook_add(UC_HOOK_MEM_INVALID, invalid_memory)
    stack = 0x70000000
    uc.mem_map(stack, 0x10000)
    stop = stack + 0x8000
    pages = set()

    def mirror(address):
        page = address & ~4095
        if base <= page < base + size:
            return
        if page not in pages:
            uc.mem_map(page, 4096)
            pages.add(page)
        uc.mem_write(page, read(page, 4096))

    def decode(wrapper):
        # 0x435afa -> 0x435df4 -> virtual getter 0x4b68d2.
        mirror(wrapper)
        mirror(wrapper + 24)
        getter = u32(u32(wrapper) + 4)
        if getter != 0x4b68d2 or read(getter, 48) != image[getter-base:getter-base+48]:
            raise RuntimeError('Unexpected object pointer getter')
        for offset in (4, 8, 12, 20):
            mirror(u32(wrapper + offset))
        esp = stack + 0x4000
        uc.mem_write(esp, struct.pack('<II', stop, wrapper))
        uc.reg_write(UC_X86_REG_ESP, esp)
        uc.emu_start(getter, stop, timeout=100000, count=10000)
        return uc.reg_read(UC_X86_REG_EAX)

    count = u32(0xaa4c5c)
    if count > 2000:
        raise RuntimeError('Invalid client entity count')
    table = u32(u32(0x10497f4)) ^ 0x2e2d
    wanted = set(args.ids)
    found = []
    for index in range(count):
        wrapper = u32(table + index * 4)
        if not wrapper:
            continue
        entity = decode(wrapper)
        oid = u32(entity + 0x1a48)
        if oid not in wanted:
            continue
        tall = struct.unpack('<h', read(entity + 0x171c, 2))[0]
        visual = struct.unpack('<h', read(entity + 0x1764, 2))[0]
        root = u32(0x20d6f28 + visual * 4) if visual > 0 else 0
        position = struct.unpack('<fff', read(root + 0x90, 12)) if root else None
        found.append(dict(object_id=oid, entity=hex(entity), model=u32(entity + 0x17f0), active=struct.unpack('<h', read(entity+0x1946,2))[0],
                          tall=tall, eye_offset=int(tall * 4 / 5) or 64,
                          visual_handle=visual, visual_root=hex(root), native_visual_xyz=position,
                          flying=read(entity+0x19de,1)[0], underwater=read(entity+0x1760,1)[0]))
    print(json.dumps(dict(pid=args.pid, client_sha256=digest, world_mode=u32(0x1495824), entities=found,
                         missing_ids=sorted(wanted-{x['object_id'] for x in found}),
                         limitation='Unsynchronized read-only snapshot; native coordinates use Z-down. No LoS execution.'), indent=2))
finally:
    k.CloseHandle(handle)
