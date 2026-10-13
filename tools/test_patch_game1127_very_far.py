"""Emulate the patched x86 paths against a supplied, supported client.

Usage: python tools/test_patch_game1127_very_far.py C:/games/btnew/game1127.dll
Requires pefile, keystone-engine and unicorn. Does not launch or modify a client.
"""
import hashlib
from pathlib import Path
import struct
import sys
import unittest
import ctypes
import os
import tempfile

import pefile
from unicorn import Uc, UC_ARCH_X86, UC_MODE_32, UC_HOOK_CODE
from unicorn.x86_const import (UC_X86_REG_EAX, UC_X86_REG_EBX, UC_X86_REG_ECX,
                              UC_X86_REG_EDX, UC_X86_REG_ESI, UC_X86_REG_EDI,
                              UC_X86_REG_EBP, UC_X86_REG_ESP, UC_X86_REG_EIP)

from patch_game1127_very_far import BASE, DISTANCE, build

CLIENT = Path(sys.argv.pop(1))
STACK = 0x3008000
STOP = 0x3100000
OBJECT = 0x3200000


class ClipPatchTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.original = CLIENT.read_bytes()
        cls.output, cls.report = build(cls.original)
        cls.pe = pefile.PE(data=cls.output)
        cls.mapped = cls.pe.get_memory_mapped_image()

    def machine(self):
        u = Uc(UC_ARCH_X86, UC_MODE_32)
        u.mem_map(BASE, self.pe.OPTIONAL_HEADER.SizeOfImage)
        u.mem_write(BASE, self.mapped)
        u.mem_map(0x3000000, 0x10000)
        u.mem_map(STOP, 0x1000)
        u.mem_map(OBJECT, 0x10000)
        u.reg_write(UC_X86_REG_ESP, STACK)
        self.put(u, STACK, STOP)
        for reg, value in [(UC_X86_REG_EBX, 0x123456), (UC_X86_REG_ESI, 0x234567),
                           (UC_X86_REG_EDI, 0x345678), (UC_X86_REG_EBP, 0x456789)]:
            u.reg_write(reg, value)
        return u

    def put(self, u, address, value):
        u.mem_write(address, struct.pack("<I", value & 0xffffffff))

    def get(self, u, address):
        return struct.unpack("<I", u.mem_read(address, 4))[0]

    def cstring(self, u, address):
        return bytes(u.mem_read(address, 64)).split(b"\0", 1)[0]

    def native_return(self, u, pop=0):
        sp = u.reg_read(UC_X86_REG_ESP)
        u.reg_write(UC_X86_REG_EIP, self.get(u, sp))
        u.reg_write(UC_X86_REG_ESP, sp + 4 + pop)

    def run_code(self, u, start, stop=STOP):
        u.emu_start(start, stop, count=100_000)
        self.assertEqual(u.reg_read(UC_X86_REG_EIP), stop, "Execution did not reach expected return")

    def test_pe_and_unchanged_existing_sections(self):
        before = pefile.PE(data=self.original)
        self.assertEqual(len(self.pe.sections), len(before.sections) + 2)
        self.assertEqual(self.pe.sections[-2].Name.rstrip(b"\0"), b".btclip")
        self.assertEqual(self.pe.sections[-1].Name.rstrip(b"\0"), b".btterr")
        self.assertEqual(self.pe.sections[-2].Characteristics, 0x60000020)
        self.assertEqual(self.pe.sections[-1].Characteristics, 0xc0000040)
        self.assertEqual(self.pe.OPTIONAL_HEADER.AddressOfEntryPoint, before.OPTIONAL_HEADER.AddressOfEntryPoint)
        self.assertEqual(self.pe.generate_checksum(), self.pe.OPTIONAL_HEADER.CheckSum)
        expected = bytearray(self.original)
        for change in self.report["changes"]:
            offset = before.get_offset_from_rva(int(change["va"], 16) - BASE)
            data = bytes.fromhex(change["after"])
            expected[offset:offset + len(data)] = data
        # Every byte in all pre-existing sections is preserved except listed hooks.
        for s in before.sections:
            a, b = s.PointerToRawData, s.PointerToRawData + s.SizeOfRawData
            self.assertEqual(self.output[a:b], expected[a:b])
        self.assertEqual(build(self.original)[0], self.output)

    @unittest.skipUnless(os.name == "nt", "Requires the Windows image loader")
    def test_windows_accepts_image_layout(self):
        from ctypes import wintypes as w
        k = ctypes.WinDLL("kernel32", use_last_error=True)
        k.CreateFileW.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD, w.LPVOID, w.DWORD, w.DWORD, w.HANDLE]
        k.CreateFileW.restype = w.HANDLE
        k.CreateFileMappingW.argtypes = [w.HANDLE, w.LPVOID, w.DWORD, w.DWORD, w.DWORD, w.LPCWSTR]
        k.CreateFileMappingW.restype = w.HANDLE
        k.CloseHandle.argtypes = [w.HANDLE]
        with tempfile.TemporaryDirectory(prefix="bt-image-test-") as directory:
            path = Path(directory) / "client.dll"
            path.write_bytes(self.output)
            handle = k.CreateFileW(str(path), 0x80000000, 7, None, 3, 0, None)
            self.assertNotEqual(handle, ctypes.c_void_p(-1).value)
            try:
                mapping = k.CreateFileMappingW(handle, None, 0x1000002, 0, 0, None)
                error = ctypes.get_last_error()
                try:
                    self.assertTrue(mapping, f"Windows rejected SEC_IMAGE: error {error}")
                finally:
                    if mapping:
                        k.CloseHandle(mapping)
            finally:
                k.CloseHandle(handle)

    def test_unknown_and_already_patched_clients_are_rejected(self):
        corrupt = bytearray(self.original)
        corrupt[0x4516b6 - BASE] ^= 1
        for image in (bytes(corrupt), self.output):
            with self.assertRaisesRegex(ValueError, "Unsupported input"):
                build(image)

    def test_setter_getter_and_preserved_registers(self):
        for index, distance in enumerate((8000, 12000, 20000, 50000, 100000)):
            with self.subTest(index=index):
                u = self.machine()
                u.reg_write(UC_X86_REG_EAX, index)
                self.run_code(u, 0x4516b6)
                self.assertEqual(self.get(u, DISTANCE), distance)
                self.assertEqual(u.reg_read(UC_X86_REG_ESP), STACK + 4)
                u.reg_write(UC_X86_REG_ESP, STACK)
                self.run_code(u, 0x4516e2)
                self.assertEqual(u.reg_read(UC_X86_REG_EAX), index)
                for reg, value in [(UC_X86_REG_EBX, 0x123456), (UC_X86_REG_ESI, 0x234567),
                                   (UC_X86_REG_EDI, 0x345678), (UC_X86_REG_EBP, 0x456789)]:
                    self.assertEqual(u.reg_read(reg), value)
        for invalid in (-1, 5, 100):
            u = self.machine()
            self.put(u, DISTANCE, 20000)
            u.reg_write(UC_X86_REG_EAX, invalid & 0xffffffff)
            self.run_code(u, 0x4516b6)
            self.assertEqual(self.get(u, DISTANCE), 20000)

    def test_in_game_menu_appends_only_very_far(self):
        u = self.machine()
        calls = []
        self.put(u, STACK, 0x953a68)  # Original Far label is already pushed.
        self.put(u, OBJECT + 0xd4, OBJECT + 0x1000)
        u.reg_write(UC_X86_REG_ESI, OBJECT)
        u.reg_write(UC_X86_REG_EAX, OBJECT + 0x1000)

        def native(u, address, size, context):
            if address == 0x50cc6f:
                calls.append((u.reg_read(UC_X86_REG_EAX),
                              self.cstring(u, self.get(u, u.reg_read(UC_X86_REG_ESP) + 4))))
                self.native_return(u, 4)
        u.hook_add(UC_HOOK_CODE, native)
        self.run_code(u, 0x534f9f, 0x534fa4)
        self.assertEqual(calls, [(OBJECT + 0x1000, name) for name in (b"Far", b"Very Far", b"Extreme")])
        self.assertEqual(u.reg_read(UC_X86_REG_ESP), STACK + 4)

    def test_login_menu_string_lifetime_and_stack(self):
        u = self.machine()
        calls = []
        u.reg_write(UC_X86_REG_EBP, STACK + 0x1000)
        u.reg_write(UC_X86_REG_EBX, OBJECT)
        u.reg_write(UC_X86_REG_ESI, OBJECT + 0x144)
        u.reg_write(UC_X86_REG_EDI, 0)

        def native(u, address, size, context):
            sp = u.reg_read(UC_X86_REG_ESP)
            if address == 0x4043e5:
                calls.append(self.cstring(u, self.get(u, sp + 4)))
                self.assertEqual(u.reg_read(UC_X86_REG_ECX), STACK + 0x1000 - 0x28)
                self.native_return(u, 4)
            elif address == 0x426e3f:
                self.assertEqual(u.reg_read(UC_X86_REG_EAX), OBJECT + 0x144)
                self.assertEqual(self.get(u, STACK + 0x1000 - 4), 0x12)
                calls.append("append")
                self.native_return(u, 4)
            elif address == 0x40510c:
                self.assertEqual(self.get(u, sp + 4), 1)
                self.assertEqual(self.get(u, sp + 8), 0)
                calls.append("destroy")
                self.native_return(u, 8)
        u.hook_add(UC_HOOK_CODE, native)
        self.run_code(u, 0x55e80b, 0x55e811)
        self.assertEqual(calls, [b"Very Far", "append", "destroy", b"Extreme", "append", "destroy"])
        self.assertEqual(u.reg_read(UC_X86_REG_ESI), OBJECT + 0x184)
        self.assertEqual(u.reg_read(UC_X86_REG_ESP), STACK)
        self.assertEqual(self.get(u, STACK + 0x1000 - 4), 0xffffffff)

    def test_save_reload_roundtrip_all_choices(self):
        for ui_index, (distance, stored_index) in enumerate(((8000, 2), (12000, 1), (20000, 0), (50000, 3), (100000, 4))):
            with self.subTest(ui_index=ui_index):
                u = self.machine()
                self.put(u, DISTANCE, distance)
                u.reg_write(UC_X86_REG_ESI, 3)
                saved = []

                def save(u, address, size, context):
                    if address == 0x4100b0:
                        sp = u.reg_read(UC_X86_REG_ESP)
                        saved.append(tuple(self.get(u, sp + i) for i in (4, 8, 12)))
                        self.native_return(u)
                handle = u.hook_add(UC_HOOK_CODE, save)
                self.run_code(u, 0x4519ee, 0x451a01)
                self.assertEqual(saved, [(3, 1, stored_index)])
                u.hook_del(handle)
                u.reg_write(UC_X86_REG_ESP, STACK)

                def load(u, address, size, context):
                    if address == 0x40ffbe:
                        self.native_return(u)
                    elif address == 0x4100f6:
                        sp = u.reg_read(UC_X86_REG_ESP)
                        group, item = self.get(u, sp + 4), self.get(u, sp + 8)
                        u.reg_write(UC_X86_REG_EAX, stored_index if (group, item) == (3, 1) else 0)
                        self.native_return(u)
                u.hook_add(UC_HOOK_CODE, load)
                self.run_code(u, 0x410065)
                self.assertEqual(self.get(u, 0xf966b8), ui_index)
                self.put(u, DISTANCE, 0)
                self.run_code(u, 0x451999, 0x4519a3)
                self.assertEqual(self.get(u, DISTANCE), distance)

    def test_outdoor_environment_range_is_100k_for_very_far(self):
        for cap in (8000, 12000, 20000, 50000, 100000):
            for environment in (4000, 16000, 20000, 50000, 0x7fffffff):
                u = self.machine()
                u.reg_write(UC_X86_REG_EBP, STACK + 0x1000)
                u.reg_write(UC_X86_REG_EDI, 0)
                self.put(u, DISTANCE, cap)
                self.put(u, self.report["symbols"]["terrain_view"], 100000)
                self.put(u, self.report["symbols"]["terrain_view"] + 4, 100000)
                self.put(u, 0xabbe10, 0)
                self.put(u, STACK + 0x1000 - 8, environment)
                self.put(u, STACK + 0x1000 - 0x14, 0)
                self.run_code(u, 0x48e505, 0x48e528)
                expected = cap if cap >= 50000 else min(environment, cap)
                self.assertEqual(self.get(u, STACK + 0x1000 - 8), expected)
                self.assertEqual(u.reg_read(UC_X86_REG_ESP), STACK)

    def test_dungeon_underwater_invalid_region_and_zero_not_scaled(self):
        for region, zone_type, underwater, environment in ((0, 2, 0, 16000),
                (0, 0, 1, 6000), (-1, 0, 0, 16000), (0, 0, 0, 0), (0, 0, 0, -1)):
            u = self.machine()
            u.reg_write(UC_X86_REG_EBP, STACK + 0x1000)
            u.reg_write(UC_X86_REG_EDI, region & 0xffffffff)
            self.put(u, DISTANCE, 100000)
            self.put(u, 0xabbe10, zone_type)
            self.put(u, STACK + 0x1000 - 8, environment)
            self.put(u, STACK + 0x1000 - 0x14, underwater)
            self.run_code(u, 0x48e505, 0x48e528)
            self.assertEqual(self.get(u, STACK + 0x1000 - 8), environment & 0xffffffff)


if __name__ == "__main__":
    unittest.main(verbosity=2)
