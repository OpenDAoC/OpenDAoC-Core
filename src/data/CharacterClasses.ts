enum CharacterClass {
    Unknown = 0,

    // Albion classes
    Armsman = 2,
    Cabalist = 13,
    Cleric = 6,
    Friar = 10,
    Heretic = 33,
    Infiltrator = 9,
    Mercenary = 11,
    Minstrel = 4,
    Necromancer = 12,
    Paladin = 1,
    Reaver = 19,
    Scout = 3,
    Sorcerer = 8,
    Theurgist = 5,
    Wizard = 7,

    // Midgard classes
    Berserker = 31,
    Bonedancer = 30,
    Healer = 26,
    Hunter = 25,
    Runemaster = 29,
    Savage = 32,
    Shadowblade = 23,
    Shaman = 28,
    Skald = 24,
    Spiritmaster = 27,
    Thane = 21,
    Valkyrie = 34,
    Warlock = 59,
    Warrior = 22,

    // Hibernia classes
    Animist = 55,
    Bainshee = 39,
    Bard = 48,
    Blademaster = 43,
    Champion = 45,
    Druid = 47,
    Eldritch = 40,
    Enchanter = 41,
    Hero = 44,
    Mentalist = 42,
    Nightshade = 49,
    Ranger = 50,
    Valewalker = 56,
    Vampiir = 58,
    Warden = 46,
}

// Helper function to get class name from class ID
export function getCharacterClassName(classId: number): string 
{
    const className = CharacterClass[classId];
    return className || '';
}