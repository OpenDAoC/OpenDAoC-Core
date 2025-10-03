//! src/game_functions.rs
use crate::win_help::scanner::{self, Signature};
use std::collections::HashMap;
use std::ffi::CStr;
use windows::Win32::Foundation::HANDLE;

// Using 'libc' for standard C types
use libc::{c_char, c_void};

// Type aliases for the C function signatures, equivalent to `ffi.cdef`.
type PacketSendFn = unsafe extern "C" fn(u8, u8);
type GetMapIntFn = unsafe extern "C" fn(f32, f32) -> i32;
type GetMapNameFn = unsafe extern "C" fn(f32, f32) -> *const c_char;
type DecodeStringFn = unsafe extern "C" fn(*mut c_char) -> *const c_char;
type GetGlobalValueFn = unsafe extern "C" fn(i32) -> i32;
// Note: Packet types are guessed based on common usage. They might be structs.
type RecvPacketFn = unsafe extern "C" fn(u16, *const c_void, usize);
type SendPacketFn = unsafe extern "C" fn(u16, *const c_void, usize);

/// A struct to hold and manage all resolved game functions.
pub struct Game {
    handle: u32,
    functions: HashMap<String, usize>,
}

// In the `impl Game` block, ADD THE FOLLOWING PUBLIC METHOD:

impl Game {
    /// Creates a new Game instance, scanning for all required functions upon creation.
    pub fn new(process_handle: u32) -> Self {
        let mut game = Self {
            handle: process_handle,
            functions: HashMap::new(),
        };
        game.initialize_functions();
        game
    }

    /// Defines and scans for all function signatures.
    fn initialize_functions(&mut self) {
        println!("--- Initializing Game Functions ---");

        let signatures_to_find = vec![
            // Packet Functions
            (
                "game.func.packet_send_0x7D",
                "game1127.dll",
                "558BEC83EC18833D????????020F??????????D905????????576A0633C0598D7DE8F3AB8B0D",
                0,
                0,
            ),
            (
                "game.func.packet_send_0xBB",
                "game1127.dll",
                "558BEC83EC18833D????????020F??????????D905????????576A0633C0598D7DE8F3AB8B0D",
                0,
                1,
            ),
            (
                "game.func.packet_send_0x71",
                "game1127.dll",
                "558BEC83EC18833D????????020F??????????D905????????576A0633C0598D7DE8F3AB8B0D",
                0,
                2,
            ),
            // Map Information Functions
            (
                "game.func.get_map_index_from_pos",
                "game1127.dll",
                "A1????????83F80474??83F80274??D94424045657E8",
                0,
                0,
            ),
            (
                "game.func.get_map_x_from_pos",
                "game1127.dll",
                "A1????????83F80474??83F80274??D94424045657E8",
                0,
                1,
            ),
            (
                "game.func.get_map_y_from_pos",
                "game1127.dll",
                "A1????????83F80474??83F80274??D94424045657E8",
                0,
                2,
            ),
            (
                "game.func.get_map_name_from_pos",
                "game1127.dll",
                "A1????????83F80474??83F80274??D94424045657E8",
                0,
                3,
            ),
            // !! PLACEHOLDERS: These functions did not have patterns in the provided Lua file.
            // !! You will need to find the correct patterns for these to work.
            (
                "game.func.decode_string",
                "game1127.dll",
                "558BEC518365FC0053568B750856E8????????85C059",
                0,
                0,
            ),
            (
                "game.func.get_global_value",
                "game1127.dll",
                "558BEC5156578BF8A1????????8D347FC1E6038D0C068B411483F809",
                0,
                0,
            ),
            (
                "game.func.recv_packet",
                "game1127.dll",
                "B8????????E8????????81EC????????837D100074",
                0,
                0,
            ),
            (
                "game.func.send_packet",
                "game1127.dll",
                "558BECB8????????E8????????833D????????020F",
                0,
                0,
            ),
            (
                "game.func.get_string",
                "game1127.dll",
                "558BEC5185C9578B7D08C607000F??????????81F9D00700007D??56",
                0,
                0,
            ),
        ];

        for (name, module, pattern_str, offset, count) in signatures_to_find {
            // A simple check to skip placeholder patterns
            if pattern_str == "PATTERN_NOT_FOUND_IN_LUA_FILE" {
                eprintln!(
                    "⚠️ WARNING: Missing pattern for '{}'. This function will be unavailable.",
                    name
                );
                continue;
            }

            let pattern = pattern_str
                .chars()
                .collect::<Vec<char>>()
                .chunks(2)
                .map(|c| {
                    if String::from_iter(c).contains('?') {
                        Ok(None)
                    } else {
                        u8::from_str_radix(&String::from_iter(c), 16).map(Some)
                    }
                })
                .collect::<Result<Vec<Option<u8>>, _>>()
                .unwrap();

            let sig = Signature {
                name: name.to_string(),
                module: module.to_string(),
                pattern,
                offset,
                count,
            };

            match scanner::scan_for_function(self.handle, &sig) {
                Ok(address) => {
                    self.functions.insert(name.to_string(), address);
                }
                Err(e) => {
                    eprintln!(
                        "❌ ERROR: Failed to locate function: {}. Reason: {:?}",
                        name, e
                    );
                }
            }
        }
        println!("--- Function Initialization Complete ---");
    }

    /// Helper to get a valid function address from the map.
    fn get_function_addr(&self, name: &str) -> Option<&usize> {
        self.functions.get(name).filter(|&&addr| addr != 0)
    }

    // --- Packet Sending Functions ---
    pub fn use_skill(&self, id1: u8, id2: u8) {
        if let Some(addr) = self.get_function_addr("game.func.packet_send_0xBB") {
            let use_skill_fn: PacketSendFn = unsafe { std::mem::transmute(addr) };
            unsafe { use_skill_fn(id1, id2) };
        }
    }

    pub fn use_slot(&self, id1: u8, id2: u8) {
        if let Some(addr) = self.get_function_addr("game.func.packet_send_0x71") {
            let use_slot_fn: PacketSendFn = unsafe { std::mem::transmute(addr) };
            unsafe { use_slot_fn(id1, id2) };
        }
    }

    pub fn use_spell(&self, id1: u8, id2: u8) {
        if let Some(addr) = self.get_function_addr("game.func.packet_send_0x7D") {
            let use_spell_fn: PacketSendFn = unsafe { std::mem::transmute(addr) };
            unsafe { use_spell_fn(id1, id2) };
        }
    }

    // --- Map Related Functions ---
    pub fn get_map_index_from_pos(&self, x: f32, y: f32) -> Option<i32> {
        self.get_function_addr("game.func.get_map_index_from_pos")
            .map(|addr| {
                let get_map_index_fn: GetMapIntFn = unsafe { std::mem::transmute(addr) };
                unsafe { get_map_index_fn(x, y) }
            })
    }

    pub fn get_map_x_from_pos(&self, x: f32, y: f32) -> Option<i32> {
        self.get_function_addr("game.func.get_map_x_from_pos")
            .map(|addr| {
                let get_map_x_fn: GetMapIntFn = unsafe { std::mem::transmute(addr) };
                unsafe { get_map_x_fn(x, y) }
            })
    }

    pub fn get_map_y_from_pos(&self, x: f32, y: f32) -> Option<i32> {
        self.get_function_addr("game.func.get_map_y_from_pos")
            .map(|addr| {
                let get_map_y_fn: GetMapIntFn = unsafe { std::mem::transmute(addr) };
                unsafe { get_map_y_fn(x, y) }
            })
    }

    pub fn get_map_name_from_pos(&self, x: f32, y: f32) -> Option<String> {
        self.get_function_addr("game.func.get_map_name_from_pos")
            .and_then(|addr| {
                let get_map_name_fn: GetMapNameFn = unsafe { std::mem::transmute(addr) };
                unsafe {
                    let c_str_ptr = get_map_name_fn(x, y);
                    if c_str_ptr.is_null() {
                        None
                    } else {
                        CStr::from_ptr(c_str_ptr).to_str().ok().map(String::from)
                    }
                }
            })
    }

    // ... update any other wrapper functions in the same way ...
    /// Decodes an in-game string using the found function pointer.
    pub fn decode_string(&self, encoded: &[c_char]) -> Option<String> {
        self.get_function_addr("game.func.decode_string")
            .and_then(|addr| {
                unsafe {
                    let decode_fn: DecodeStringFn = std::mem::transmute(addr);

                    // Cast the immutable pointer to a mutable one to match the function's signature.
                    let c_str_ptr = decode_fn(encoded.as_ptr() as *mut c_char);

                    if c_str_ptr.is_null() {
                        None
                    } else {
                        CStr::from_ptr(c_str_ptr).to_str().ok().map(String::from)
                    }
                }
            })
    }

    pub fn get_string(&self, encoded: &[c_char]) -> Option<String> {
        self.get_function_addr("game.func.get_string")
            .and_then(|addr| {
                unsafe {
                    let decode_fn: DecodeStringFn = std::mem::transmute(addr);

                    // Cast the immutable pointer to a mutable one to match the function's signature.
                    let c_str_ptr = decode_fn(encoded.as_ptr() as *mut c_char);

                    if c_str_ptr.is_null() {
                        None
                    } else {
                        CStr::from_ptr(c_str_ptr).to_str().ok().map(String::from)
                    }
                }
            })
    }
}
