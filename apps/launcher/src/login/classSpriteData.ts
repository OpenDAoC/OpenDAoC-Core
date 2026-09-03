export type RealmKey = "albion" | "midgard" | "hibernia";

const classSpriteIndexes: Record<RealmKey, Record<string, number>> = {
  albion: {
    Armsman: 0,
    Cabalist: 1,
    Cleric: 2,
    Friar: 3,
    Heretic: 4,
    Infiltrator: 5,
    Mauler: 6,
    Mercenary: 7,
    Minstrel: 8,
    Necromancer: 9,
    Paladin: 10,
    Reaver: 11,
    Scout: 12,
    Sorcerer: 13,
    Theurgist: 14,
    Wizard: 15,
  },
  midgard: {
    Thane: 0,
    Shadowblade: 1,
    Shaman: 2,
    Berserker: 3,
    Skald: 4,
    Spiritmaster: 5,
    Warrior: 6,
    Bonedancer: 7,
    Healer: 8,
    Hunter: 9,
    Runemaster: 10,
    Savage: 11,
  },
  hibernia: {
    Animist: 0,
    Nightshade: 1,
    Hero: 2,
    Champion: 3,
    Eldritch: 4,
    Druid: 5,
    Mentalist: 6,
    Enchanter: 7,
    Bard: 8,
    Blademaster: 9,
    Ranger: 10,
    Warden: 11,
    Valewalker: 12,
  },
};

const classAliases: Record<string, string> = {
  Huntress: "Hunter",
  Heroine: "Hero",
  Sorceress: "Sorcerer",
  Armswoman: "Armsman",
};

export function getClassSprite(className?: string) {
  const normalizedName = classAliases[className || ""] || className || "";
  for (const realm of Object.keys(classSpriteIndexes) as RealmKey[]) {
    const index = classSpriteIndexes[realm][normalizedName];
    if (index !== undefined) {
      return {
        realm,
        index,
        count: Object.keys(classSpriteIndexes[realm]).length,
        image: `/classes/new/${realm}-class-sprite.webp`,
        label: className || normalizedName,
      };
    }
  }
  return null;
}
