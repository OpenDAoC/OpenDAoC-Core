# Blackthorn Launcher

The Blackthorn Launcher installs and starts the game client and manages player-facing enhancements around it.

## Character UI layouts

**Panel snapshot**:
A named, portable copy of one character's panel layout that can be applied to an existing character without changing quickbars, macros, or other UI settings.
_Avoid_: INI snapshot, UI profile

**New-character panel default**:
The panel layout automatically used when the game creates a character UI profile at one exact game resolution. Existing character profiles do not inherit later changes to this default.
_Avoid_: Global panels, default profile

**Game viewport**:
The active game's rendered width and height, which identify the matching new-character panel default.
_Avoid_: Desktop resolution, launcher resolution
