"""Exercise the emitted x86 world-entry payload in a synthetic client."""
import json
from pathlib import Path
import random
import struct
import subprocess
import unittest
import zlib

from keystone import Ks, KS_ARCH_X86, KS_MODE_32
from unicorn import Uc, UC_ARCH_X86, UC_HOOK_CODE, UC_MODE_32
from unicorn.x86_const import UC_X86_REG_EAX, UC_X86_REG_ECX, UC_X86_REG_EIP, UC_X86_REG_ESP

ROOT = Path(__file__).resolve().parents[2]
CODE = 0x2a000000
DATA = 0x2b000000
STACK = 0x33000000
HEAP = 0x34000000
STOP = 0x400100
THREAD = 7


def payload():
    return json.loads(subprocess.check_output(
        ["node", "--input-type=module", "-e",
         'import {worldEntryPayload as p} from "./apps/launcher/node-src/native/world-entry-payload.ts";'
         'console.log(JSON.stringify(p))'], cwd=ROOT))


class Client:
    def __init__(self, image):
        self.cpu = Uc(UC_ARCH_X86, UC_MODE_32)
        self.cpu.mem_map(0, 4096)  # FS-relative thread ID in this flat x86 fixture
        self.cpu.mem_map(0x400000, 0x400000)
        self.cpu.mem_map(CODE, 0x100000)
        self.cpu.mem_map(DATA, 0x1000)
        self.cpu.mem_map(STACK, 0x10000)
        self.cpu.mem_map(HEAP, 0x100000)
        self.write_u32(0x24, THREAD)
        self.write_u32(0x79c198, 0x400200)
        self.cpu.mem_write(0x400200, b"\xb8\x07\0\0\0\xc3")
        self.cursor = HEAP + 0x20000
        self.fallbacks = 0
        self.log_calls = []
        self.reject_next_open = False
        self.call_targets = {}
        binary = bytearray.fromhex(image["code"])
        for offset, code, data in image["relocations"]:
            value = struct.unpack_from("<I", binary, offset)[0]
            value += code * (CODE-image["codeBase"]) + data * (DATA-image["dataBase"])
            struct.pack_into("<I", binary, offset, value & 0xffffffff)
        self.cpu.mem_write(CODE, bytes(binary))
        for hook in image["writes"]:
            rel32 = struct.unpack_from("<i", bytes.fromhex(hook["bytes"]), 1)[0]
            self.call_targets[hook["address"]] = (
                hook["address"] + 5 + rel32 + CODE-image["codeBase"])
        self.cpu.hook_add(UC_HOOK_CODE, self.engine_call, begin=0x400000, end=0x7fffff)

    def write_u32(self, address, *values):
        self.cpu.mem_write(address, struct.pack("<" + "I"*len(values), *values))

    def u32(self, address):
        return struct.unpack("<I", self.cpu.mem_read(address, 4))[0]

    def args(self, count):
        sp = self.cpu.reg_read(UC_X86_REG_ESP)
        return struct.unpack("<" + "I"*count, self.cpu.mem_read(sp+4, count*4))

    def return_from_engine(self, value, callee_stack_bytes=0):
        sp = self.cpu.reg_read(UC_X86_REG_ESP)
        self.cpu.reg_write(UC_X86_REG_EAX, value & 0xffffffff)
        self.cpu.reg_write(UC_X86_REG_EIP, self.u32(sp))
        self.cpu.reg_write(UC_X86_REG_ESP, sp+4+callee_stack_bytes)

    def engine_call(self, _, address, _size, _userdata):
        if address == 0x769b30:
            size, = self.args(1)
            pointer = self.cursor
            self.cursor += (size+63) & -64
            if self.cursor >= HEAP + 0x100000:
                raise RuntimeError("Fixture heap exhausted")
            self.return_from_engine(pointer)
        elif address == 0x769b50:
            self.return_from_engine(0)
        elif address == 0x773610:
            dest, source, size = self.args(3)
            self.cpu.mem_write(dest, bytes(self.cpu.mem_read(source, size)))
            self.return_from_engine(dest)
        elif address == 0x773ae0:
            dest, value, size = self.args(3)
            self.cpu.mem_write(dest, bytes([value & 255])*size)
            self.return_from_engine(dest)
        elif address == 0x733f97:
            self.fallbacks += 1
            self.return_from_engine(-3)
        elif address == 0x731a0e:
            self.fallbacks += 1
            self.return_from_engine(23, 4)
        elif address == 0x731199:
            self.log_calls.append("open")
            failed = self.reject_next_open
            self.reject_next_open = False
            self.return_from_engine(0 if failed else 0xcafe)
        elif address in (0x770ea2, 0x7716da):
            self.log_calls.append("flush" if address == 0x770ea2 else "close")
            self.return_from_engine(0)

    def call(self, site, *args, ecx=0):
        sp = STACK+0xff00
        self.write_u32(sp, STOP, *args)
        self.cpu.reg_write(UC_X86_REG_ESP, sp)
        self.cpu.reg_write(UC_X86_REG_ECX, ecx)
        self.cpu.emu_start(self.call_targets[site], STOP, timeout=3_000_000, count=5_000_000)
        if self.cpu.reg_read(UC_X86_REG_EIP) != STOP:
            raise RuntimeError(f"Payload did not return from call {site:#x}")
        return self.cpu.reg_read(UC_X86_REG_EAX)


class PayloadTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.image = payload()

    def test_numbered_sections_keep_first_match_and_reset_on_reused_stream(self):
        game = Client(self.image)
        reader, selector, data, name = HEAP, HEAP+0x100, HEAP+0x200, HEAP+0x400
        game.write_u32(selector, reader)

        def put_data(contents):
            game.cpu.mem_write(data, contents)
            game.write_u32(reader, 0, len(contents), 0, data)

        def select(section):
            game.cpu.mem_write(name, section + bytes(1))
            return game.call(0x4f82b5, name, ecx=selector)

        contents = b"; maps\r\n[ZONE000]\r\na=1\r\n[zone012] comment\nb=2\n[zone012]\nb=3"
        put_data(contents)
        self.assertEqual(select(b"zone000"), 1)
        self.assertEqual(game.u32(selector+0x88), contents.index(b"a=1"))
        self.assertEqual(select(b"zone012"), 1)
        self.assertEqual(game.u32(reader+8), contents.index(b"b=2"))
        self.assertEqual(select(b"zone400"), 0)
        self.assertEqual(game.u32(reader+8), len(contents))
        self.assertEqual(bytes(game.cpu.mem_read(reader+0x11, 1)), b"\x01")

        replacement = b"[zone012]\nb=9\n[zone000]\na=7\n".ljust(len(contents), b" ")
        put_data(replacement)  # same reader, backing buffer and length
        self.assertEqual(select(b"zone000"), 1)
        self.assertEqual(select(b"zone012"), 1)
        self.assertEqual(game.u32(reader+8), replacement.index(b"b=9"))
        self.assertEqual(select(b"unknown"), 23)
        self.assertEqual(game.fallbacks, 1)

    def test_scoped_log_flushes_on_exit_and_retries_failed_open(self):
        game = Client(self.image)
        log_open, flush, close = (game.call_targets[s] for s in (0x4e986a, 0x4e98a9, 0x4e98af))
        # The stock interface creator's fixture emits two successful log lines.
        native = Ks(KS_ARCH_X86, KS_MODE_32)
        line = f"""
            push 0x1e
            push 0x93b438
            push 0x94c96c
            call {log_open}
            add esp, 12
            test eax, eax
            je {{next}}
            push eax
            push eax
            call {flush}
            add esp, 4
            call {close}
            add esp, 4
        {{next}}:
        """
        source = "".join(line.format(next=f"line{i}") for i in range(3)) + "ret"
        game.cpu.mem_write(0x47e10f, bytes(native.asm(source, addr=0x47e10f)[0]))
        game.reject_next_open = True
        game.call(0x493efd, 1, 2, 3, 1, 5)
        self.assertEqual(game.log_calls, ["open", "open", "close"])
        self.assertEqual(game.u32(DATA), 0)
        self.assertEqual(game.u32(DATA+4), 0)
        game.log_calls.clear()
        game.call(0x493efd, 1, 2, 3, 0, 5)
        self.assertEqual(game.log_calls, ["open", "flush", "close"] * 3)

    def test_relocated_decoder_matches_zlib_and_falls_back_on_errors(self):
        game = Client(self.image)
        game.write_u32(DATA+8, THREAD)
        input_buffer, output, size = HEAP, HEAP+0x10000, HEAP+0x1f000
        random_bytes = random.Random(1427).randbytes(8192)
        for contents in (bytes(32000), random_bytes, b"zoning asset fixture" * 1000):
            encoded = zlib.compress(contents)
            game.cpu.mem_write(input_buffer, encoded)
            game.write_u32(size, len(contents)+16)
            self.assertEqual(game.call(0x7325bb, output, size, input_buffer, len(encoded)), 0)
            self.assertEqual(game.u32(size), len(contents))
            self.assertEqual(bytes(game.cpu.mem_read(output, len(contents))), contents)
        self.assertEqual(game.fallbacks, 0)

        game.cpu.mem_write(input_buffer, b"corrupt zlib")
        game.write_u32(size, 17)
        self.assertEqual(game.call(0x7325bb, output, size, input_buffer, 12), 0xfffffffd)
        self.assertEqual(game.u32(size), 17)
        game.write_u32(DATA+8, 0)
        self.assertEqual(game.call(0x7325bb, output, size, input_buffer, 12), 0xfffffffd)
        self.assertEqual(game.fallbacks, 2)


if __name__ == "__main__":
    unittest.main()
