"""Exercise the same gameplay hooks at runtime heap addresses, without a DLL edit."""
import struct
import unittest
import pefile
from unicorn import Uc, UC_ARCH_X86, UC_MODE_32
from unicorn.x86_const import *
import test_patch_game1127_terrain as terrain
from patch_game1127_very_far import build, BASE
from export_game1127_draw_distance import export


class RuntimeTests(terrain.TerrainTests):
    @classmethod
    def setUpClass(cls):
        cls.original = terrain.clip.CLIENT.read_bytes()
        cls.output = build(cls.original)[0]  # Only for inherited rejection test.
        cls.pe = pefile.PE(data=cls.original)
        cls.code_base, cls.data_base = 0x38000000, 0x39000000
        _, cls.report = build(cls.original, runtime_code=cls.code_base, runtime_data=cls.data_base)
        cls.mapped = bytearray(cls.pe.get_memory_mapped_image())
        for change in cls.report['changes']:
            address = int(change['va'],16)-BASE
            cls.mapped[address:address+len(bytes.fromhex(change['after']))] = bytes.fromhex(change['after'])

    def machine(self):
        u=Uc(UC_ARCH_X86,UC_MODE_32)
        u.mem_map(BASE, self.pe.OPTIONAL_HEADER.SizeOfImage)
        u.mem_write(BASE, bytes(self.mapped))
        for address,size in ((self.code_base,len(self.report['code'])),
                             (self.data_base,self.report['data_size']),
                             (0x3000000,0x10000),(terrain.clip.STOP,0x1000),(terrain.clip.OBJECT,0x10000)):
            u.mem_map(address,(size+4095)//4096*4096)
        u.mem_write(self.code_base,self.report['code'])
        u.reg_write(UC_X86_REG_ESP,terrain.clip.STACK)
        self.put(u,terrain.clip.STACK,terrain.clip.STOP)
        for reg,value in ((UC_X86_REG_EBX,0x123456),(UC_X86_REG_ESI,0x234567),
                          (UC_X86_REG_EDI,0x345678),(UC_X86_REG_EBP,0x456789)):
            u.reg_write(reg,value)
        return u

    def test_pe_and_unchanged_existing_sections(self):
        # Independently assemble at heap addresses, then compare against the
        # exported payload's relocation formula used by both launchers.
        payload=export(self.original)
        def relocate(hexdata, entries):
            output=bytearray.fromhex(hexdata)
            for offset,c,d in entries:
                value=struct.unpack_from('<I',output,offset)[0]
                value+=c*(self.code_base-payload['codeBase'])+d*(self.data_base-payload['dataBase'])
                struct.pack_into('<I',output,offset,value&0xffffffff)
            return bytes(output)
        self.assertEqual(relocate(payload['code'],payload['relocations']),self.report['code'])
        for write,change in zip(payload['writes'],self.report['changes'],strict=True):
            self.assertEqual(relocate(write['bytes'],write['relocations']).hex(),change['after'])
        self.assertEqual(terrain.clip.CLIENT.read_bytes(),self.original)

    @unittest.skip('Runtime patch does not produce a PE image')
    def test_windows_accepts_image_layout(self): pass


if __name__=='__main__': unittest.main(verbosity=2)
