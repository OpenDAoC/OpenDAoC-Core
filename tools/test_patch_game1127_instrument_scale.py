"""Test the instrument scale patch without launching or modifying a client."""
from __future__ import annotations

import hashlib
from pathlib import Path
import struct
import sys
import unittest

import pefile
from unicorn import Uc, UC_ARCH_X86, UC_MODE_32
from unicorn.x86_const import (
    UC_X86_REG_EBP,
    UC_X86_REG_EBX,
    UC_X86_REG_ESI,
    UC_X86_REG_EIP,
    UC_X86_REG_ESP,
)

from patch_game1127_instrument_scale import (
    BASE,
    DEFAULT_SCALE,
    EQUIPMENT_FLAGS_OFFSET,
    INSTRUMENT_EQUIPMENT_FLAGS,
    INSTRUMENT_SCALE,
    OBJECT_TABLE,
    OBJECT_RECORD_SIZE,
    SCALE_CONTINUATION,
    build,
)


CLIENT = Path(sys.argv.pop(1)) if len(sys.argv) > 1 else Path("game1127.dll")
STACK = 0x3000000
FRAME = STACK + 0x1000


class InstrumentScaleTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.original = CLIENT.read_bytes()
        cls.output, cls.report = build(cls.original)
        cls.original_pe = pefile.PE(data=cls.original)
        cls.output_pe = pefile.PE(data=cls.output)

    def machine(self):
        u = Uc(UC_ARCH_X86, UC_MODE_32)
        image_size = self.output_pe.OPTIONAL_HEADER.SizeOfImage
        u.mem_map(BASE, image_size)
        u.mem_write(BASE, self.output_pe.get_memory_mapped_image())
        u.mem_map(STACK, 0x10000)
        u.reg_write(UC_X86_REG_EBP, FRAME)
        u.reg_write(UC_X86_REG_ESP, STACK + 0x8000)
        u.reg_write(UC_X86_REG_ESI, 0x12345678)
        return u

    @staticmethod
    def put_word(u, address, value):
        u.mem_write(address, struct.pack("<H", value))

    @staticmethod
    def get_dword(u, address):
        return struct.unpack("<I", u.mem_read(address, 4))[0]

    def run_renderer_scale_stub(self, stance, hand):
        u = self.machine()
        model_offset = 227 * OBJECT_RECORD_SIZE
        u.reg_write(UC_X86_REG_EBX, model_offset)
        equipment_flags = (hand << 8) | stance
        self.put_word(
            u,
            OBJECT_TABLE + model_offset + EQUIPMENT_FLAGS_OFFSET,
            equipment_flags,
        )
        u.emu_start(self.report["symbols"]["instrument_scale"], SCALE_CONTINUATION, count=100)
        self.assertEqual(u.reg_read(UC_X86_REG_EIP), SCALE_CONTINUATION)
        self.assertEqual(u.reg_read(UC_X86_REG_ESI), 0x12345678)
        return self.get_dword(u, FRAME + 0x64)

    def test_instrument_models_use_one_scale_without_changing_slot_state(self):
        self.assertEqual(self.run_renderer_scale_stub(0, 1), INSTRUMENT_SCALE)
        self.assertEqual(self.run_renderer_scale_stub(1, 2), DEFAULT_SCALE)

    def test_patch_has_one_audited_site_and_preserves_input(self):
        self.assertEqual(hashlib.sha256(self.original).hexdigest(), self.report["input_sha256"])
        self.assertEqual(len(self.output_pe.sections), len(self.original_pe.sections) + 1)
        self.assertEqual(self.output_pe.sections[-1].Name.rstrip(b"\0"), b".btinst")
        self.assertEqual(len(self.report["changes"]), 1)
        self.assertEqual(self.report["changes"][0]["va"], "0x422889")
        self.assertEqual(self.original, CLIENT.read_bytes())

    def test_unknown_and_already_patched_clients_are_rejected(self):
        corrupt = bytearray(self.original)
        corrupt[0x422889 - BASE] ^= 1
        for image in (bytes(corrupt), self.output):
            with self.assertRaisesRegex(ValueError, "Unsupported input"):
                build(image)


if __name__ == "__main__":
    unittest.main(verbosity=2)
