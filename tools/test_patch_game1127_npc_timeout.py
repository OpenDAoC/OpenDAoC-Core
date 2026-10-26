"""Execute the inspected 1.127 NPC expiry instructions against boundary cases."""
import hashlib
import struct
import unittest
from pathlib import Path
import pefile
from unicorn import Uc, UC_ARCH_X86, UC_MODE_32
from unicorn.x86_const import *

CLIENT = Path(r'C:\games\btnew\game1127.dll')

class NpcTimeoutTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        original = CLIENT.read_bytes()
        assert hashlib.sha256(original).hexdigest() == '1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb'
        cls.image = pefile.PE(data=original).get_memory_mapped_image()
        assert cls.image[0x17e16:0x17e1b] == bytes.fromhex('ba10270000')

    def expired(self, elapsed, patched, special=False, owned=False):
        u = Uc(UC_ARCH_X86, UC_MODE_32)
        u.mem_map(0x400000, (len(self.image)+4095)//4096*4096)
        u.mem_write(0x400000, self.image)
        if patched: u.mem_write(0x417e16, bytes.fromhex('ba30750000'))
        u.mem_map(0x30000000, 0x10000)
        entity, player, frame = 0x30000000, 0x30003000, 0x30006000
        put = lambda a,v: u.mem_write(a, struct.pack('<I',v))
        put(entity+0x118, int(special)); put(entity+0xe08, 7 if owned else 8)
        put(entity+0x1724, 1000); put(player+100,7); put(frame-8,1000+elapsed)
        for reg,val in ((UC_X86_REG_ESI,entity),(UC_X86_REG_EAX,player),(UC_X86_REG_EBX,0),(UC_X86_REG_EBP,frame)):
            u.reg_write(reg,val)
        # Stop on the taken expiry branch or immediately before the distance check.
        from unicorn import UC_HOOK_CODE
        result=[]
        def stop(uc,address,size,data):
            if address in (0x417e56,0x417e3e,0x417e5d):
                result.append(address==0x417e56);uc.emu_stop()
        u.hook_add(UC_HOOK_CODE,stop)
        u.emu_start(0x417e10,0x417e5e,count=40)
        self.assertEqual(len(result),1)
        return result[0]

    def test_normal_timeout_boundary(self):
        self.assertFalse(self.expired(10000,False))
        self.assertTrue(self.expired(10001,False))
        for elapsed in (10001,29999,30000): self.assertFalse(self.expired(elapsed,True))
        self.assertTrue(self.expired(30001,True))

    def test_special_and_owned_paths_unchanged(self):
        for patched in (False,True):
            self.assertFalse(self.expired(5000,patched,special=True))
            self.assertTrue(self.expired(5001,patched,special=True))
            self.assertFalse(self.expired(30000,patched,special=True,owned=True))

if __name__=='__main__': unittest.main()
