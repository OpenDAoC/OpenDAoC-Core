using System;
using System.Collections.Generic;
using DOL.GS;

namespace DOL.GS.Services
{
	public static class TemplateScoreCalculator
	{
		private const double STAT_CAP_PER_LEVEL = 1.5;      // 75 at level 50
		private const double RESIST_CAP_PER_LEVEL = 0.5;    // 26 at level 50
		private const double SKILL_CAP_PER_LEVEL = 0.2;     // 11 at level 50

		private const double STAT_WEIGHT = 0.35;
		private const double RESIST_WEIGHT = 0.35;
		private const double SKILL_WEIGHT = 0.30;

		private const int COMPOSITE_SKILL_TARGET = 50;
		private const double MAX_SPEC_LEVEL = 50.0;
		private const double PERCENT_MULTIPLIER = 100.0;

		private static readonly eProperty[] ALL_RESISTS = new eProperty[]
		{
			eProperty.Resist_Body,
			eProperty.Resist_Cold,
			eProperty.Resist_Energy,
			eProperty.Resist_Heat,
			eProperty.Resist_Matter,
			eProperty.Resist_Spirit,
			eProperty.Resist_Crush,
			eProperty.Resist_Slash,
			eProperty.Resist_Thrust
		};

		private static readonly Dictionary<string, eProperty> SPEC_TO_SKILL_MAPPING = new Dictionary<string, eProperty>(StringComparer.OrdinalIgnoreCase)
		{
			// Weapon skills - Albion
			{ "Slash", eProperty.Skill_Slashing },
			{ "Crush", eProperty.Skill_Crushing },
			{ "Thrust", eProperty.Skill_Thrusting },
			{ "Two Handed", eProperty.Skill_Two_Handed },
			{ "Polearm", eProperty.Skill_Polearms },
			{ "Staff", eProperty.Skill_Staff },
			{ "Flexible", eProperty.Skill_Flexible_Weapon },
			{ "Crossbow", eProperty.Skill_Cross_Bows },
			{ "Longbow", eProperty.Skill_Long_bows },

			// Weapon skills - Midgard
			{ "Sword", eProperty.Skill_Sword },
			{ "Hammer", eProperty.Skill_Hammer },
			{ "Axe", eProperty.Skill_Axe },
			{ "Left Axe", eProperty.Skill_Left_Axe },
			{ "Spear", eProperty.Skill_Spear },
			{ "Composite", eProperty.Skill_Composite },
			{ "Thrown Weapons", eProperty.Skill_Thrown_Weapons },

			// Weapon skills - Hibernia
			{ "Blades", eProperty.Skill_Blades },
			{ "Blunt", eProperty.Skill_Blunt },
			{ "Piercing", eProperty.Skill_Piercing },
			{ "Large Weaponry", eProperty.Skill_Large_Weapon },
			{ "Celtic Dual", eProperty.Skill_Celtic_Dual },
			{ "Celtic Spear", eProperty.Skill_Celtic_Spear },
			{ "Scythe", eProperty.Skill_Scythe },
			{ "Recurve Bow", eProperty.Skill_RecurveBow },

			// Defense
			{ "Parry", eProperty.Skill_Parry },
			{ "Shields", eProperty.Skill_Shields },

			// Stealth
			{ "Stealth", eProperty.Skill_Stealth },
			{ "Critical Strike", eProperty.Skill_Critical_Strike },
			{ "Dual Wield", eProperty.Skill_Dual_Wield },
			{ "Envenom", eProperty.Skill_Envenom },

			// Magic - Albion
			{ "Body Magic", eProperty.Skill_Body },
			{ "Matter Magic", eProperty.Skill_Matter },
			{ "Spirit Magic", eProperty.Skill_Spirit },
			{ "Mind Magic", eProperty.Skill_Mind },
			{ "Earth Magic", eProperty.Skill_Earth },
			{ "Cold Magic", eProperty.Skill_Cold },
			{ "Fire Magic", eProperty.Skill_Fire },
			{ "Wind Magic", eProperty.Skill_Wind },
			{ "Death Servant", eProperty.Skill_DeathSight },
			{ "Pain Working", eProperty.Skill_Pain_working },
			{ "Death Sight", eProperty.Skill_DeathSight },

			// Magic - Midgard
			{ "Darkness", eProperty.Skill_Darkness },
			{ "Suppression", eProperty.Skill_Suppression },
			{ "Runecarving", eProperty.Skill_Runecarving },
			{ "Summoning", eProperty.Skill_Summoning },
			{ "Bone Army", eProperty.Skill_BoneArmy },

			// Magic - Hibernia
			{ "Arboreal Path", eProperty.Skill_Arboreal },
			{ "Creeping Path", eProperty.Skill_Creeping },
			{ "Verdant Path", eProperty.Skill_Verdant },
			{ "Light", eProperty.Skill_Light },
			{ "Mana", eProperty.Skill_Mana },
			{ "Enchantments", eProperty.Skill_Enchantments },
			{ "Mentalism", eProperty.Skill_Mentalism },
			{ "Regrowth", eProperty.Skill_Regrowth },
			{ "Nurture", eProperty.Skill_Nurture },
			{ "Nature", eProperty.Skill_Nature },
			{ "Music", eProperty.Skill_Music },
			{ "Valor", eProperty.Skill_Valor },
			{ "Void", eProperty.Skill_Void },
			{ "Mend", eProperty.Skill_Mending },
			{ "Augmentation", eProperty.Skill_Augmentation },

			// Other
			{ "Archery", eProperty.Skill_Archery },
			{ "Beastcraft", eProperty.Skill_BeastCraft },
			{ "Pacification", eProperty.Skill_Pacification },
			{ "Savagery", eProperty.Skill_Savagery },
			{ "Instruments", eProperty.Skill_Instruments },
			{ "Enhancement", eProperty.Skill_Enhancement },
			{ "Smite", eProperty.Skill_Smiting },
			{ "Rejuvenation", eProperty.Skill_Rejuvenation },
			{ "Chants", eProperty.Skill_Chants },
		};

		public static double CalculateTemplateScore(GamePlayer player)
		{
			if (player == null)
				return 0.0;

			double statScore = CalculateStatScore(player);
			double resistScore = CalculateResistScore(player);
			double skillScore = CalculateSkillScore(player);

			double finalScore = (statScore * STAT_WEIGHT) +
			                   (resistScore * RESIST_WEIGHT) +
			                   (skillScore * SKILL_WEIGHT);

			return Math.Max(0.0, Math.Min(100.0, finalScore));
		}

		private static double CalculateStatScore(GamePlayer player)
		{
			var relevantStats = GetRelevantStats(player);
			if (relevantStats.Count == 0)
				return 100.0;

			int level = player.Level;
			double statCap = level * STAT_CAP_PER_LEVEL;

			double totalPoints = 0.0;
			double totalWeight = 0.0;

			foreach (var statInfo in relevantStats)
			{
				int itemBonus = player.ItemBonus[(eProperty)statInfo.Stat];
				double cappedBonus = Math.Min(itemBonus, statCap);
				double percentOfCap = CalculatePercentOfCap(cappedBonus, statCap);

				totalPoints += percentOfCap * statInfo.Weight;
				totalWeight += statInfo.Weight;
			}

			return totalWeight > 0 ? (totalPoints / totalWeight) : 100.0;
		}

		private static double CalculateResistScore(GamePlayer player)
		{
			int level = player.Level;
			double resistCap = (level / 2.0) + 1.0;

			double totalPoints = 0.0;

			foreach (var resist in ALL_RESISTS)
			{
				int itemBonus = player.ItemBonus[resist];
				double cappedBonus = Math.Min(itemBonus, resistCap);
				double percentOfCap = CalculatePercentOfCap(cappedBonus, resistCap);

				totalPoints += percentOfCap;
			}

			return totalPoints / ALL_RESISTS.Length;
		}

		private static double CalculateSkillScore(GamePlayer player)
		{
			var specs = ParseSerializedSpecs(player.DBCharacter?.SerializedSpecs ?? "");

			if (specs.Count == 0)
				return 100.0;

			int level = player.Level;
			double skillCap = (level / 5.0) + 1.0;
			int realmRankBonus = player.RealmLevel / 10;

			double totalWeightedPoints = 0.0;
			double totalWeight = 0.0;

			foreach (var kvp in specs)
			{
				string specName = kvp.Key;
				int specLevel = kvp.Value;

				if (string.IsNullOrEmpty(specName) || specLevel <= 1)
					continue;

				eProperty? skillProperty = GetSkillPropertyForSpec(specName);

				if (skillProperty.HasValue)
				{
					double specWeight = specLevel / MAX_SPEC_LEVEL;
					int itemBonus = player.ItemBonus[skillProperty.Value];
					int compositeSkill = specLevel + itemBonus + realmRankBonus;

					double creditForBonus;

					if (itemBonus >= skillCap)
					{
						// Full credit if at item cap
						creditForBonus = skillCap;
					}
					else if (compositeSkill <= COMPOSITE_SKILL_TARGET)
					{
						// Full credit for bonuses helping reach composite 50
						creditForBonus = itemBonus;
					}
					else
					{
						// Partial credit: full for portion reaching 50, half for overcap
						int bonusToReach50 = Math.Max(0, COMPOSITE_SKILL_TARGET - specLevel - realmRankBonus);
						bonusToReach50 = Math.Min(bonusToReach50, itemBonus);

						int bonusBeyond50 = itemBonus - bonusToReach50;

						creditForBonus = bonusToReach50 + (bonusBeyond50 * 0.5);
					}

					double percentOfCap = CalculatePercentOfCap(creditForBonus, skillCap);

					totalWeightedPoints += percentOfCap * specWeight;
					totalWeight += specWeight;
				}
			}

			return totalWeight > 0 ? (totalWeightedPoints / totalWeight) : 100.0;
		}

		private static List<StatInfo> GetRelevantStats(GamePlayer player)
		{
			var stats = new List<StatInfo>();
			var charClass = player.CharacterClass;

			if (charClass == null)
				return stats;

			switch (charClass.ClassType)
			{
				case eClassType.ListCaster:
					stats.Add(new StatInfo(eStat.DEX, 1.0));
					stats.Add(new StatInfo(eStat.CON, 1.0));
					if (charClass.ManaStat != eStat.UNDEFINED)
						stats.Add(new StatInfo(eStat.ACU, 1.0));
					break;

				case eClassType.PureTank:
					stats.Add(new StatInfo(eStat.STR, 1.0));
					stats.Add(new StatInfo(eStat.DEX, 1.0));
					stats.Add(new StatInfo(eStat.CON, 1.0));
					stats.Add(new StatInfo(eStat.QUI, 1.0));
					break;

				case eClassType.Hybrid:
					stats.Add(new StatInfo(eStat.STR, 1.0));
					stats.Add(new StatInfo(eStat.DEX, 1.0));
					stats.Add(new StatInfo(eStat.CON, 1.0));
					stats.Add(new StatInfo(eStat.QUI, 1.0));
					if (charClass.ManaStat != eStat.UNDEFINED)
						stats.Add(new StatInfo(eStat.ACU, 0.5)); // 50% weight
					break;
			}

			return stats;
		}

		private static Dictionary<string, int> ParseSerializedSpecs(string serializedSpecs)
		{
			var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

			if (string.IsNullOrEmpty(serializedSpecs))
				return result;

			var specPairs = serializedSpecs.Split(';');

			foreach (var specPair in specPairs)
			{
				if (string.IsNullOrWhiteSpace(specPair))
					continue;

				var parts = specPair.Split('|');
				if (parts.Length == 2)
				{
					string specName = parts[0].Trim();
					if (int.TryParse(parts[1], out int level) && level > 0)
					{
						result[specName] = level;
					}
				}
			}

			return result;
		}

		private static eProperty? GetSkillPropertyForSpec(string specName)
		{
			if (SPEC_TO_SKILL_MAPPING.TryGetValue(specName, out var property))
				return property;

			return null;
		}

		private static double CalculatePercentOfCap(double value, double cap)
		{
			return cap > 0 ? (value / cap) * PERCENT_MULTIPLIER : PERCENT_MULTIPLIER;
		}

		private class StatInfo
		{
			public eStat Stat { get; }
			public double Weight { get; }

			public StatInfo(eStat stat, double weight)
			{
				Stat = stat;
				Weight = weight;
			}
		}
	}
}
