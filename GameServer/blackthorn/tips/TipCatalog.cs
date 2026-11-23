using System.Collections.Generic;

namespace DOL.GS.Tips
{
    /// <summary>
    /// The server's copy of the eligibility columns of apps/launcher/src/data/tip_data.json, so a
    /// triggered tip is only sent to a player the launcher would show it to. TipCatalogTests keeps
    /// the two in step: add a row here whenever a tip is added there.
    /// </summary>
    public static class TipCatalog
    {
        public sealed record Entry(int Id, int MinLevel, int MaxLevel, int MinRealmRank, int MaxRealmRank, bool IsNewbieTip, int[] ClassIds)
        {
            public bool AppliesTo(GamePlayer player)
            {
                int level = player.Level;
                // Same derivation as the launcher: 10 realm levels per rank, rank 1 at realm level 0.
                int realmRank = player.RealmLevel / 10 + 1;

                if (level < MinLevel || (MaxLevel > 0 && level > MaxLevel))
                    return false;

                if (realmRank < MinRealmRank || (MaxRealmRank > 0 && realmRank > MaxRealmRank))
                    return false;

                if (ClassIds != null && System.Array.IndexOf(ClassIds, player.CharacterClass?.ID ?? 0) < 0)
                    return false;

                return true;
            }
        }

        public static readonly IReadOnlyDictionary<int, Entry> Tips = new Dictionary<int, Entry>
        {
            [1] = new(1, 6, 0, 0, 0, false, null), // Salvaging
            [2] = new(2, 5, 0, 0, 0, false, null), // Crafting
            [3] = new(3, 15, 0, 0, 0, false, null), // Enhancing
            [4] = new(4, 5, 0, 0, 0, false, null), // Looking for Group
            [5] = new(5, 10, 0, 0, 0, false, null), // Market Explorer
            [6] = new(6, 3, 0, 0, 0, false, null), // Bags
            [7] = new(7, 7, 0, 0, 0, false, null), // Item Database
            [8] = new(8, 0, 0, 0, 0, false, null), // Map
            [9] = new(9, 45, 0, 0, 0, false, null), // Keep Reforging
            [10] = new(10, 25, 0, 0, 0, true, null), // Realm War Map
            [11] = new(11, 5, 0, 0, 0, false, null), // Realm Standing
            [12] = new(12, 40, 0, 0, 0, false, null), // Template Builder
            [13] = new(13, 5, 0, 0, 0, false, null), // Bug Reports
            [14] = new(14, 5, 0, 0, 0, true, null), // Guild
            [15] = new(15, 15, 0, 0, 0, false, null), // Doublebind
            [16] = new(16, 5, 0, 0, 0, false, null), // Backup Style
            [17] = new(17, 5, 0, 0, 0, false, null), // Automated Style Chains
            [18] = new(18, 15, 0, 0, 0, false, null), // Weapon Sets
            [19] = new(19, 20, 0, 0, 0, false, null), // Buff Potions
            [20] = new(20, 5, 49, 0, 0, false, new[] { 9, 23, 49 }), // Poisons
            [21] = new(21, 5, 0, 0, 0, false, null), // Chests
            [22] = new(22, 9, 49, 0, 0, false, null), // Effect Windows
            [23] = new(23, 25, 0, 0, 0, false, null), // Downlevel
            [24] = new(24, 9, 35, 0, 0, false, null), // Thidranki
            [25] = new(25, 35, 0, 0, 0, false, null), // Spec Swap
            [26] = new(26, 4, 49, 0, 4, false, null), // Free Respecs
            [27] = new(27, 0, 49, 0, 0, true, null), // Stick and Face
            [28] = new(28, 3, 0, 0, 0, false, null), // BT Keybinds
            [29] = new(29, 2, 0, 0, 0, false, null), // BT UI Basics
            [30] = new(30, 5, 49, 0, 5, false, null), // XP Bonuses by Zone
            [31] = new(31, 3, 49, 0, 0, false, null), // Exploration Points
            [32] = new(32, 5, 49, 0, 0, false, null), // Named Mobs
            [33] = new(33, 2, 0, 0, 0, false, null), // Dig
            [34] = new(34, 15, 0, 0, 0, false, null), // Darkness Falls
            [35] = new(35, 0, 49, 0, 0, false, null), // Kill Tasks
            [36] = new(36, 0, 49, 0, 0, false, null), // First Time Kills
            [37] = new(37, 0, 0, 0, 0, false, null), // Rested XP
            [38] = new(38, 5, 0, 0, 0, false, null), // Buff Command
            [39] = new(39, 47, 0, 0, 0, false, null), // Contender
            [40] = new(40, 25, 0, 0, 0, false, null), // Relics
            [41] = new(41, 25, 0, 0, 0, false, null), // Realm Porting
            [42] = new(42, 25, 0, 0, 0, false, null), // RvR Participation
            [43] = new(43, 15, 0, 0, 0, false, null), // Bounty Point Bonuses
            [44] = new(44, 10, 0, 0, 0, false, null), // Nameplates
            [45] = new(45, 40, 0, 0, 0, false, null), // Patterns
            [46] = new(46, 1, 49, 0, 0, false, null), // Adventurer NPC
            [47] = new(47, 10, 49, 0, 0, true, new[] { 2, 3, 11, 1, 19, 21, 22, 43, 45, 44 }), // Guard
            [48] = new(48, 10, 49, 0, 0, true, new[] { 2, 11, 1, 19, 21, 22, 43, 45, 44, 56, 31, 32, 24 }), // Protect
            [49] = new(49, 10, 49, 0, 0, true, new[] { 2, 3, 11, 1, 19, 21, 22, 43, 45, 44 }), // Block
            [50] = new(50, 10, 49, 0, 0, true, new[] { 3, 4, 9, 23, 25, 49, 50, 10, 11, 31, 24, 32, 43, 44, 56, 48 }), // Evade
            [51] = new(51, 10, 49, 0, 0, true, new[] { 2, 10, 11, 1, 31, 32, 24, 21, 22, 43, 45, 44, 56 }), // Parry
            [52] = new(52, 5, 49, 0, 0, true, null), // Quickcast
            [53] = new(53, 5, 49, 0, 0, true, null), // Mez
            [54] = new(54, 5, 49, 0, 0, true, null), // Root
            [55] = new(55, 5, 49, 0, 0, true, null), // Snare (Magic vs Melee)
            [56] = new(56, 7, 49, 0, 0, true, null), // Dungeons
            [57] = new(57, 35, 0, 0, 0, false, null), // Frontier Dungeons
            [58] = new(58, 20, 0, 0, 0, false, null), // Speed Gems
            [59] = new(59, 5, 49, 0, 0, true, new[] { 3, 4, 9, 23, 25, 49, 50 }), // Stealth
            [60] = new(60, 5, 49, 0, 0, true, new[] { 3, 25, 50 }), // Archery
            [61] = new(61, 5, 49, 0, 0, true, new[] { 9, 11, 23, 43, 49, 50 }), // Dual Wielding
            [62] = new(62, 5, 49, 0, 0, true, new[] { 23, 31 }), // Left Axe
            [63] = new(63, 0, 0, 0, 0, false, null), // Forum
            [64] = new(64, 0, 0, 0, 0, false, null), // Discord
            [65] = new(65, 10, 0, 0, 0, false, null), // Herald
            [66] = new(66, 5, 0, 0, 0, false, null), // Teleporters
            [67] = new(67, 5, 0, 0, 0, true, null), // Recall Stone
            [68] = new(68, 10, 0, 0, 0, false, null), // Loot Rolling
            [69] = new(69, 1, 0, 0, 0, false, null), // Floating Combat Text
            [70] = new(70, 15, 0, 0, 0, false, null), // Tinderboxes
            [71] = new(71, 25, 0, 0, 6, false, null), // Scout Outposts
            [72] = new(72, 35, 0, 0, 0, false, null), // Crafting Quests
            [73] = new(73, 0, 0, 0, 0, true, new[] { 2 }), // Armsman
            [74] = new(74, 0, 0, 0, 0, true, new[] { 1 }), // Paladin
            [75] = new(75, 0, 0, 0, 0, true, new[] { 19 }), // Reaver
            [76] = new(76, 0, 0, 0, 0, true, new[] { 11 }), // Mercenary
            [77] = new(77, 0, 0, 0, 0, true, new[] { 6 }), // Cleric
            [78] = new(78, 0, 0, 0, 0, true, new[] { 10 }), // Friar
            [79] = new(79, 0, 0, 0, 0, true, new[] { 9 }), // Infiltrator
            [80] = new(80, 0, 0, 0, 0, true, new[] { 4 }), // Minstrel
            [81] = new(81, 0, 0, 0, 0, true, new[] { 3 }), // Scout
            [82] = new(82, 0, 0, 0, 0, true, new[] { 13 }), // Cabalist
            [83] = new(83, 0, 0, 0, 0, true, new[] { 12 }), // Necromancer
            [84] = new(84, 0, 0, 0, 0, true, new[] { 8 }), // Sorcerer
            [85] = new(85, 0, 0, 0, 0, true, new[] { 5 }), // Theurgist
            [86] = new(86, 0, 0, 0, 0, true, new[] { 7 }), // Wizard
            [87] = new(87, 0, 0, 0, 0, true, new[] { 22 }), // Warrior
            [88] = new(88, 0, 0, 0, 0, true, new[] { 21 }), // Thane
            [89] = new(89, 0, 0, 0, 0, true, new[] { 24 }), // Skald
            [90] = new(90, 0, 0, 0, 0, true, new[] { 31 }), // Berserker
            [91] = new(91, 0, 0, 0, 0, true, new[] { 32 }), // Savage
            [92] = new(92, 0, 0, 0, 0, true, new[] { 23 }), // Shadowblade
            [93] = new(93, 0, 0, 0, 0, true, new[] { 25 }), // Hunter
            [94] = new(94, 0, 0, 0, 0, true, new[] { 26 }), // Healer
            [95] = new(95, 0, 0, 0, 0, true, new[] { 28 }), // Shaman
            [96] = new(96, 0, 0, 0, 0, true, new[] { 29 }), // Runemaster
            [97] = new(97, 0, 0, 0, 0, true, new[] { 27 }), // Spiritmaster
            [98] = new(98, 0, 0, 0, 0, true, new[] { 30 }), // Bonedancer
            [99] = new(99, 0, 0, 0, 0, true, new[] { 44 }), // Hero
            [100] = new(100, 0, 0, 0, 0, true, new[] { 45 }), // Champion
            [101] = new(101, 0, 0, 0, 0, true, new[] { 43 }), // Blademaster
            [102] = new(102, 0, 0, 0, 0, true, new[] { 46 }), // Warden
            [103] = new(103, 0, 0, 0, 0, true, new[] { 47 }), // Druid
            [104] = new(104, 0, 0, 0, 0, true, new[] { 48 }), // Bard
            [105] = new(105, 0, 0, 0, 0, true, new[] { 55 }), // Animist
            [106] = new(106, 0, 0, 0, 0, true, new[] { 40 }), // Eldritch
            [107] = new(107, 0, 0, 0, 0, true, new[] { 41 }), // Enchanter
            [108] = new(108, 0, 0, 0, 0, true, new[] { 42 }), // Mentalist
            [109] = new(109, 0, 0, 0, 0, true, new[] { 49 }), // Nightshade
            [110] = new(110, 0, 0, 0, 0, true, new[] { 50 }), // Ranger
            [111] = new(111, 0, 0, 0, 0, true, new[] { 56 }), // Valewalker
            [112] = new(112, 1, 0, 0, 5, true, null), // Veil Dust
            [113] = new(113, 5, 0, 0, 5, true, null), // Epic Quests
            [114] = new(114, 40, 0, 0, 6, false, null), // Unique Items
            [115] = new(115, 36, 0, 0, 7, false, null), // Daily Frontier Quests
            [116] = new(116, 1, 0, 0, 0, false, null), // INI Settings
            [117] = new(117, 0, 0, 0, 0, true, null), // Settings
            [118] = new(118, 0, 0, 0, 0, false, null), // Frontier Experience
            [119] = new(119, 0, 0, 0, 0, false, null), // Cashing In Bounty
        };

        public static bool TryGet(int tipId, out Entry entry) => Tips.TryGetValue(tipId, out entry);
    }
}
