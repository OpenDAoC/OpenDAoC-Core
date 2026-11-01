"""Execute generated x86 hooks in Unicorn; native UI/allocator calls are simulated.
Read-only against the installed client. Does not claim real rendering validation.
Run after tools/native-tooltip/build.cmd with python -m unittest discover -s tools
-p test_patch_game1127_tooltips.py -v.
"""
import re
import struct
import unittest
from pathlib import Path
import pefile
from unicorn import Uc, UC_ARCH_X86, UC_MODE_32, UC_HOOK_CODE
from unicorn.x86_const import *
from patch_game1127_tooltips import build, BASE
CLIENT = Path(r'C:\games\btnew\game1127.pre-native-tooltips.3dd78dbb8be0.dll')
PAYLOAD = Path(__file__).resolve().parent.parent / '_tmp/native-tooltip-build/payload.exe'
HEAP, STACK, STOP = 0x5000000, 0x501f000, 0x6000000
DESTROY, POSITION, WIDTH, HEIGHT, KEY = [HEAP + x for x in (0x100, 0x110, 0x120, 0x130, 0x140)]
TICK = HEAP + 0x150
REGS = (UC_X86_REG_EBX, UC_X86_REG_ESI, UC_X86_REG_EDI, UC_X86_REG_EBP)

class Machine:

    def __init__(self, image, pe, fail=None):
        self.u = Uc(UC_ARCH_X86, UC_MODE_32)
        self.u.mem_map(BASE, (pe.OPTIONAL_HEADER.SizeOfImage + 4095) & ~4095)
        self.u.mem_write(BASE, image)
        self.u.mem_map(HEAP, 0x20000)
        self.u.mem_map(STOP, 0x1000)
        self.fail = fail
        self.initializations = 0
        self.coins = []
        self.coin_failure = None
        self.missing_texture = None
        self.actual_measure = False
        self.destroyed, self.drawn, self.texts = [], [], []
        self.text_objects, self.sent, self.packet_paths = [], [], []
        self.now = 10000
        self.keys = set()
        self.screen = (1024, 768)
        self.original_args = []
        self.put(0x79c3a4, KEY)
        self.put(0x79c1a0, TICK)
        self.put(HEAP + 0x200, DESTROY)
        self.put(HEAP + 0x230, POSITION)
        self.put(HEAP + 0x24c, DESTROY)
        self.put(HEAP + 0x258, WIDTH)
        self.put(HEAP + 0x25c, HEIGHT)
        self.put(HEAP + 0x300, HEAP + 0x200)
        self.put(0x167be58, HEAP + 0x300)
        self.u.hook_add(UC_HOOK_CODE, self.hook)

    def put(self, address, value):
        self.u.mem_write(address, struct.pack('<I', value & 0xffffffff))

    def get(self, address):
        return struct.unpack('<I', self.u.mem_read(address, 4))[0]

    def ret(self, cleanup=0):
        sp = self.u.reg_read(UC_X86_REG_ESP)
        target = self.get(sp)
        self.u.reg_write(UC_X86_REG_ESP, sp + 4 + cleanup)
        self.u.reg_write(UC_X86_REG_EIP, target)

    def hook(self, u, address, size, data):
        sp = u.reg_read(UC_X86_REG_ESP)
        if address == 0x4d3ef2:
            self.original_args.append((self.get(sp + 4), self.get(sp + 8)))
            n = self.initializations
            self.initializations += 1
            # Original init allocates source, then text, then background. On a
            # failure it returns without writing the later ownership globals.
            for i, global_address in enumerate((0xf6c6a4, 0xf6c6a0, 0xf6c69c)):
                if n == 1 and self.fail == i:
                    self.put(global_address, 0)
                    break
                obj = HEAP + 0x1000 + n * 0x1000 + i * 0x200
                self.put(obj, HEAP + 0x200)
                self.put(obj + 0xc, 200)
                self.put(obj + 0x10, 180)
                self.put(obj + 0x28, 50)
                self.put(obj + 0x2c, 50)
                self.put(global_address, obj)
            self.ret()
        elif address in (0x4d7789, 0x4d4488):
            self.original_args.append(tuple(self.get(sp + 4 + i*4)
                                           for i in range(2 if address == 0x4d7789 else 1)))
            u.reg_write(UC_X86_REG_EAX, 0x11223344)
            u.reg_write(UC_X86_REG_ECX, 0x22334455)
            u.reg_write(UC_X86_REG_EDX, 0x33445566)
            self.ret()
        elif address == 0x4d4269:
            u.reg_write(UC_X86_REG_ESI, self.get(sp))
            u.reg_write(UC_X86_REG_ESP, sp + 4)
            self.ret()
        elif address == 0x4d42cb:
            u.reg_write(UC_X86_REG_EDI, self.get(sp))
            u.reg_write(UC_X86_REG_ESI, self.get(sp + 4))
            u.reg_write(UC_X86_REG_ESP, sp + 8)
            self.ret()
        elif address == 0x4e31e3:
            nameptr, ident, xy, flags = (self.get(sp+i) for i in (4,8,12,16))
            name = bytes(u.mem_read(nameptr,32)).split(b'\0')[0].decode()
            index = ident-0x4250
            assert name == ('mithril','platinum','gold','silver','copper')[index]+'_decal'
            assert self.get(xy)==self.get(xy+4)==flags==0
            obj = HEAP+0x4000+index*0x200
            if index==self.coin_failure: obj=0
            if obj:
                self.put(obj,HEAP+0x200); self.put(obj+0xc,13); self.put(obj+0x10,9)
                self.put(obj+0x70,0 if index==self.missing_texture else HEAP+0x6000)
                self.coins.append(obj)
            u.reg_write(UC_X86_REG_EAX,obj); self.ret(16)
        elif address == DESTROY:
            self.destroyed.append(u.reg_read(UC_X86_REG_ECX))
            self.ret(4)
        elif address == POSITION:
            self.ret(4)
        elif address in (WIDTH, HEIGHT):
            u.reg_write(UC_X86_REG_EAX, self.screen[address == HEIGHT])
            self.ret()
        elif address == KEY:
            u.reg_write(UC_X86_REG_EAX, 0x8000 if self.get(sp + 4) in self.keys else 0)
            self.ret(4)
        elif address == TICK:
            u.reg_write(UC_X86_REG_EAX, self.now)
            self.ret()
        elif address == 0x42828e:
            ptr, opcode, length, flags = (self.get(sp+i) for i in (4,8,12,16))
            self.sent.append((bytes(u.mem_read(ptr,length)),opcode,flags))
            self.ret()
        elif address in (0x5b6e66, 0x428ad1):
            self.packet_paths.append(address)
            self.ret()
        elif address in (0x410f0c, 0x410c9d, 0x410bb1, 0x4d4212):
            self.packet_paths.append(address)
            u.reg_write(UC_X86_REG_EIP, STOP)
        elif address == 0x51a6fd:
            ptr = self.get(sp + 4)
            raw = bytes(u.mem_read(ptr, 8192))
            end = next(i for i in range(0, len(raw), 2) if raw[i:i+2] == b'\0\0')
            self.texts.append(raw[:end].decode('utf-16le'))
            obj = u.reg_read(UC_X86_REG_EBX)
            self.text_objects.append(obj)
            value=self.texts[-1]
            plain=re.sub(r'\{\{.*?\}\}', '',value)
            isolated='\n' not in plain and ('M' in plain or bool(re.fullmatch(r'[ 0-9mpgsc]+',plain)))
            widths=[sum(4 if c==' ' else 10 for c in line) for line in plain.split('\n')]
            width=max(widths,default=0)
            wrap=max(1,self.get(obj+0xc))
            height=sum(max(1,(w+wrap-1)//wrap) for w in widths)*16
            self.put(obj+0x9c,min(width,wrap) if isolated or self.actual_measure else 330)
            self.put(obj+0xa0,height if isolated or self.actual_measure or value.endswith('M') or value=='M\nM' else 350)
            self.ret(12)
        elif address == 0x50d3ce:
            ptr, obj = u.reg_read(UC_X86_REG_EAX), u.reg_read(UC_X86_REG_ESI)
            self.put(obj + 0xc, self.get(ptr))
            self.put(obj + 0x10, self.get(ptr + 4))
            self.ret(4)
        elif address == 0x50d1f7:
            self.drawn.append(u.reg_read(UC_X86_REG_ECX))
            self.ret()

    def call(self, entry, *args, return_at=STOP):
        self.put(STACK, return_at)
        for i, arg in enumerate(args): self.put(STACK + 4 + i*4, arg)
        self.u.reg_write(UC_X86_REG_ESP, STACK)
        for i, reg in enumerate(REGS): self.u.reg_write(reg, 0x11110000 + i)
        self.u.emu_start(entry, return_at, count=1000000)
        assert self.u.reg_read(UC_X86_REG_EIP) == return_at, 'hook failed to return'
        assert self.u.reg_read(UC_X86_REG_ESP) == STACK + 4, 'cdecl stack imbalance'
        for i, reg in enumerate(REGS):
            assert self.u.reg_read(reg) == 0x11110000 + i, 'callee-saved register changed'

    def item(self, slot, kind=3, value1=165, value2=35, hand=0):
        base = 0xf96fb0 + slot * 0x1d4
        self.put(base + 4, 10)
        for offset, value in ((0x10,50),(0x14,value1),(0x18,value2),(0x1c,hand),
                              (0x20,kind),(0x2c,100),(0x30,100),(0x34,99),(0x38,35)):
            self.put(base + offset, value)
        self.u.mem_write(base + 0x4c, b'Test item\0')

    def packet(self, text=None):
        ptr, frame = HEAP + 0x18000, HEAP + 0x19000
        data = text if isinstance(text,bytes) else (text or '').encode('ascii')
        self.u.mem_write(ptr, data + b'\0')
        self.put(frame+0x18,len(data))
        self.u.reg_write(UC_X86_REG_ESP, STACK)
        self.u.reg_write(UC_X86_REG_EBX, ptr)
        self.u.reg_write(UC_X86_REG_EBP, frame)
        self.u.reg_write(UC_X86_REG_EDI,0x77889900)
        self.u.emu_start(0x410c96 if text is not None else 0x410baa,STOP,count=250000)
        assert self.u.reg_read(UC_X86_REG_EIP)==STOP
        assert self.u.reg_read(UC_X86_REG_ESP)==STACK
        assert self.u.reg_read(UC_X86_REG_EBX)==ptr
        assert self.u.reg_read(UC_X86_REG_EBP)==frame
        assert self.u.reg_read(UC_X86_REG_EDI)==0x77889900

    def primary(self):
        return next(t for t,o in reversed(list(zip(self.texts,self.text_objects)))
                    if o==self.get(0xf6c6a0))

    def response(self, nonce=None, slot=40, status=1, count=1, money=(0,0,1,2,3)):
        if nonce is None: nonce=int.from_bytes(self.sent[-1][0][2:6],'big')
        self.packet('(BTItemPrice1 '+ ' '.join(map(str,(nonce,slot,status,count,*money)))+')')

    def info(self, description='', truncated=0, nonce=None, slot=40, status=1, count=1, money=(0,0,1,2,3)):
        if nonce is None: nonce=int.from_bytes(self.sent[-1][0][2:6],'big')
        raw=description if isinstance(description,bytes) else description.encode('utf-8')
        self.packet('(BTItemInfo2 '+' '.join(map(str,(nonce,slot,status,count,*money,truncated)))+' '+(raw.hex() or '-')+')')

    def info3(self, description='', stats='', truncated=0, stats_truncated=0, nonce=None):
        if nonce is None: nonce=int.from_bytes(self.sent[-1][0][2:6],'big')
        def field(value):
            raw=value if isinstance(value,bytes) else value.encode('utf-8')
            return raw.hex() or '-'
        self.packet(f'(BTItemInfo3 {nonce} 40 1 1 0 0 1 2 3 {truncated} '+field(description)+f' {stats_truncated} '+field(stats)+')')

    def hover(self, raw=22, item_id=40, text=b'Native tooltip'):
        ptr = HEAP + 0xf000
        self.u.mem_write(ptr, text + b'\0')
        self.put(0x99e6d4, ptr)
        self.put(0x99e6e8, 4095)
        self.put(0x99b050, raw)
        self.put(0xf6c6a8, item_id)
        self.call(0x4d7784, raw, item_id)
        self.call(0x4d4483, ptr)
        self.put(0xf6c6c4, 1)

class TooltipTests(unittest.TestCase):

    @classmethod

    def setUpClass(cls):
        cls.original = CLIENT.read_bytes()
        cls.output, cls.report = build(cls.original, PAYLOAD.read_bytes())
        cls.pe = pefile.PE(data=cls.output)
        cls.image = cls.pe.get_memory_mapped_image()

    def machine(self, fail=None):
        return Machine(self.image, self.pe, fail)

    def test_image_build_is_read_only_and_rejects_modified_input(self):
        self.assertEqual(CLIENT.read_bytes(), self.original)
        self.assertEqual(len(self.report['changes']), 8)
        with self.assertRaises(ValueError): build(self.output, PAYLOAD.read_bytes())

    def test_init_success_keeps_primary_and_cleanup_only_owns_secondary(self):
        m = self.machine()
        m.call(0x4d3eed, 0x1234, 0x5678)
        self.assertEqual(m.original_args, [(0x1234,0x5678)]*2)
        self.assertEqual(m.get(0xf6c69c), HEAP + 0x1400)
        self.assertEqual(m.get(0xf6c6a0), HEAP + 0x1200)
        self.assertEqual(m.get(0xf6c6a4), HEAP + 0x1000)
        m.call(0x4d42c4)
        self.assertEqual(set(m.destroyed), {HEAP+0x2000,HEAP+0x2200,HEAP+0x2400,*m.coins})

    def test_partial_secondary_init_never_destroys_primary(self):
        for failure in range(3):
            with self.subTest(failure=failure):
                m = self.machine(failure)
                m.call(0x4d3eed, 0x1234, 0x5678)
                self.assertEqual(m.get(0xf6c69c), HEAP + 0x1400)
                self.assertEqual(m.get(0xf6c6a0), HEAP + 0x1200)
                self.assertEqual(set(m.destroyed), {HEAP+0x2000+i*0x200 for i in range(failure)})

    def test_build_text_registers_and_text_mismatch_gate(self):
        m = self.machine()
        m.call(0x4d3eed, 1, 2)
        m.item(40); m.item(10)
        m.hover()
        self.assertEqual(m.u.reg_read(UC_X86_REG_EAX), 0x11223344)
        self.assertEqual(m.u.reg_read(UC_X86_REG_ECX), 0x22334455)
        self.assertEqual(m.u.reg_read(UC_X86_REG_EDX), 0x33445566)
        m.u.mem_write(HEAP+0xf100, b'Different tooltip\0')
        m.call(0x4d4483, HEAP+0xf100)
        m.call(0x4d4262)
        self.assertFalse(m.drawn)

    def test_native_refresh_replaces_cached_label_then_restores_formatting(self):
        m=self.priced_machine();m.info3(stats='Stealth: +2\nBody Resist: +4%');m.call(0x4d4262)
        expected=m.primary()
        ptr=HEAP+0x16000;m.u.mem_write(ptr,'Vanilla tooltip\0'.encode('utf-16le'))
        m.put(STACK,ptr);m.put(STACK+4,0x98b58c);m.put(STACK+8,1)
        m.u.reg_write(UC_X86_REG_ESP,STACK)
        m.u.reg_write(UC_X86_REG_EBX,m.get(0xf6c6a0))
        m.u.emu_start(0x4d420d,STOP,count=1000000)
        self.assertEqual(m.u.reg_read(UC_X86_REG_ESP),STACK+12)
        self.assertEqual(m.u.reg_read(UC_X86_REG_EBX),m.get(0xf6c6a0))
        self.assertEqual(m.primary(),'Vanilla tooltip')
        m.call(0x4d4262);self.assertEqual(m.primary(),expected)

    def test_speculative_build_does_not_replace_displayed_item_snapshot(self):
        m=self.priced_machine();m.info3(stats='Stealth: +2');m.call(0x4d4262)
        expected=m.primary()
        m.item(41);m.u.mem_write(0xf96fb0+41*0x1d4+0x4c,b'Other item\0')
        m.u.mem_write(0xf6c6cc+128,b'Other row\0')
        m.call(0x4d7784,22,41);m.call(0x4d4262)
        self.assertEqual(m.primary(),expected)
        m.call(0x4d7784,16,1);m.call(0x4d4262)
        self.assertEqual(m.primary(),expected)
        self.assertEqual(len(m.sent),1)
        m.now+=2000;m.call(0x4d4262)
        self.assertEqual(len(m.sent),2)
        m.info3(stats='Stealth: +2\nBody Resist: +4%');m.call(0x4d4262)
        self.assertIn('Body Resist: +4%',m.primary())
        self.assertNotIn('Other',m.primary())

    def test_quickbar_suffix_accepted_only_from_verified_item_path(self):
        for cooldown in ('','\nDisabled - 1:23'):
            m=self.machine();m.call(0x4d3eed,1,2);m.item(40);m.hover()
            ptr=HEAP+0xf000
            m.call(0x4d7784,22,40,return_at=0x4d87ad)
            suffix=cooldown+'\nShift+Right-click to remove.'
            m.u.mem_write(ptr,('Native tooltip'+suffix+'\0').encode())
            m.call(0x4d4483,ptr,return_at=0x4d8868);m.call(0x4d4262)
            self.assertIn('Merchant sell value',m.primary())
            self.assertIn(suffix,m.primary())
            m.texts.clear();m.text_objects.clear()
            m.call(0x4d4483,ptr);m.call(0x4d4262)
            self.assertFalse(m.texts)

    def test_equipped_match_does_not_draw_comparison(self):
        m = self.machine()
        m.call(0x4d3eed, 1, 2)
        m.item(40,42,3,165,0x80); m.item(11,42,2,150,0x80)
        m.hover(); m.call(0x4d4262)
        self.assertIn('Merchant sell value', m.primary())
        self.assertFalse(m.drawn)
        self.assertNotIn('EQUIPPED', m.primary())
        self.assertNotIn('COMPARISON', m.primary())

    def test_shift_and_ctrl_hover_do_not_pin_or_draw_comparison(self):
        m = self.machine()
        m.call(0x4d3eed, 1, 2)
        m.item(25,34,100,19); m.item(40,34,110,19)
        for keys in ({0x10}, set(), {0x11}):
            m.keys = keys
            m.hover(item_id=14); m.call(0x4d4262)
            m.hover(); m.call(0x4d4262)
            self.assertFalse(m.drawn)
            self.assertNotIn('pinned', m.primary())
            self.assertNotIn('COMPARISON', m.primary())

    def test_unsupported_build_and_hidden_tooltip_do_not_draw(self):
        m = self.machine(); m.call(0x4d3eed,1,2)
        m.item(40); m.item(10); m.hover()
        m.put(0xf6c6c4,0); m.call(0x4d4262)
        self.assertFalse(m.drawn)
        m.hover(raw=8); m.call(0x4d4262)
        self.assertFalse(m.drawn)

    def priced_machine(self):
        m=self.machine(); m.call(0x4d3eed,1,2); m.item(40); m.item(10)
        m.hover(); m.call(0x4d4262)
        return m

    def test_primary_preserves_native_rows_and_expands_labels(self):
        m=self.machine(); m.call(0x4d3eed,1,2); m.item(40)
        rows=(b'Test item',b'Slashing - Right hand',b'Dps: 16.5  Spd: 3.5',
              b'Con: 100%  Dur: 98%',b'Qua: 99%  Bon: 35%',b'Unique localized row',b'Bonus Level: 45')
        for i,row in enumerate(rows): m.u.mem_write(0xf6c6cc+i*128,row+b'\0')
        m.hover(); m.call(0x4d4262)
        text=m.primary()
        for expected in ('Test item','Slashing - Right hand','DPS: 16.5  Speed: 3.5',
                         'Con: 100%  Dur: 98%', 'Qua: 99%  Bon: 35%',
                         'Unique localized row','Merchant sell value','Unavailable'):
            self.assertIn(expected,text)
        self.assertNotIn('Bonus Level',text)
        self.assertNotIn('Damage per second',text)
        m.u.mem_write(0xf6c6cc+2*128,b'DPS: 16.5  Spd: 3.5\0')
        m.hover();m.call(0x4d4262)
        self.assertIn('DPS: 16.5  Speed: 3.5',m.primary())
        self.assertEqual(m.get(m.get(0xf6c6a0)+0xc),320)
        m.hover(raw=8)
        self.assertEqual(m.get(m.get(0xf6c6a0)+0xc),200)

    def test_request_big_endian_throttle_and_response_identity(self):
        m=self.priced_machine()
        self.assertEqual(m.sent,[(b'BV\0\0\0\1\0(',0xd8,0)])
        m.response(nonce=2); m.call(0x4d4262)
        self.assertIn('Unavailable',m.primary())
        m.response(slot=41); m.call(0x4d4262)
        self.assertIn('Unavailable',m.primary())
        m.response(); m.call(0x4d4262)
        self.assertIn('1g       2s       3c',m.primary())
        m.now+=1999; m.call(0x4d4262)
        # A long absence invalidates identity, but never violates the 250ms
        # global request limit. Continuous frames below exercise 2s refresh.
        self.assertEqual(len(m.sent),2)
        m.response(); m.call(0x4d4262)
        for _ in range(3): m.now+=500; m.call(0x4d4262)
        self.assertEqual(len(m.sent),2)
        m.now+=500; m.call(0x4d4262)
        self.assertEqual(len(m.sent),3)
        m.item(41); m.hover(item_id=41); m.now+=249; m.call(0x4d4262)
        self.assertEqual(len(m.sent),3)
        m.now+=1; m.call(0x4d4262)
        self.assertEqual(m.sent[-1][0],b'BV\0\0\0\4\0)')

    def test_refresh_preserves_known_price_without_relaying_out_text(self):
        m=self.priced_machine(); m.response(); m.call(0x4d4262)
        initial=m.primary()
        primary_updates=m.text_objects.count(m.get(0xf6c6a0))
        for _ in range(4): m.now+=500; m.call(0x4d4262)
        self.assertEqual(len(m.sent),2)
        self.assertEqual(m.primary(),initial)
        self.assertEqual(m.text_objects.count(m.get(0xf6c6a0)),primary_updates)
        m.response(money=(0,0,9,0,0)); m.call(0x4d4262)
        self.assertIn('9g',m.primary())
        self.assertNotIn('1g       2s       3c',m.primary())

    def test_primary_respects_custom_skin_padding_and_clamps_to_viewport(self):
        m=self.machine(); m.call(0x4d3eed,1,2); m.item(40); m.item(10)
        for address,value in ((0xf6c684,11),(0xf6c688,17),(0xf6c68c,13),(0xf6c690,23)):
            m.put(address,value)
        primary,text=m.get(0xf6c69c),m.get(0xf6c6a0)
        m.put(primary+0x28,1000); m.put(primary+0x2c,740)
        m.hover(); m.call(0x4d4262)
        self.assertEqual((m.get(primary+0xc),m.get(primary+0x10)),(366,378))
        x,y=m.get(primary+0x28),m.get(primary+0x2c)
        self.assertEqual((x,y),(1024-366-4,768-378-4))
        self.assertEqual((m.get(text+0x28),m.get(text+0x2c)),(x+23,y+17))
        self.assertFalse(m.drawn)
        m.put(primary+0x28,-100); m.put(primary+0x2c,-50)
        m.call(0x4d4262)
        self.assertEqual((m.get(primary+0x28),m.get(primary+0x2c)),(4,4))
        self.assertEqual((m.get(text+0x28),m.get(text+0x2c)),(27,21))

    def test_price_status_stack_and_large_denominations(self):
        for status,label in ((0,'Unavailable'),(2,'Cannot be sold'),(3,'Locked - cannot sell'),
                             (4,'No merchant value')):
            with self.subTest(status=status):
                m=self.priced_machine(); m.response(status=status); m.call(0x4d4262)
                self.assertIn(label,m.primary())
        m=self.priced_machine()
        m.response(count=2147483647,money=(922337203,999,999,99,99)); m.call(0x4d4262)
        self.assertIn('922337203m       999p       999g       99s       99c',m.primary())
        self.assertIn('Stack of 2147483647 - total value',m.primary())
        m=self.priced_machine(); m.response(money=(0,0,0,0,0)); m.call(0x4d4262)
        self.assertIn('0c',m.primary())

    def test_private_malformed_and_truncated_messages_are_consumed(self):
        invalid=('(BTItemPrice1 ', '(BTItemPrice1 1 40 1 1 0 0 1 2',
                 '(BTItemPrice1 1 40 1 1 0 0 1 2 3)junk',
                 '(BTItemPrice1 1 40 1 1 0 0 1 100 3)',
                 '(BTItemPrice1 4294967296 40 1 1 0 0 1 2 3)')
        m=self.priced_machine()
        for message in invalid:
            with self.subTest(message=message):
                m.packet_paths.clear(); m.packet(message); m.call(0x4d4262)
                self.assertEqual(m.packet_paths,[0x410f0c])
                self.assertIn('Unavailable',m.primary())
        m.packet_paths.clear(); m.packet('(Delve ordinary response)')
        self.assertEqual(m.packet_paths,[0x5b6e66,0x410c9d])
        m.packet('(BTItemPrice1 1 40 1 1 0 0 1 2 3)\0'); m.call(0x4d4262)
        self.assertIn('1g       2s       3c',m.primary())

    def test_inventory_update_invalidates_even_identical_item(self):
        m=self.priced_machine(); m.response(); m.call(0x4d4262)
        self.assertIn('1g       2s       3c',m.primary())
        m.packet_paths.clear(); m.packet()
        self.assertEqual(m.packet_paths,[0x428ad1,0x410bb1])
        m.call(0x4d4262)
        self.assertIn('Unavailable',m.primary())
        m.now+=250; m.call(0x4d4262)
        self.assertEqual(len(m.sent),2)
        m.response(nonce=1); m.call(0x4d4262)
        self.assertIn('Unavailable',m.primary())
        m.response(); m.call(0x4d4262)
        self.assertIn('1g       2s       3c',m.primary())

    def test_response_rejects_changed_inventory_identity(self):
        m=self.priced_machine()
        m.put(0xf96fb0+40*0x1d4+4,999)
        m.response()
        m.hover(); m.call(0x4d4262)
        self.assertIn('Unavailable',m.primary())
        m.now+=250; m.call(0x4d4262)
        self.assertEqual(len(m.sent),2)
        m.response(nonce=1); m.call(0x4d4262)
        self.assertIn('Unavailable',m.primary())
        m.response(); m.call(0x4d4262)
        self.assertIn('1g       2s       3c',m.primary())

    def test_native_title_colour_validation_and_no_hover_leak(self):
        m=self.priced_machine()
        good=b'{{!color=173,41,242,255}}'
        m.hover(text=good+b'Test item'); m.call(0x4d4262)
        self.assertTrue(m.primary().startswith(good.decode()+'Test item'))
        for bad in (b'No macro',b'{{!color=999,1,2,3}}',b'{{!color=1,2,3}}',
                    b'{{!color=1,2,3,4}x',b'{{!color=-1,2,3,4}}'):
            m.hover(text=bad); m.call(0x4d4262)
            self.assertTrue(m.primary().startswith('{{!color=255,255,255,255}}Test item'))

    def test_description_utf8_sanitization_missing_and_truncation(self):
        m=self.priced_machine()
        m.info('Forgé 🐉\r\nSecond\tline {{!color=1,2,3,4}}\x00end')
        m.call(0x4d4262)
        text=m.primary()
        self.assertIn('Forgé 🐉\nSecond line   !color=1,2,3,4   end',text)
        self.assertNotIn('{{!color=1,2,3,4}}',text)
        m.now+=2000; m.call(0x4d4262)
        m.info('Short',truncated=1); m.call(0x4d4262)
        self.assertIn('Short...\nFull description in item details.',m.primary())
        m.now+=2000; m.call(0x4d4262)
        m.info(); m.call(0x4d4262)
        self.assertNotIn('Full description',m.primary())
        self.assertNotIn('Short',m.primary())
        m.now+=2000; m.call(0x4d4262)
        m.info('New description'); m.call(0x4d4262)
        m.now+=2000; m.call(0x4d4262)
        m.response(); m.call(0x4d4262)
        self.assertNotIn('New description',m.primary())

    def test_invalid_description_protocol_rejected_and_consumed(self):
        m=self.priced_machine()
        for raw in (b'\xc0\xaf',b'\xed\xa0\x80',b'\xf4\x90\x80\x80',b'\xe2\x82',b'a'*601):
            m.packet_paths.clear(); m.info(raw); m.call(0x4d4262)
            self.assertEqual(m.packet_paths,[0x410f0c])
            self.assertIn('Unavailable',m.primary())
        for tail in ('0)', 'zz)', '-)junk'):
            m.packet('(BTItemInfo2 1 40 1 1 0 0 1 2 3 0 '+tail)
            m.call(0x4d4262); self.assertIn('Unavailable',m.primary())
        m.info('Old item',nonce=2); m.call(0x4d4262)
        self.assertNotIn('Old item',m.primary())
        m.info('Current item'); m.call(0x4d4262)
        self.assertIn('Current item',m.primary())
        m.packet(); m.call(0x4d4262)
        self.assertNotIn('Current item',m.primary())
        m.info('Stale reply',nonce=1); m.call(0x4d4262)
        self.assertNotIn('Stale reply',m.primary())

    def test_coin_rows_positions_and_hidden_stale_controls(self):
        m=self.priced_machine(); m.info(count=7); m.drawn.clear(); m.call(0x4d4262)
        self.assertEqual([o for o in m.drawn if o in m.coins],m.coins[2:])
        text=m.get(0xf6c6a0)
        xs=[m.get(o+0x28) for o in m.coins[2:]]
        ys=[m.get(o+0x2c) for o in m.coins[2:]]
        self.assertEqual(xs,[m.get(text+0x28)+i*48 for i in range(3)])
        self.assertEqual(ys,[ys[0]]*3)
        self.assertTrue(all(y>=m.get(text+0x2c) for y in ys))
        self.assertIn('Stack of 7 - total value',m.primary())
        m.put(0xf6c6c4,0);m.drawn.clear();m.call(0x4d4262);self.assertFalse(m.drawn)
        m.put(0xf6c6c4,1);m.packet();m.drawn.clear();m.call(0x4d4262)
        self.assertFalse(any(o in m.coins for o in m.drawn))
        m.now+=250;m.call(0x4d4262);m.info(status=2);m.drawn.clear();m.call(0x4d4262)
        self.assertFalse(any(o in m.coins for o in m.drawn))

    def test_coin_factory_failure_missing_texture_and_cleanup(self):
        m=self.machine();m.coin_failure=2;m.missing_texture=3;m.call(0x4d3eed,1,2)
        silver=HEAP+0x4600
        self.assertEqual(m.destroyed,[silver])
        m.item(40);m.hover();m.call(0x4d4262);m.info();m.drawn.clear();m.call(0x4d4262)
        self.assertIn('1g  2s       3c',m.primary())
        self.assertEqual([o for o in m.drawn if o in m.coins],[HEAP+0x4800])
        m.call(0x4d42c4)
        self.assertEqual(len(m.destroyed),len(set(m.destroyed)))
        self.assertTrue(set(m.coins).issubset(m.destroyed))

    def test_description_reduces_to_fit_short_viewport(self):
        m=self.priced_machine();m.actual_measure=True;m.screen=(1024,220)
        m.info('A long description.\n'*25);m.call(0x4d4262)
        self.assertIn('Full description in item details.',m.primary())
        self.assertLessEqual(m.get(m.get(0xf6c69c)+0x10),212)

    def test_cached_tooltip_refits_when_viewport_shrinks(self):
        m=self.machine();m.actual_measure=True
        m.call(0x4d3eed,1,2);m.item(40);m.hover();m.call(0x4d4262)
        m.info3(stats='Strength: +12\n'*20);m.call(0x4d4262)
        m.screen=(490,356)
        m.call(0x4d4262)
        bg=m.get(0xf6c69c)
        self.assertGreaterEqual(m.get(bg+0x2c),4)
        self.assertLessEqual(m.get(bg+0x2c)+m.get(bg+0x10),352)
        self.assertIn('More stats in item details.',m.primary())
        m.screen=(1024,768);m.call(0x4d4262)
        self.assertNotIn('More stats in item details.',m.primary())

    def test_bottom_edge_tooltip_fits_after_delayed_stats_arrive(self):
        m=self.machine();m.actual_measure=True;m.screen=(490,356)
        m.call(0x4d3eed,1,2);m.item(40);m.hover();m.call(0x4d4262)
        bg=m.get(0xf6c69c)
        m.put(bg+0x28,280);m.put(bg+0x2c,330)
        m.info3(description='Weapon description.\n'*8,stats='Strength: +12\n'*20)
        m.call(0x4d4262)
        self.assertGreaterEqual(m.get(bg+0x2c),4)
        self.assertLessEqual(m.get(bg+0x2c)+m.get(bg+0x10),352)
        m.screen=(200,356);m.call(0x4d4262)
        self.assertLessEqual(m.get(bg+0x28)+m.get(bg+0xc),196)
        self.assertLessEqual(m.get(bg+0x2c)+m.get(bg+0x10),352)

    def test_lower_screen_hover_keeps_complete_tooltip_close_to_pointer(self):
        m=self.machine();m.actual_measure=True;m.screen=(3440,1440)
        m.call(0x4d3eed,1,2);m.item(40);m.hover()
        m.put(0x99dfe8,2713);m.put(0x99dfec,1184);m.call(0x4d4262)
        bg=m.get(0xf6c69c)
        m.put(bg+0x28,2482);m.put(bg+0x2c,1170)
        m.info3(stats='Strength: 20 pts\nAcuity: 20 pts\nThrust Resist: 8 %\nCrush Resist: 8 %')
        m.call(0x4d4262)
        self.assertEqual(m.get(bg+0x28)+m.get(bg+0xc),2713-12)
        self.assertLessEqual(m.get(bg+0x2c),1184)
        self.assertGreaterEqual(m.get(bg+0x2c)+m.get(bg+0x10),1184)
        self.assertIn('Strength: 20 pts',m.primary())
        self.assertIn('Merchant sell value',m.primary())
        # Subsequent cached draws must retain the same placement.
        y=m.get(bg+0x2c);m.call(0x4d4262)
        self.assertEqual(m.get(bg+0x2c),y)

    def test_long_tooltip_keeps_hovered_inventory_icon_clear(self):
        for screen,pointer in (((1024,768),(720,320)),
                               ((1024,768),(25,320)),
                               ((1024,768),(990,720)),
                               ((400,768),(200,650))):
            with self.subTest(screen=screen,pointer=pointer):
                m=self.machine();m.actual_measure=True;m.screen=screen
                m.call(0x4d3eed,1,2);m.item(40);m.hover()
                px,py=pointer;m.put(0x99dfe8,px);m.put(0x99dfec,py)
                m.call(0x4d4262)
                bg=m.get(0xf6c69c)
                # A native position chosen for the old, narrow text now covers
                # the icon after a longer staff bonus list arrives.
                m.put(bg+0x28,max(4,px-24));m.put(bg+0x2c,max(4,py-10))
                m.info3(stats='Intelligence: 24 pts\nMana Magic Focus: 32 lvls\nVoid Magic Focus: 32 lvls\nPower: 4 pts\nLight Magic Focus: 32 lvls\nAll Magic Skills: 3 pts')
                for _ in range(2):
                    m.call(0x4d4262)
                    x,y,w,h=(m.get(bg+o) for o in (0x28,0x2c,0xc,0x10))
                    self.assertTrue(x+w==px-12 or x==px+12 or
                                    y+h==py-12 or y==py+12)
                    self.assertGreaterEqual(x,4);self.assertGreaterEqual(y,4)
                    self.assertLessEqual(x+w,screen[0]-4)
                    self.assertLessEqual(y+h,screen[1]-4)
                self.assertIn('All Magic Skills: 3 pts',m.primary())
    def test_v3_stats_unicode_sanitized_description_and_stale_invalidation(self):
        m=self.priced_machine()
        m.info3('Ancient relic', 'Strength: +12\r\nRésistance 🐉: 7%\n{{!color=1,2,3,4}}\tend')
        m.call(0x4d4262)
        text=m.primary()
        self.assertIn('Strength: +12\nRésistance 🐉: 7%\n  !color=1,2,3,4   end',text)
        self.assertIn('Ancient relic',text)
        self.assertNotIn('{{!color=1,2,3,4}}',text)
        m.packet();m.call(0x4d4262)
        self.assertNotIn('Strength: +12',m.primary())
        m.info3(stats='Stale stats',nonce=1);m.call(0x4d4262)
        self.assertNotIn('Stale stats',m.primary())
        m.now+=250;m.call(0x4d4262);m.info3();m.call(0x4d4262)
        self.assertNotIn('Strength: +12',m.primary())
        self.assertNotIn('Ancient relic',m.primary())

    def test_v3_stats_bounds_utf8_and_flag_validation(self):
        m=self.priced_machine()
        for stats in (b'x'*601,b'\xc0\xaf',b'\xed\xa0\x80',b'\xf4\x90\x80\x80',b'\xe2\x82'):
            m.packet_paths.clear();m.info3(stats=stats);m.call(0x4d4262)
            self.assertEqual(m.packet_paths,[0x410f0c]);self.assertIn('Unavailable',m.primary())
        m.info3(description='x'*301);m.call(0x4d4262);self.assertIn('Unavailable',m.primary())
        for flag in (2,10,-1):
            m.info3(stats='Invalid',stats_truncated=flag);m.call(0x4d4262)
            self.assertIn('Unavailable',m.primary())
        m.info3(description='x'*300,stats='y'*600);m.call(0x4d4262)
        self.assertIn('y'*600,m.primary());self.assertIn('x'*300,m.primary())

    def test_v3_stats_truncation_and_complete_lines_in_short_viewport(self):
        m=self.priced_machine();m.info3(stats='Strength: +12',stats_truncated=1);m.call(0x4d4262)
        self.assertIn('Strength: +12\n',m.primary())
        self.assertIn('More stats in item details.',m.primary())
        m.now+=2000;m.call(0x4d4262);m.actual_measure=True;m.screen=(1024,260)
        m.info3(stats='Strength: +12\n'*35);m.call(0x4d4262)
        plain=re.sub(r'\{\{.*?\}\}', '',m.primary())
        self.assertIn('More stats in item details.',plain)
        for line in plain.splitlines():
            if line.startswith('Strength'):self.assertEqual(line,'Strength: +12')
        self.assertLessEqual(m.get(m.get(0xf6c69c)+0x10),252)

    def test_wrapped_currency_suppresses_icons_preserves_suffixes(self):
        m=self.priced_machine();m.info(money=(922337203,999,999,99,99));m.drawn.clear();m.call(0x4d4262)
        self.assertFalse(any(o in m.coins for o in m.drawn))
        for amount in ('922337203m','999p','999g','99s','99c'):self.assertIn(amount,m.primary())


if __name__ == '__main__': unittest.main(verbosity=2)
