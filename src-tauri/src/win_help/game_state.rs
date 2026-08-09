//! src/game_states.rs
use crate::win_help::scanner;
use crate::win_help::{game::Game, scanner::Signature};
use std::collections::HashMap;
use std::ffi::CStr;
use windows::Win32::{Foundation::CloseHandle, System::Diagnostics::Debug::ReadProcessMemory};

// Using 'libc' for standard C types
use libc::c_char;
use windows::Win32::System::Threading::{OpenProcess, PROCESS_ALL_ACCESS, PROCESS_VM_READ};

const CHAT_OPEN_MODULE: &str = "game1127.dll";
const CHAT_OPEN_OFFSET: usize = 0x121CE68;

// This attribute ensures the Rust struct has the same memory layout as a C struct.
#[repr(C)]
#[derive(Debug)]
pub struct GameState {
    pub unknown00: [u8; 0x30],
    pub player_status: u32,
    pub unknown01: [u8; 0x30],
    pub player_entity_index: u32,
    // ... struct continues up to size 0x0EE0
}

#[repr(C)]
#[derive(Debug)]
pub struct PlayerState {
    pub x: f32,
    pub heading: u32,
    pub velocity_max_heading: u32,
    pub force_redraw: u8,
    pub padding00: [u8; 3],
    pub velocity_rampup_heading: u32,
    pub camera_z: f32,
    pub collision_id: u32,
    pub max_speed: u32,
    pub camera_x: f32,
    pub unknown00: u32,
    pub fog_resample: f32,
    pub velocity_max_x: u32,
    pub velocity_x2: f32,
    pub velocity_y: f32,
    pub current_max_speed_x: u32,
    pub unknown01: f32,
    pub unknown02: u8,
    pub padding01: [u8; 3],
    pub velocity_x: f32,
    pub velocity_rampdown_heading: u32,
    pub y: f32,
    pub velocity_z: f32,
    pub is_turning_disabled: u32,
    pub z: f32,
    pub swim_speed: u32,
    pub camera_y: f32,
    pub is_underwater: u8,
    pub padding02: [u8; 3],
    pub velocity_ramp_speed: u32,
    pub velocity_heading: u32,
}

#[repr(C)]
#[derive(Debug)]
pub struct PlayerNamesState {
    character_name: [c_char; 0x20],
    account_name: [c_char; 0x28],
    zone_name: [c_char; 0x20],
    guild_name: [c_char; 0x20],
    prefix: [c_char; 0x20],
    title: [c_char; 0x20],
    last_name: [c_char; 0x20],
    // ... struct continues up to size 0x0198
}

// These methods replicate the Lua metatable's `__index` function,
// providing clean accessors that handle string decoding.
impl PlayerNamesState {
    pub fn character_name(&self, game: &Game) -> Option<String> {
        game.decode_string(&self.character_name)
    }
    pub fn account_name(&self, game: &Game) -> Option<String> {
        game.decode_string(&self.account_name)
    }
    pub fn zone_name(&self, game: &Game) -> Option<String> {
        game.decode_string(&self.zone_name)
    }

    pub fn guild_name(&self, game: &Game) -> Option<String> {
        game.get_string(&self.guild_name)
    }
    pub fn prefix(&self, game: &Game) -> Option<String> {
        game.get_string(&self.prefix)
    }
    pub fn title(&self, game: &Game) -> Option<String> {
        game.get_string(&self.title)
    }
    pub fn last_name(&self, game: &Game) -> Option<String> {
        game.get_string(&self.last_name)
    }
}

/// A struct to hold the dynamically found pointers to the game's state objects.
pub struct GamePointers {
    pub game_state: usize,
    pub player_state: usize,
    pub player_names_state: usize,
}

impl GamePointers {
    /// Creates a new instance by scanning for all required state pointers.
    pub fn new(process_handle: u32) -> Self {
        println!("--- Initializing Game State Pointers ---");
        let mut pointers = HashMap::new();

        // NOTE: You will need to find the real patterns for these pointers.
        // These are common patterns, but may need updating for your game version.
        let signatures_to_find = vec![
            // This is the `game.ptr.player_state` from your first request
            (
                "game.ptr.player_state",
                "game1127.dll",
                "A1????????668B40??668945F474",
                1,
                0,
            ),
            // Example pattern for player names state
            (
                "game.ptr.player_names_state",
                "game1127.dll",
                "A1????????8988????????0FB74E048988????????8A4E06",
                1,
                0,
            ),
            // Example pattern for game state
            (
                "game.ptr.game_state",
                "game1127.dll",
                "A1????????8B48??E8????????33C9663988????????0F95C18AC1C3",
                2,
                0,
            ),
        ];

        for (name, module, pattern_str, offset, count) in signatures_to_find {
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

            match scanner::scan(process_handle, &sig) {
                Ok(address) => {
                    pointers.insert(name.to_string(), address);
                }
                Err(e) => {
                    eprintln!(
                        "❌ ERROR: Failed to locate pointer: {}. Reason: {:?}",
                        name, e
                    );
                    pointers.insert(name.to_string(), 0); // Insert 0 if not found
                }
            }
        }
        println!("--- Pointer Initialization Complete ---");

        Self {
            game_state: *pointers.get("game.ptr.game_state").unwrap_or(&0),
            player_state: *pointers.get("game.ptr.player_state").unwrap_or(&0),
            player_names_state: *pointers.get("game.ptr.player_names_state").unwrap_or(&0),
        }
    }
}

/// Reads a struct of type T from a specific memory address.
pub fn read_struct<T>(process_id: u32, address: usize) -> Result<T, windows::core::Error> {
    let (handle, owns_handle) =
        if let Some(handle) = crate::win_help::patcher::trusted_process_handle(process_id) {
            (handle, false)
        } else {
            (
                unsafe { OpenProcess(PROCESS_ALL_ACCESS, false, process_id)? },
                true,
            )
        };
    let mut buffer: T = unsafe { std::mem::zeroed() };
    let size = std::mem::size_of::<T>();
    unsafe {
        ReadProcessMemory(
            handle,
            address as *const _,
            &mut buffer as *mut T as *mut _,
            size,
            None,
        )?;
        if owns_handle {
            CloseHandle(handle)?;
        }
    }
    Ok(buffer)
}

pub fn read_chat_open(process_id: u32) -> Result<bool, String> {
    let module_base =
        crate::win_help::patcher::get_module_base_address(process_id, CHAT_OPEN_MODULE)
            .ok_or_else(|| format!("{} module base not found", CHAT_OPEN_MODULE))?;
    let address = module_base + CHAT_OPEN_OFFSET;
    let (handle, owns_handle) =
        if let Some(handle) = crate::win_help::patcher::trusted_process_handle(process_id) {
            (handle, false)
        } else {
            let handle = unsafe { OpenProcess(PROCESS_VM_READ, false, process_id) }
                .map_err(|e| format!("OpenProcess failed: {}", e))?;
            (handle, true)
        };

    let mut value = 0u8;
    let read_result = unsafe {
        ReadProcessMemory(
            handle,
            address as *const _,
            &mut value as *mut u8 as *mut _,
            std::mem::size_of::<u8>(),
            None,
        )
    };
    let close_result = if owns_handle {
        unsafe { CloseHandle(handle) }
    } else {
        Ok(())
    };

    read_result.map_err(|e| format!("ReadProcessMemory failed: {}", e))?;
    close_result.map_err(|e| format!("CloseHandle failed: {}", e))?;

    Ok(value != 0)
}

pub fn read_account_name(process_id: u32) -> Option<String> {
    let game = Game::new(process_id);
    let game_ptrs = GamePointers::new(process_id);
    if game_ptrs.player_names_state == 0 {
        return None;
    }

    let name_state =
        read_struct::<PlayerNamesState>(process_id, game_ptrs.player_names_state).ok()?;
    name_state
        .account_name(&game)
        .filter(|value| !value.trim().is_empty())
}
