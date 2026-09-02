import { eCharacterClass } from "../../utils/eCharacterClass";

export const getClassBonus = (classId: number): string | null => {
  switch (classId) {
    case eCharacterClass.Shadowblade:
      return "10% Extra Experience";
    case eCharacterClass.Paladin:
      return "10% Extra Experience";
    case eCharacterClass.Bard:
      return "Endurance Regen";
    case eCharacterClass.Minstrel:
      return "Power Regen";
    case eCharacterClass.Skald:
      return "Speed Bonus";
    case eCharacterClass.Sorcerer:
      return "Power Regen";
    case eCharacterClass.Healer:
      return "Augmented Healing";
    default:
      return null;
  }
};
