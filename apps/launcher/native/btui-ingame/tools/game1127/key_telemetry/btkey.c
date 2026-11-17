// Key telemetry that lives inside game1127.dll (docs/action-timing-detection.md).
//
// The client already ends every UseSkill, UseSpell and command packet with "BT" and a
// GetTickCount stamp. This code adds five bytes just before it:
//
//   'B' 'H'  hold_ms(u16 LE)  flags(u8)   'B' 'T' tick(u32 LE)
//
// hold_ms is how long the key behind the PREVIOUS stamped action was held (a key is
// still down when its own action is sent). flags describe hold_ms and the key behind
// THIS action. A server that does not know the block still finds "BT" in the last six
// bytes.
//
// It is compiled on its own (no CRT, no imports, no writable data of its own) and
// copied into the spare room of the DLL's .btui page by patch_game_dll.py, which also
// points two call sites at it:
//   BtKeyDispatch  replaces `call [DispatchMessageA]` in the two message loops
//   BtKeySend      replaces the send inside the BT stamp routine
// Every address below is a VA in game1127.dll, which always loads at 0x400000.

#include <intrin.h>
#pragma intrinsic(__movsb)  // rep movsb inline: there is no CRT to supply memcpy

typedef unsigned char u8;
typedef unsigned short u16;
typedef unsigned int u32;

#define GAME_GET_TICK_COUNT 0x0079c1a0u      // IAT slots
#define GAME_GET_PROC_ADDRESS 0x0079c200u
#define GAME_GET_MODULE_HANDLE_A 0x0079c2acu
#define GAME_DISPATCH_MESSAGE_A 0x0079c314u
#define GAME_SEND 0x0042828eu                // cdecl (data, arg, length, arg)
// Zeroed, writable and unused: the rest of .data's last page after its virtual size.
#define STATE_VA 0x02479600u

#define FLAG_PREVIOUS_HOLD_VALID 0x01
#define FLAG_FROM_KEY 0x02
#define FLAG_FROM_MOUSE 0x04
#define FLAG_INJECTED_KNOWN 0x08
#define FLAG_INJECTED 0x10
#define HOLD_UNKNOWN 0xFFFFu
#define CAUSE_WINDOW_MS 250u
#define BLOCK_SIZE 5u
#define STAMP_SIZE 6u
#define MAX_PACKET 512u

#define KEY_DOWN 0x01
#define KEY_INJECTED_KNOWN 0x02
#define KEY_INJECTED 0x04

typedef struct
{
    u32 down_ms;
    u16 hold_ms;
    u8 press;       // counts this key's presses
    u8 done_press;  // press whose hold_ms is final
} Key;

typedef struct
{
    Key keys[256];
    u8 key_flags[256];
    u32 last_mouse_ms;
    void* input_source;   // GetCurrentInputMessageSource, or 0
    int last_key;         // stored +1 so zeroed memory means "none"
    int previous_key;     // stored +1
    u8 previous_press;
    u8 mouse_seen;
    u8 looked_up;
} State;

typedef struct
{
    void* hwnd;
    u32 message;
    u32 w_param;
    u32 l_param;
    u32 time;
    int x;
    int y;
} Message;

typedef struct
{
    u32 device_type;  // 0 = unavailable
    u32 origin_id;    // 2 = injected
} InputSource;

typedef u32(__stdcall* GetTickCountFn)(void);
typedef void*(__stdcall* GetModuleHandleAFn)(const char*);
typedef void*(__stdcall* GetProcAddressFn)(void*, const char*);
typedef int(__stdcall* DispatchMessageFn)(const Message*);
typedef int(__stdcall* InputSourceFn)(InputSource*);
typedef int(__cdecl* SendFn)(const u8*, u32, u32, u32);

#define STATE ((State*)STATE_VA)
#define IMPORT(type, slot) (*(type*)(slot))

static void KeyDown(State* s, u32 vk, u32 time_ms)
{
    Key* key;
    u8 flags = KEY_DOWN;
    if (vk > 255u) return;
    key = &s->keys[vk];
    if (s->key_flags[vk] & KEY_DOWN) return;  // auto-repeat without the repeat bit

    if (!s->looked_up)
    {
        // Windows 8 and later; missing under some Wine builds.
        void* user32 = IMPORT(GetModuleHandleAFn, GAME_GET_MODULE_HANDLE_A)("user32.dll");
        s->input_source = user32 ? IMPORT(GetProcAddressFn, GAME_GET_PROC_ADDRESS)(user32, "GetCurrentInputMessageSource") : 0;
        s->looked_up = 1;
    }
    if (s->input_source)
    {
        InputSource source;
        source.device_type = 0;
        source.origin_id = 0;
        if (((InputSourceFn)s->input_source)(&source) && source.device_type != 0)
        {
            flags |= KEY_INJECTED_KNOWN;
            if (source.origin_id == 2) flags |= KEY_INJECTED;
        }
    }

    key->down_ms = time_ms;
    key->press++;
    s->key_flags[vk] = flags;
    s->last_key = (int)vk + 1;
    s->mouse_seen = 0;
}

static void KeyUp(State* s, u32 vk, u32 time_ms)
{
    Key* key;
    u32 held;
    if (vk > 255u || !(s->key_flags[vk] & KEY_DOWN)) return;
    key = &s->keys[vk];
    s->key_flags[vk] &= (u8)~KEY_DOWN;
    held = time_ms - key->down_ms;  // modular: survives the tick wrapping
    key->hold_ms = (u16)(held < HOLD_UNKNOWN ? held : HOLD_UNKNOWN - 1u);
    key->done_press = key->press;
}

// Stands in for DispatchMessageA in the game's message loops.
__declspec(dllexport) int __stdcall BtKeyDispatch(const Message* message)
{
    State* s = STATE;
    switch (message->message)
    {
    case 0x0100:  // WM_KEYDOWN
    case 0x0104:  // WM_SYSKEYDOWN
        if (!(message->l_param & 0x40000000u)) KeyDown(s, message->w_param, message->time);
        break;
    case 0x0101:  // WM_KEYUP
    case 0x0105:  // WM_SYSKEYUP
        KeyUp(s, message->w_param, message->time);
        break;
    case 0x0201:  // WM_LBUTTONDOWN
    case 0x0204:  // WM_RBUTTONDOWN
    case 0x0207:  // WM_MBUTTONDOWN
        s->last_mouse_ms = message->time;
        s->mouse_seen = 1;
        break;
    default:
        break;
    }
    return IMPORT(DispatchMessageFn, GAME_DISPATCH_MESSAGE_A)(message);
}

// Stands in for the game's send inside its BT stamp routine.
__declspec(dllexport) int __cdecl BtKeySend(const u8* data, u32 a2, u32 length, u32 a4)
{
    State* s = STATE;
    u8 packet[MAX_PACKET];
    u32 body, now;
    u16 hold = HOLD_UNKNOWN;
    u8 flags = 0;

    if (length < STAMP_SIZE || length + BLOCK_SIZE > MAX_PACKET) return ((SendFn)GAME_SEND)(data, a2, length, a4);
    body = length - STAMP_SIZE;
    if (data[body] != 'B' || data[body + 1] != 'T') return ((SendFn)GAME_SEND)(data, a2, length, a4);

    // The previous action's key: its hold is known once it has been released.
    if (s->previous_key)
    {
        const Key* previous = &s->keys[s->previous_key - 1];
        if (previous->done_press == s->previous_press)
        {
            hold = previous->hold_ms;
            flags |= FLAG_PREVIOUS_HOLD_VALID;
        }
    }

    // What caused this action: a click or key older than the window explains nothing.
    now = IMPORT(GetTickCountFn, GAME_GET_TICK_COUNT)();
    s->previous_key = 0;
    if (s->mouse_seen && now - s->last_mouse_ms <= CAUSE_WINDOW_MS)
    {
        flags |= FLAG_FROM_MOUSE;
    }
    else if (s->last_key && now - s->keys[s->last_key - 1].down_ms <= CAUSE_WINDOW_MS)
    {
        const u8 key_flags = s->key_flags[s->last_key - 1];
        flags |= FLAG_FROM_KEY;
        if (key_flags & KEY_INJECTED_KNOWN)
        {
            flags |= FLAG_INJECTED_KNOWN;
            if (key_flags & KEY_INJECTED) flags |= FLAG_INJECTED;
        }
        s->previous_key = s->last_key;
        s->previous_press = s->keys[s->last_key - 1].press;
    }

    __movsb(packet, data, body);
    packet[body] = 'B';
    packet[body + 1] = 'H';
    packet[body + 2] = (u8)(hold & 0xFFu);
    packet[body + 3] = (u8)(hold >> 8);
    packet[body + 4] = flags;
    __movsb(packet + body + BLOCK_SIZE, data + body, STAMP_SIZE);
    return ((SendFn)GAME_SEND)(packet, a2, length + BLOCK_SIZE, a4);
}
