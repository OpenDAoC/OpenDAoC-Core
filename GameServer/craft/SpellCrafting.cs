using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using DOL.GS.ServerProperties;
using DOL.Language;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Linq;

namespace DOL.GS
{
    public class SpellCrafting : AdvancedCraftingSkill
	{
		public sealed class SpellcraftEnhancementBuff
		{
			public int Tier { get; init; }
			public double DamageAdd { get; init; }
			public double DamageShield { get; init; }
			public int HealthRegen { get; init; }
			public int PowerRegen { get; init; }
			public int EnduranceRegen { get; init; }
			public int OutOfCombatSpeedPercent { get; init; }
			public double CraftSpeedBonus { get; init; }
			public bool ShowClassRelatedDrops { get; init; }
		}

		private const int SpellcraftEnhancementBaseSpellId = 980000;
		public const int SpellcraftEnhancementGroupRange = 3000;
		private const int SpellcraftEnhancementRangeMonitorInterval = 2500;
		private const int UnselectedSpellcraftEnhancementSpellSlot = -1;

		private static readonly ConcurrentDictionary<GamePlayer, ECSGameTimer> SpellcraftEnhancementRangeMonitors = new();

		private sealed class SpellcraftEnhancementSpellSpec
		{
			public int Slot { get; init; }
			public string PassiveKey { get; init; }
			public eSpellType SpellType { get; init; }
			public string Name { get; init; }
			public double Value { get; init; }
			public double Damage { get; init; }
			public int Frequency { get; init; }
			public int DamageType { get; init; }
			public int ClientEffect { get; init; }
			public int Icon { get; init; }
		}

        protected override String Profession
        {
            get
            {
                return "CraftersProfession.Spellcrafter";
            }
        }

        private static readonly int[,] itemMaxBonusLevel =  // taken from mythic Spellcraft calculator
		{
			{0,1,1,1,1,1,1},
			{1,1,1,1,1,2,2},
			{1,1,1,2,2,2,2},
			{1,1,2,2,2,3,3},
			{1,2,2,2,3,3,4},
			{1,2,2,3,3,4,4},
			{2,2,3,3,4,4,5},
			{2,3,3,4,4,5,5},
			{2,3,3,4,5,5,6},
			{2,3,4,4,5,6,7},
			{2,3,4,5,6,6,7},
			{3,4,4,5,6,7,8},
			{3,4,5,6,6,7,9},
			{3,4,5,6,7,8,9},
			{3,4,5,6,7,8,10},
			{3,5,6,7,8,9,10},
			{4,5,6,7,8,10,11},
			{4,5,6,8,9,10,12},
			{4,6,7,8,9,11,12},
			{4,6,7,8,10,11,13},
			{4,6,7,9,10,12,13},
			{5,6,8,9,11,12,14},
			{5,7,8,10,11,13,15},
			{5,7,9,10,12,13,15},
			{5,7,9,10,12,14,16},
			{5,8,9,11,12,14,16},
			{6,8,10,11,13,15,17},
			{6,8,10,12,13,15,18},
			{6,8,10,12,14,16,18},
			{6,9,11,12,14,16,19},
			{6,9,11,13,15,17,20},
			{7,9,11,13,15,17,20},
			{7,10,12,14,16,18,21},
			{7,10,12,14,16,19,21},
			{7,10,12,14,17,19,22},
			{7,10,13,15,17,20,23},
			{8,11,13,15,17,20,23},
			{8,11,13,16,18,21,24},
			{8,11,14,16,18,21,24},
			{8,11,14,16,19,22,25},
			{8,12,14,17,19,22,26},
			{9,12,15,17,20,23,26},
			{9,12,15,18,20,23,27},
			{9,13,15,18,21,24,27},
			{9,13,16,18,21,24,28},
			{9,13,16,19,22,25,29},
			{10,13,16,19,22,25,29},
			{10,14,17,20,23,26,30},
			{10,14,17,20,23,27,31},
			{10,14,17,20,23,27,31},
			{10,15,18,21,24,28,32},
		};

        private static readonly int[] OCStartPercentages = { 0, 10, 20, 30, 50, 70 };
        private static readonly int[] ItemQualOCModifiers = { 0, 0, 6, 8, 10, 18, 26 };

		public SpellCrafting()
		{
			Icon = 0x0D;
			Name = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, 
				"Crafting.Name.Evocation");
			eSkill = eCraftingSkill.SpellCrafting;
		}

		public static int GetEnhancementTierForLevel(int itemLevel)
		{
			if (itemLevel < 10)
				return 1;

			if (itemLevel < 20)
				return 2;

			return 3;
		}

		public static SpellcraftEnhancementBuff GetSpellcraftEnhancementBuff(int tier)
		{
			return tier switch
			{
				1 => new SpellcraftEnhancementBuff
				{
					Tier = 1,
					DamageAdd = 0.5,
					DamageShield = 0.5,
					HealthRegen = 4,
					PowerRegen = 0,
					EnduranceRegen = 0,
					OutOfCombatSpeedPercent = 123,
					CraftSpeedBonus = 0.05,
					ShowClassRelatedDrops = true,
				},
				2 => new SpellcraftEnhancementBuff
				{
					Tier = 2,
					DamageAdd = 1.0,
					DamageShield = 1.0,
					HealthRegen = 6,
					PowerRegen = 0,
					EnduranceRegen = 0,
					OutOfCombatSpeedPercent = 134,
					CraftSpeedBonus = 0.10,
					ShowClassRelatedDrops = true,
				},
				_ => new SpellcraftEnhancementBuff
				{
					Tier = 3,
					DamageAdd = 1.5,
					DamageShield = 1.5,
					HealthRegen = 8,
					PowerRegen = 1,
					EnduranceRegen = 1,
					OutOfCombatSpeedPercent = 145,
					CraftSpeedBonus = 0.15,
					ShowClassRelatedDrops = true,
				},
			};
		}

		public static bool TryGetSpellcraftEnhancementTier(DbInventoryItem item, out int tier)
        {
            tier = 0;

			if (item?.ItemData == null)
			{
				return false;
			}

			var metadata = item.ItemData.GetMetadata();
			tier = metadata?.AdditionalData?.SpellcraftEnhancementTier ?? 0;
            return tier > 0;
		}

		public static SpellcraftEnhancementBuff GetEquippedSpellcraftEnhancementBuff(GamePlayer player)
		{
			if (player?.Inventory?.EquippedItems == null)
				return null;

			SpellcraftEnhancementBuff highestBuff = null;

			foreach (var equippedItem in player.Inventory.EquippedItems)
			{
				if (!IsSpellcraftEnhancementItemInUse(player, equippedItem) || !TryGetSpellcraftEnhancementTier(equippedItem, out int tier))
					continue;

				if (highestBuff == null || tier > highestBuff.Tier)
					highestBuff = GetSpellcraftEnhancementBuff(tier);
			}

			return highestBuff;
		}

		public static bool HasMobDropVisibilityBonus(GamePlayer player)
		{
			return false;
		}

		public static List<Spell> GetSpellcraftEnhancementSpells(DbInventoryItem item)
		{
			List<Spell> spells = new();

            if (!TryGetSpellcraftEnhancementTier(item, out int tier))
				return spells;

            SpellcraftEnhancementSpellSpec spec = GetSelectedSpellSpec(item, tier);
			if (spec == null)
				return spells;

			int? awakeningStep = item.ItemData?.GetMetadata()?.AdditionalData?.SpellcraftStepsApplied;
			if (awakeningStep != null)
			{
				spec = ScaleForAwakening(spec, awakeningStep.Value);
				if (spec == null)
					return spells;
			}

			DbSpell dbSpell = CreateSpellcraftEnhancementSpell(item, tier, spec);
			spells.Add(new Spell(dbSpell, item.Level));

			return spells;
		}

		/// <summary>
		/// The passive at the strength an awakening step unlocks: a third per step. Speed scales its bonus
		/// over normal speed, and the +1 regeneration passives cannot be split, so they unlock at the last step.
		/// Returns null while nothing is unlocked yet.
		/// </summary>
		private static SpellcraftEnhancementSpellSpec ScaleForAwakening(SpellcraftEnhancementSpellSpec spec, int step)
		{
			if (step <= 0)
				return null;

			if (step >= QualityAssessmentService.AwakeningSteps)
				return spec;

			double value = spec.SpellType switch
			{
				eSpellType.SpeedEnhancement => 100 + QualityAssessmentService.GetAwakenedValue(spec.Value - 100, step),
				eSpellType.PowerRegenBuff or eSpellType.EnduranceRegenBuff => 0,
				_ => Math.Round(QualityAssessmentService.GetAwakenedValue(spec.Value, step)),
			};
			double damage = QualityAssessmentService.GetAwakenedValue(spec.Damage, step);

			if (value <= 0 && damage <= 0)
				return null;

			return new SpellcraftEnhancementSpellSpec
			{
				Slot = spec.Slot,
				PassiveKey = spec.PassiveKey,
				SpellType = spec.SpellType,
				Name = spec.Name,
				Value = value,
				Damage = damage,
				Frequency = spec.Frequency,
				DamageType = spec.DamageType,
				ClientEffect = spec.ClientEffect,
				Icon = spec.Icon,
			};
		}

		/// <summary>
		/// What the item's spellcraft enhancement grants at full strength, e.g. "Health Regeneration · up to +30
		/// to your weakest main stat". Older enhancements name the stat written into the item instead.
		/// </summary>
		public static string DescribeInfusion(DbInventoryItem item)
		{
			if (!TryGetSpellcraftEnhancementTier(item, out int tier))
				return string.Empty;

			string passive = GetSpellcraftEnhancementSpellName(GetSelectedSpellSpec(item, tier));
			ItemMetadataAdditionalData additionalData = item.ItemData?.GetMetadata()?.AdditionalData;
			if (additionalData?.SpellcraftStepsApplied != null)
			{
				int itemLevel = item.ItemData.ItemLevelPreEnhancement > 0 ? item.ItemData.ItemLevelPreEnhancement : item.Level;
				return DescribeAdaptiveResult(passive, SpellcraftAdaptiveStat.GetFullValue(itemLevel));
			}

			int statProperty = additionalData?.SpellcraftEnhancementStatProperty ?? 0;
			int statValue = additionalData?.SpellcraftEnhancementStatValue ?? 0;
			if (statProperty <= 0 || statValue <= 0)
				return passive;

			return $"{passive} · +{statValue} {SkillBase.GetPropertyName((eProperty)statProperty)}";
		}

		public static string DescribeAdaptiveResult(string passive, int statValue)
		{
			return $"{passive} · up to +{statValue} to your weakest main stat";
		}

		/// <summary>
		/// Infusions take their tier from the item's level before any enhancement.
		/// </summary>
		public static int GetInfusionTier(DbInventoryItem item)
		{
			if (item == null)
				return 1;

			int itemLevel = item.ItemData?.ItemLevelPreEnhancement > 0 ? item.ItemData.ItemLevelPreEnhancement : item.Level;
			return GetEnhancementTierForLevel(itemLevel);
		}

		public static bool AppendSpellcraftEnhancementDelveInfo(List<string> output, GamePlayer player, DbInventoryItem item)
		{
			if (output == null || player == null || item == null)
				return false;

			List<Spell> spells = GetSpellcraftEnhancementSpells(item);
			if (spells.Count == 0)
				return false;

			SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
			if (spellLine == null)
			{
				output.Add("- Item_Effects Spell Line Missing");
				output.Add(" ");
				return true;
			}

			foreach (Spell spell in spells)
			{
				output.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "DetailDisplayHandler.WriteMagicalBonuses.MagicAbility"));

				ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(player, spell, spellLine);
				if (spellHandler != null)
				{
					output.AddRange(spellHandler.DelveInfo);
					output.Add(" ");
				}
				else
				{
					output.Add("-" + spell.Name + " (Spell Handler Not Implemented)");
				}

				output.Add("- This spell is active while the item is equipped.");
				output.Add(" ");
			}

			return true;
		}

		public static void ApplySpellcraftEnhancementBuffs(GameInventoryItem item, GamePlayer player)
		{
			if (item == null || player == null)
				return;

			if (IsPlayerInRvR(player) || !IsSpellcraftEnhancementItemInUse(player, item))
				return;

			SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
			if (spellLine == null)
				return;

			foreach (Spell spell in GetSpellcraftEnhancementSpells(item))
            {
				if (HasActiveSpellcraftEnhancementOfSameSlotAtLeastAsGood(player, spell))
					continue;

				spell.Duration = ushort.MaxValue * 1000;
                ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(player, spell, spellLine);

				spellHandler?.StartSpell(player, item);
				ApplySpellcraftEnhancementSpellToPets(player, spell, spellLine);
			}

			StartSpellcraftEnhancementRangeMonitor(player);
		}

		// Weapon-slot items only count while they are part of the active weapon set (e.g. a shield is unused while a two-hander is drawn).
		internal static bool IsSpellcraftEnhancementItemInUse(GamePlayer player, DbInventoryItem item)
		{
			int mask = player.VisibleActiveWeaponSlots;

			return (eInventorySlot) item.SlotPosition switch
			{
				eInventorySlot.RightHandWeapon => (mask & 0x0F) == 0,
				eInventorySlot.LeftHandWeapon => (mask & 0xF0) == 0x10,
				eInventorySlot.TwoHandWeapon => (mask & 0x0F) == 2,
				eInventorySlot.DistanceWeapon => (mask & 0x0F) == 3,
				_ => true
			};
		}

		private static IEnumerable<GameLiving> GetPets(GamePlayer player)
		{
			GameNPC pet = player?.ControlledBrain?.Body;

			if (pet == null)
				yield break;

			yield return pet;

			foreach (IControlledBrain subPet in pet.ControlledNpcList ?? [])
			{
				if (subPet?.Body != null)
					yield return subPet.Body;
			}
		}

		private static void ApplySpellcraftEnhancementSpellToPets(GamePlayer player, Spell spell, SpellLine spellLine)
		{
			if (ScriptMgr.CreateSpellHandler(player, spell, spellLine) is not SpellHandler spellHandler)
				return;

			foreach (GameLiving pet in GetPets(player))
			{
				if (!TryRefreshExistingSpellcraftEnhancement(pet, spell))
					spellHandler.ApplyEffectOnTarget(pet);
			}
		}

		public static void RefreshEquippedSpellcraftEnhancementBuffs(GamePlayer player)
		{
			if (player?.Inventory?.EquippedItems == null)
				return;

			if (IsPlayerInRvR(player))
			{
				RemoveActiveSpellcraftEnhancementBuffs(player);
				return;
			}

			SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
			if (spellLine == null)
				return;

			foreach (var bestSpell in GetBestEquippedSpellcraftEnhancementSpells(player).Values)
			{
				Spell spell = bestSpell.Spell;
				spell.Duration = ushort.MaxValue * 1000;
				ApplySpellcraftEnhancementSpellToPets(player, spell, spellLine);

				if (TryRefreshExistingSpellcraftEnhancement(player, spell))
					continue;

				ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(player, spell, spellLine);
				spellHandler?.StartSpell(player, bestSpell.Item);
			}
			StartSpellcraftEnhancementRangeMonitor(player);
		}

		private static Dictionary<int, (DbInventoryItem Item, Spell Spell)> GetBestEquippedSpellcraftEnhancementSpells(GamePlayer player)
		{
			Dictionary<int, (DbInventoryItem Item, Spell Spell)> bestSpellsBySlot = new();

			if (player?.Inventory?.EquippedItems == null)
				return bestSpellsBySlot;

			foreach (DbInventoryItem item in player.Inventory.EquippedItems)
			{
				if (!IsSpellcraftEnhancementItemInUse(player, item) || !TryGetSpellcraftEnhancementTier(item, out _))
					continue;

				Spell spell = GetEquippedSpellcraftEnhancementSpell(item);
				if (spell == null)
					continue;

				int slot = GetSpellcraftEnhancementSpellSlot(spell);
				if (slot == UnselectedSpellcraftEnhancementSpellSlot)
					continue;

				if (!bestSpellsBySlot.TryGetValue(slot, out var existing) || IsSpellcraftEnhancementSpellBetter(spell, existing.Spell))
					bestSpellsBySlot[slot] = (item, spell);
			}

			return bestSpellsBySlot;
		}

		private readonly record struct EquippedEnhancementSpellKey(string SourceKey, string SourceName, int Level, int Tier,
			SpellcraftEnhancementSpellSpec Spec, int AwakeningStep);

		// The range monitor asks every 2.5 s for each player wearing enhanced gear: building the spell
		// (a DbSpell, its Spell and their strings) each time was most of TimerService's garbage. An item's
		// spell depends only on the key, so it is built once and shared, always lasting until removed.
		private static readonly ConcurrentDictionary<EquippedEnhancementSpellKey, Spell> EquippedEnhancementSpells = new();
		// Sized for every bot's gear (19,000 bots overflowed 4,096 and cleared it again and again). Counted here:
		// ConcurrentDictionary.Count takes every lock in the table, and was asked on each miss.
		private const int EquippedEnhancementSpellLimit = 200_000;
		private static int _equippedEnhancementSpellCount;

		private static Spell GetEquippedSpellcraftEnhancementSpell(DbInventoryItem item)
		{
			if (!TryGetSpellcraftEnhancementTier(item, out int tier))
				return null;

			SpellcraftEnhancementSpellSpec spec = GetSelectedSpellSpec(item, tier);
			if (spec == null)
				return null;

			int awakeningStep = item.ItemData?.GetMetadata()?.AdditionalData?.SpellcraftStepsApplied ?? -1;
			EquippedEnhancementSpellKey key = new(item.Id_nb ?? item.Name ?? string.Empty, item.Name, item.Level, tier, spec, awakeningStep);
			if (EquippedEnhancementSpells.TryGetValue(key, out Spell spell))
				return spell;

			List<Spell> spells = GetSpellcraftEnhancementSpells(item);
			spell = spells.Count == 0 ? null : spells[0];
			if (spell != null)
				spell.Duration = ushort.MaxValue * 1000;

			if (Volatile.Read(ref _equippedEnhancementSpellCount) >= EquippedEnhancementSpellLimit)
			{
				EquippedEnhancementSpells.Clear();
				Volatile.Write(ref _equippedEnhancementSpellCount, 0);
			}
			if (EquippedEnhancementSpells.TryAdd(key, spell))
			{
				Interlocked.Increment(ref _equippedEnhancementSpellCount);
				return spell;
			}
			return EquippedEnhancementSpells.TryGetValue(key, out Spell existing) ? existing : spell;
		}

		public static void HandleZoneChanged(GamePlayer player, Zone oldZone, Zone newZone)
		{
			if (player == null)
				return;

			bool wasRvR = oldZone?.IsRvR == true || oldZone?.ZoneRegion?.IsRvR == true;
			bool isRvR = newZone?.IsRvR == true || newZone?.ZoneRegion?.IsRvR == true;

			if (wasRvR == isRvR)
				return;

			// The adaptive stat is off in RvR too: take it off on the way in, put it back on the way out.
			SpellcraftAdaptiveStat.Refresh(player);
			player.Out.SendCharStatsUpdate();
			player.Out.SendUpdatePlayer();

			if (isRvR)
			{
				RemoveActiveSpellcraftEnhancementBuffs(player);
				return;
			}

			RefreshEquippedSpellcraftEnhancementBuffs(player);
		}

		private static bool TryRefreshExistingSpellcraftEnhancement(GameLiving living, Spell spell)
		{
			ECSGameSpellEffect existingEffect = null;
			foreach (ECSGameSpellEffect effect in living.effectListComponent.GetSpellEffects())
			{
				if (!IsSameSpellcraftEnhancementSlot(effect.SpellHandler?.Spell, spell))
					continue;
				existingEffect = effect;
				break;
			}

			if (existingEffect == null || IsSpellcraftEnhancementSpellBetter(spell, existingEffect.SpellHandler?.Spell))
				return false;

			if (existingEffect.IsDisabled && !HasActiveConflictingEffect(living, existingEffect))
				existingEffect.Enable();

			return true;
		}

		private static bool HasActiveConflictingEffect(GameLiving living, ECSGameSpellEffect spellcraftEffect)
		{
			foreach (ECSGameSpellEffect effect in living.effectListComponent.GetSpellEffects(spellcraftEffect.EffectType))
			{
				if (effect == spellcraftEffect || !effect.IsActive)
					continue;

				if (effect.SpellHandler?.HasConflictingEffectWith(spellcraftEffect.SpellHandler) == true ||
					spellcraftEffect.SpellHandler?.HasConflictingEffectWith(effect.SpellHandler) == true)
					return true;
			}

			return false;
		}

		private static bool HasActiveSpellcraftEnhancementOfSameSlotAtLeastAsGood(GameLiving living, Spell spell)
		{
			if (living?.effectListComponent == null || spell == null)
				return false;

			foreach (ECSGameSpellEffect effect in living.effectListComponent.GetSpellEffects())
			{
				if (!effect.IsActive)
					continue;

				if (IsSameSpellcraftEnhancementSlot(effect.SpellHandler?.Spell, spell) &&
					!IsSpellcraftEnhancementSpellBetter(spell, effect.SpellHandler?.Spell))
					return true;
			}

			return false;
		}

		private static bool IsSpellcraftEnhancementSpellBetter(Spell candidate, Spell existing)
		{
			if (candidate == null)
				return false;

			if (existing == null)
				return true;

			if (candidate.Value > 0 || existing.Value > 0)
				return candidate.Value > existing.Value;

			return candidate.Damage > existing.Damage;
		}

		private static bool IsSameSpellcraftEnhancementSlot(Spell existingSpell, Spell newSpell)
		{
			int existingSlot = GetSpellcraftEnhancementSpellSlot(existingSpell);
			if (existingSlot == UnselectedSpellcraftEnhancementSpellSlot)
				return false;

			return existingSlot == GetSpellcraftEnhancementSpellSlot(newSpell);
		}

		private static int GetSpellcraftEnhancementSpellSlot(Spell spell)
		{
			if (spell == null || spell.ID < SpellcraftEnhancementBaseSpellId)
				return UnselectedSpellcraftEnhancementSpellSlot;

			int slot = (spell.ID - SpellcraftEnhancementBaseSpellId) % 10;
			return slot >= 0 ? slot : UnselectedSpellcraftEnhancementSpellSlot;
		}

		public static void ApplySpellcraftEnhancementBuffs(GamePlayer player, int tier, string sourceName, string sourceKey)
		{
			if (player == null || tier < 1)
				return;

			if (IsPlayerInRvR(player))
				return;

			SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
			if (spellLine == null)
				return;

			SpellcraftEnhancementSpellSpec spec = GetSelectedSpellSpec(sourceKey, tier);
			if (spec == null)
				return;

			Spell spell = new(CreateSpellcraftEnhancementSpell(sourceKey, sourceName, tier, spec), player.Level);
			if (HasActiveSpellcraftEnhancementOfSameSlotAtLeastAsGood(player, spell))
				return;

			spell.Duration = 30000;
			ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(player, spell, spellLine);
			spellHandler?.StartSpell(player);
		}

		public static void RemoveSpellcraftEnhancementBuffs(GameInventoryItem item, GamePlayer player)
		{
			if (item == null || player == null)
				return;

			HashSet<int> spellIds = GetSpellcraftEnhancementSpells(item).Select(spell => spell.ID).ToHashSet();
			if (spellIds.Count == 0)
				return;

			bool Filter(ISpellHandler handler) => handler.Caster == player && spellIds.Contains(handler.Spell.ID);

			foreach (GameLiving living in GetPets(player).Prepend(player))
				EndSpellcraftEnhancementEffects(living, Filter);

			Group group = player.Group;
			if (group == null)
				return;

			foreach (GamePlayer member in new List<GamePlayer>(group.GetPlayersInTheGroup()))
			{
				if (member == player)
					continue;

				foreach (GameLiving living in GetPets(member).Prepend(member))
					EndSpellcraftEnhancementEffects(living, Filter);
			}
		}

		public static void RemoveSpellcraftEnhancementBuffs(GamePlayer player, int tier, string sourceName, string sourceKey)
		{
			if (player == null || tier < 1)
				return;

			List<ECSGameSpellEffect> spellEffects = player.effectListComponent.GetSpellEffects();
			SpellcraftEnhancementSpellSpec spec = GetSelectedSpellSpec(sourceKey, tier);
			if (spec == null)
				return;

			HashSet<int> spellIds =
			[
				new Spell(CreateSpellcraftEnhancementSpell(sourceKey, sourceName, tier, spec), player.Level).ID,
			];

			foreach (ECSGameSpellEffect effect in spellEffects)
			{
				if (!spellIds.Contains(effect.SpellHandler.Spell.ID))
					continue;

				effect.End();
			}
		}

		private static void RemoveActiveSpellcraftEnhancementBuffs(GamePlayer player)
		{
			if (player?.effectListComponent == null)
				return;

			foreach (GameLiving living in GetPets(player).Prepend(player))
			{
				foreach (ECSGameSpellEffect effect in living.effectListComponent.GetSpellEffects())
				{
					if (effect?.SpellHandler?.Spell?.ID < SpellcraftEnhancementBaseSpellId)
						continue;

					effect.End();
				}
			}
		}

		internal static bool IsPlayerInRvR(GamePlayer player)
		{
			return player?.CurrentZone?.IsRvR == true || player?.CurrentRegion?.IsRvR == true;
		}

		#region Group sharing

		[GameServerStartedEvent]
		public static void RegisterSpellcraftEnhancementGroupEvents(DOLEvent e, object sender, EventArgs args)
		{
			GameEventMgr.AddHandlerUnique(GroupEvent.MemberJoined, OnSpellcraftEnhancementMemberJoined);
			GameEventMgr.AddHandlerUnique(GroupEvent.MemberDisbanded, OnSpellcraftEnhancementMemberDisbanded);
		}

		private static void OnSpellcraftEnhancementMemberJoined(DOLEvent e, object sender, EventArgs args)
		{
			if (args is not MemberJoinedEventArgs joinedArgs || joinedArgs.Member is not GamePlayer joiner)
				return;

			if (sender is not Group group)
				return;

			foreach (GamePlayer member in new List<GamePlayer>(group.GetPlayersInTheGroup()))
			{
				if (member == joiner)
					continue;

				ShareSpellcraftEnhancementBuffs(joiner, member);
				ShareSpellcraftEnhancementBuffs(member, joiner);
				StartSpellcraftEnhancementRangeMonitor(member);
			}

			StartSpellcraftEnhancementRangeMonitor(joiner);
		}

		private static void OnSpellcraftEnhancementMemberDisbanded(DOLEvent e, object sender, EventArgs args)
		{
			if (args is not MemberDisbandedEventArgs disbandedArgs || disbandedArgs.Member is not GamePlayer leaver)
				return;

			foreach (GameLiving living in GetPets(leaver).Prepend(leaver))
				EndSpellcraftEnhancementEffects(living, handler => handler.Caster != leaver);

			if (sender is not Group group)
				return;

			foreach (GamePlayer member in new List<GamePlayer>(group.GetPlayersInTheGroup()))
			{
				if (member == leaver)
					continue;

				foreach (GameLiving living in GetPets(member).Prepend(member))
					EndSpellcraftEnhancementEffects(living, handler => handler.Caster == leaver);
			}
		}

		private static void ShareSpellcraftEnhancementBuffs(GamePlayer owner, GamePlayer target)
		{
			if (owner == null || target == null || IsPlayerInRvR(owner))
				return;

			SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
			if (spellLine == null)
				return;

			foreach (var bestSpell in GetBestEquippedSpellcraftEnhancementSpells(owner).Values)
			{
				Spell spell = bestSpell.Spell;
				spell.Duration = ushort.MaxValue * 1000;

				if (ScriptMgr.CreateSpellHandler(owner, spell, spellLine) is not SpellHandler spellHandler)
					continue;

				foreach (GameLiving living in GetPets(target).Prepend(target))
					TryApplySpellcraftEnhancementSpell(spellHandler, owner, living);
			}
		}

		private static void TryApplySpellcraftEnhancementSpell(SpellHandler spellHandler, GamePlayer owner, GameLiving target)
		{
			if (target == null || target.ObjectState != GameObject.eObjectState.Active || !target.IsAlive)
				return;

			if (IsPlayerInRvR(target as GamePlayer ?? ((target as GameNPC)?.Brain as IControlledBrain)?.GetPlayerOwner()))
				return;

			if (!owner.IsWithinRadius(target, SpellcraftEnhancementGroupRange))
				return;

			if (TryRefreshExistingSpellcraftEnhancement(target, spellHandler.Spell))
				return;

			if (HasActiveConflictingEffect(target, spellHandler))
				return;

			// The speed handler messages the target on rejection, so pre-check its conditions to avoid repeating them every monitor tick.
			if (spellHandler is SpellcraftSpeedEnhancementSpellHandler && target is GamePlayer targetPlayer &&
				(targetPlayer.InCombat || SpellcraftSpeedEnhancementSpellHandler.IsInRvRZone(targetPlayer) ||
				SpellcraftSpeedEnhancementSpellHandler.HasNearbyMonsterWithAggroOn(targetPlayer) ||
				SpellcraftSpeedEnhancementSpellHandler.HasActiveNonSpellcraftSpeedBuff(targetPlayer)))
				return;

			spellHandler.ApplyEffectOnTarget(target);
		}

		private static void EndSpellcraftEnhancementEffects(GameLiving living, Func<ISpellHandler, bool> filter)
		{
			if (living?.effectListComponent == null)
				return;

			foreach (ECSGameSpellEffect effect in living.effectListComponent.GetSpellEffects())
			{
				if (effect?.SpellHandler?.Spell == null || effect.SpellHandler.Spell.ID < SpellcraftEnhancementBaseSpellId)
					continue;

				if (!filter(effect.SpellHandler))
					continue;

				effect.End();
			}
		}

		private static void StartSpellcraftEnhancementRangeMonitor(GamePlayer player)
		{
			if (player == null || SpellcraftEnhancementRangeMonitors.ContainsKey(player))
				return;

			if (GetBestEquippedSpellcraftEnhancementSpells(player).Count == 0)
				return;

			ECSGameTimer timer = new(player, monitorTimer => SpellcraftEnhancementRangeMonitorCallback(player), SpellcraftEnhancementRangeMonitorInterval);

			if (!SpellcraftEnhancementRangeMonitors.TryAdd(player, timer))
				timer.Stop();
		}

		/// <summary>Stops the range monitor before a player object is released.</summary>
		internal static void StopSpellcraftEnhancementRangeMonitor(GamePlayer player)
		{
			if (player != null && SpellcraftEnhancementRangeMonitors.TryRemove(player, out ECSGameTimer timer))
				timer.Stop();
		}

		private static int SpellcraftEnhancementRangeMonitorCallback(GamePlayer owner)
		{
			Group group = owner.Group;

			if (owner.ObjectState != GameObject.eObjectState.Active)
			{
				SpellcraftEnhancementRangeMonitors.TryRemove(owner, out _);
				return 0;
			}

			if (IsPlayerInRvR(owner))
			{
				foreach (GamePlayer rvrMember in group == null ? new List<GamePlayer>() : new List<GamePlayer>(group.GetPlayersInTheGroup()))
				{
					if (rvrMember == owner)
						continue;

					foreach (GameLiving living in GetPets(rvrMember).Prepend(rvrMember))
						EndSpellcraftEnhancementEffects(living, handler => handler.Caster == owner);
				}

				return SpellcraftEnhancementRangeMonitorInterval;
			}

			SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Item_Effects);
			List<SpellHandler> spellHandlers = new();

			foreach (var bestSpell in GetBestEquippedSpellcraftEnhancementSpells(owner).Values)
			{
				Spell spell = bestSpell.Spell;
				spell.Duration = ushort.MaxValue * 1000;

				if (spellLine != null && ScriptMgr.CreateSpellHandler(owner, spell, spellLine) is SpellHandler spellHandler)
					spellHandlers.Add(spellHandler);
			}

			// Reconcile the owner too: the item spell may have been rejected while a
			// group speed song was active, leaving no disabled effect to resume.
			ReconcileSpellcraftEnhancementEffects(owner, owner, spellHandlers);
			foreach (GameLiving pet in GetPets(owner))
				ReconcileSpellcraftEnhancementEffects(owner, pet, spellHandlers);

			foreach (GamePlayer member in group == null ? new List<GamePlayer>() : new List<GamePlayer>(group.GetPlayersInTheGroup()))
			{
				if (member == owner)
					continue;

				foreach (GameLiving living in GetPets(member).Prepend(member))
				{
					if (!owner.IsWithinRadius(living, SpellcraftEnhancementGroupRange))
					{
						EndSpellcraftEnhancementEffects(living, handler => handler.Caster == owner);
						continue;
					}

					ReconcileSpellcraftEnhancementEffects(owner, living, spellHandlers);
				}
			}

			if (spellHandlers.Count == 0)
			{
				SpellcraftEnhancementRangeMonitors.TryRemove(owner, out _);
				return 0;
			}

			return SpellcraftEnhancementRangeMonitorInterval;
		}

		private static void ReconcileSpellcraftEnhancementEffects(GamePlayer owner, GameLiving target, List<SpellHandler> handlers)
		{
			// Equipment can change without the target being present at the unequip
			// event. Remove effects whose source no longer belongs to the active set.
			EndSpellcraftEnhancementEffects(target, handler =>
			{
				if (handler.Caster != owner)
					return false;
				foreach (SpellHandler current in handlers)
					if (current.Spell.ID == handler.Spell.ID)
						return false;
				return true;
			});

			foreach (SpellHandler handler in handlers)
				TryApplySpellcraftEnhancementSpell(handler, owner, target);
		}

		private static bool HasActiveConflictingEffect(GameLiving living, ISpellHandler spellHandler)
		{
			if (living?.effectListComponent == null)
				return false;

			foreach (ECSGameSpellEffect effect in living.effectListComponent.GetSpellEffects())
			{
				if (!effect.IsActive || effect.SpellHandler?.Spell == null || effect.SpellHandler.Spell.ID >= SpellcraftEnhancementBaseSpellId)
					continue;

				if (effect.SpellHandler.HasConflictingEffectWith(spellHandler) || spellHandler.HasConflictingEffectWith(effect.SpellHandler))
					return true;
			}

			return false;
		}

		#endregion

		public static int GetAppliedSpellcraftStatSlot(DbInventoryItem item)
		{
			if (item?.ItemData == null)
				return 0;

			var metadata = item.ItemData.GetMetadata();
			return metadata?.AdditionalData?.SpellcraftEnhancementStatSlot ?? 0;
		}

		public static bool TryGetSpellcraftEnhancementSpellSlot(DbInventoryItem item, out int slot)
		{
			slot = UnselectedSpellcraftEnhancementSpellSlot;

			if (item?.ItemData == null)
				return false;

			var metadata = item.ItemData.GetMetadata();
			int? storedSlot = metadata?.AdditionalData?.SpellcraftEnhancementSpellSlot;
			if (!storedSlot.HasValue || storedSlot.Value < 0)
				return false;

			slot = storedSlot.Value;
			return true;
		}

		public static void SetSpellcraftEnhancementTier(DbItemData itemData, int tier)
		{
			if (itemData == null)
				return;

			var metadata = itemData.GetMetadata() ?? new ItemMetadata();
			metadata.AdditionalData.SpellcraftEnhancementTier = tier;
			metadata.AdditionalData.SpellcraftEnhancementPassive = string.Empty;
			metadata.AdditionalData.SpellcraftEnhancementSpellSlot = null;
			metadata.AdditionalData.SpellcraftEnhancementStatSlot = 0;
			metadata.AdditionalData.SpellcraftEnhancementStatProperty = 0;
			metadata.AdditionalData.SpellcraftEnhancementStatValue = 0;
			itemData.SetMetadata(metadata);
			itemData.Dirty = true;
		}

		public static void SetSpellcraftEnhancementSpellSlot(DbItemData itemData, int slot)
		{
			if (itemData == null)
				return;

			var metadata = itemData.GetMetadata() ?? new ItemMetadata();
			SpellcraftEnhancementSpellSpec spec = GetSpellSpecsForTier(metadata.AdditionalData.SpellcraftEnhancementTier)
				.FirstOrDefault(spellSpec => spellSpec.Slot == slot);

			if (spec != null)
			{
				metadata.AdditionalData.SpellcraftEnhancementPassive = spec.PassiveKey;
				metadata.AdditionalData.SpellcraftEnhancementSpellSlot = null;
			}
			else
			{
				metadata.AdditionalData.SpellcraftEnhancementPassive = string.Empty;
				metadata.AdditionalData.SpellcraftEnhancementSpellSlot = slot;
			}

			itemData.SetMetadata(metadata);
			itemData.Dirty = true;
		}

		private static void SetSpellcraftEnhancementPassive(DbItemData itemData, SpellcraftEnhancementSpellSpec spec)
		{
			if (itemData == null || spec == null)
				return;

			var metadata = itemData.GetMetadata() ?? new ItemMetadata();
			metadata.AdditionalData.SpellcraftEnhancementPassive = spec.PassiveKey;
			metadata.AdditionalData.SpellcraftEnhancementSpellSlot = null;
			itemData.SetMetadata(metadata);
			itemData.Dirty = true;
		}

		public static void PinSpellcraftEnhancementSelection(ItemMetadata metadata, string sourceKey)
		{
			ItemMetadataAdditionalData additionalData = metadata?.AdditionalData;
			if (additionalData == null)
				return;

			if (!string.IsNullOrWhiteSpace(additionalData.SpellcraftEnhancementPassive))
				return;

			if (additionalData.SpellcraftEnhancementSpellSlot >= 0)
				return;

			int tier = additionalData.SpellcraftEnhancementTier;
			if (tier <= 0)
				return;

			SpellcraftEnhancementSpellSpec spec = GetSelectedSpellSpec(sourceKey, tier);
			if (spec == null)
				return;

			additionalData.SpellcraftEnhancementPassive = spec.PassiveKey;
			additionalData.SpellcraftEnhancementSpellSlot = null;
		}

		public static void PinSpellcraftEnhancementSelection(DbItemData itemData, string sourceKey)
		{
			if (itemData == null)
				return;

			ItemMetadata metadata = itemData.GetMetadata() ?? new ItemMetadata();
			PinSpellcraftEnhancementSelection(metadata, sourceKey);
			itemData.SetMetadata(metadata);
			itemData.Dirty = true;
		}

		public static void SetAppliedSpellcraftStat(DbItemData itemData, int slot, eProperty property, int value)
		{
			if (itemData == null)
				return;

			var metadata = itemData.GetMetadata() ?? new ItemMetadata();
			metadata.AdditionalData.SpellcraftEnhancementStatSlot = slot;
			metadata.AdditionalData.SpellcraftEnhancementStatProperty = (int)property;
			metadata.AdditionalData.SpellcraftEnhancementStatValue = value;
			itemData.SetMetadata(metadata);
			itemData.Dirty = true;
		}

		private static SpellcraftEnhancementSpellSpec GetSelectedSpellSpec(DbInventoryItem item, int tier)
		{
			IReadOnlyList<SpellcraftEnhancementSpellSpec> specs = GetSpellSpecsForTier(tier);
			if (specs.Count == 0)
				return null;

			if (TryGetSpellcraftEnhancementPassiveKey(item, out string storedPassiveKey))
			{
				for (int i = 0; i < specs.Count; i++)
					if (string.Equals(specs[i].PassiveKey, storedPassiveKey, StringComparison.OrdinalIgnoreCase))
						return specs[i];
			}

			if (TryGetSpellcraftEnhancementSpellSlot(item, out int storedSlot))
			{
				for (int i = 0; i < specs.Count; i++)
					if (specs[i].Slot == storedSlot)
						return specs[i];
			}

			return SelectSpellSpecForSource(specs, GetSpellcraftEnhancementSourceKey(item), tier);
		}

		private static bool TryGetSpellcraftEnhancementPassiveKey(DbInventoryItem item, out string passiveKey)
		{
			passiveKey = string.Empty;

			if (item?.ItemData == null)
				return false;

			var metadata = item.ItemData.GetMetadata();
			passiveKey = metadata?.AdditionalData?.SpellcraftEnhancementPassive ?? string.Empty;
			return !string.IsNullOrWhiteSpace(passiveKey);
		}

		private static SpellcraftEnhancementSpellSpec GetSelectedSpellSpec(string sourceKey, int tier)
		{
			IReadOnlyList<SpellcraftEnhancementSpellSpec> specs = GetSpellSpecsForTier(tier);
			if (specs.Count == 0)
				return null;

			return SelectSpellSpecForSource(specs, sourceKey, tier);
		}

		private static SpellcraftEnhancementSpellSpec SelectSpellSpecForSource(IReadOnlyList<SpellcraftEnhancementSpellSpec> specs, string sourceKey, int tier)
		{
			if (specs == null || specs.Count == 0)
				return null;

			if (string.IsNullOrWhiteSpace(sourceKey))
				return specs[0];

			unchecked
			{
				uint hash = 2166136261;
				string selectionKey = $"{sourceKey}:{tier}";
				for (int i = 0; i < selectionKey.Length; i++)
				{
					hash ^= selectionKey[i];
					hash *= 16777619;
				}

				return specs[(int)(hash % (uint)specs.Count)];
			}
		}

		public static string GetSpellcraftEnhancementSourceKey(DbInventoryItem item)
		{
			if (item == null)
				return string.Empty;

			string seed = item.ItemData?.GetMetadata()?.AdditionalData?.InfusionSeed;
			if (!string.IsNullOrEmpty(seed))
				return seed;

			return item.ItemData?.ObjectId
				?? item.ObjectId
				?? item.Id_nb
				?? item.Name
				?? string.Empty;
		}

		private static string GetSpellcraftEnhancementSpellName(SpellcraftEnhancementSpellSpec spec)
		{
			if (spec == null || string.IsNullOrEmpty(spec.Name))
				return string.Empty;

			const string prefix = "Spellcraft ";
			return spec.Name.StartsWith(prefix, StringComparison.Ordinal)
				? spec.Name.Substring(prefix.Length)
				: spec.Name;
		}

		private static string DescribeSpellcraftEnhancementSpell(SpellcraftEnhancementSpellSpec spec)
		{
			if (spec == null)
				return string.Empty;

			return spec.SpellType switch
			{
				eSpellType.DamageAdd => $"Adds {spec.Damage:0.0} matter damage to your melee attacks while equipped.",
				eSpellType.DamageShield => $"Returns {spec.Damage:0.0} matter damage to attackers while equipped.",
				eSpellType.HealthRegenBuff => $"Improves health regeneration by {(int)spec.Value} while equipped.",
				eSpellType.SpeedEnhancement => $"Grants {(int)spec.Value}% out-of-combat movement speed while equipped.",
				eSpellType.PowerRegenBuff => "Adds power regeneration while equipped.",
				eSpellType.EnduranceRegenBuff => "Adds endurance regeneration while equipped.",
				_ => "Grants a spellcraft enhancement while equipped.",
			};
		}


		// The specs depend only on the tier and are never changed (init-only): build each tier's once.
		private static readonly ConcurrentDictionary<int, IReadOnlyList<SpellcraftEnhancementSpellSpec>> SpellSpecsByTier = new();

		private static IReadOnlyList<SpellcraftEnhancementSpellSpec> GetSpellSpecsForTier(int tier) =>
			SpellSpecsByTier.GetOrAdd(tier, BuildSpellSpecsForTier);

		private static IReadOnlyList<SpellcraftEnhancementSpellSpec> BuildSpellSpecsForTier(int tier)
		{
			List<SpellcraftEnhancementSpellSpec> specs = new()
			{
				new SpellcraftEnhancementSpellSpec
				{
					Slot = 0,
					PassiveKey = "damage_add",
					SpellType = eSpellType.DamageAdd,
					Name = "Spellcraft Damage Add",
					Damage = tier switch { 1 => 0.5, 2 => 1.0, _ => 1.5 },
					DamageType = (int)eDamageType.Matter,
					ClientEffect = 11,
					Icon = 11,
				},
				new SpellcraftEnhancementSpellSpec
				{
					Slot = 1,
					PassiveKey = "damage_shield",
					SpellType = eSpellType.DamageShield,
					Name = "Spellcraft Damage Shield",
					Damage = tier switch { 1 => 0.5, 2 => 1.0, _ => 1.5 },
					DamageType = (int)eDamageType.Matter,
					ClientEffect = 51,
					Icon = 51,
				},
				new SpellcraftEnhancementSpellSpec
				{
					Slot = 2,
					PassiveKey = "health_regen",
					SpellType = eSpellType.HealthRegenBuff,
					Name = "Spellcraft Health Regeneration",
					Value = tier switch { 1 => 4, 2 => 6, _ => 8 },
					ClientEffect = 14273,
					Icon = 14273,
				},
				new SpellcraftEnhancementSpellSpec
				{
					Slot = 3,
					PassiveKey = "travelers_speed",
					SpellType = eSpellType.SpeedEnhancement,
					Name = "Spellcraft Traveler's Speed",
					Value = tier switch { 1 => 123, 2 => 134, _ => 145 },
					ClientEffect = 3608,
					Icon = 3608,
				},
			};

			if (tier >= 3)
			{
				specs.Add(new SpellcraftEnhancementSpellSpec
				{
					Slot = 4,
					PassiveKey = "power_regen",
					SpellType = eSpellType.PowerRegenBuff,
					Name = "Spellcraft Power Regeneration",
					Value = 1,
					ClientEffect = 4435,
					Icon = 4435,
				});

				specs.Add(new SpellcraftEnhancementSpellSpec
				{
					Slot = 5,
					PassiveKey = "endurance_regen",
					SpellType = eSpellType.EnduranceRegenBuff,
					Name = "Spellcraft Endurance Regeneration",
					Value = 1,
					ClientEffect = 3294,
					Icon = 3294,
				});
			}

			return specs;
		}

		private static DbSpell CreateSpellcraftEnhancementSpell(DbInventoryItem item, int tier, SpellcraftEnhancementSpellSpec spec)
		{
			return CreateSpellcraftEnhancementSpell(item.Id_nb ?? item.Name ?? string.Empty, item.Name, tier, spec);
		}

		private static DbSpell CreateSpellcraftEnhancementSpell(string sourceKey, string sourceName, int tier, SpellcraftEnhancementSpellSpec spec)
		{
			int spellId = SpellcraftEnhancementBaseSpellId + tier * 10 + spec.Slot;
			eSpellType spellType = spec.SpellType is eSpellType.SpeedEnhancement
				? eSpellType.SpellcraftSpeedEnhancement
				: spec.SpellType;

			return new DbSpell
			{
				SpellID = spellId,
				Name = $"{spec.Name} {sourceName}",
				Target = "Group",
				Type = spellType.ToString(),
				Damage = spec.Damage,
				DamageType = spec.DamageType,
				Value = spec.Value,
				Duration = ushort.MaxValue * 100,
                Frequency = spec.Frequency,
				Pulse = 0,
				PulsePower = 0,
				Range = 0,
				Radius = SpellcraftEnhancementGroupRange,
				Power = 0,
				CastTime = 0,
				RecastDelay = 0,
				InstrumentRequirement = 0,
				Concentration = 0,
				ClientEffect = spec.ClientEffect,
				Icon = spec.Icon,
				TooltipId = (ushort)(70000 + spec.Slot),
				MoveCast = true,
				Uninterruptible = true,
				Message1 = $"{sourceName} empowers you.",
				Message3 = $"{sourceName} no longer empowers you.",
				PackageID = $"SPELLCRAFT_ENHANCEMENT_{tier}",
			};
		}

		#region Classic craft functions
				public override void GainCraftingSkillPoints(GamePlayer player, Recipe recipe)
		{
			if (Util.Chance(CalculateChanceToGainPoint(player, recipe.Level)))
			{
				player.GainCraftingSkill(eCraftingSkill.SpellCrafting, 1);
				
				// Check for extra craft points spell and grant bonus
				CheckForExtraCraftPointsSpell(player, eCraftingSkill.SpellCrafting);

				if (player.GetCraftingSkillValue(eCraftingSkill.GemCutting) < subSkillCap)
					player.GainCraftingSkill(eCraftingSkill.GemCutting, 1);

				player.Out.SendUpdateCraftingSkills();
			}
		}

		#endregion


		public override bool IsEnhancement(GamePlayer player, DbInventoryItem item)
		{
            for (int i = 0; i < player.TradeWindow.ItemsCount; i++)
            {
                DbInventoryItem currentItem = (DbInventoryItem)player.TradeWindow.TradeItems[i];

                if (currentItem.Object_Type == (int)eObjectType.SpellcraftGem)
                {
					return false;
                }
            }
			return true;
        }

        public override bool HasItemCraftSkillCheck
        {
            get
            {
                // SpellCrafting can enhance any item as secondary enhancement
                return false;
            }
        }
		#region Requirement check

		/// <summary>
		/// This function is called when player accept the combine
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		public override bool IsAllowedToCombine(GamePlayer player, DbInventoryItem item)
		{
			// If the item has gained levels from enhancement, no spellcrafting allowed.
            if (item.ItemData?.ItemLevelPreEnhancement > 0 && item.ItemData?.ItemLevelPreEnhancement < item.Level)
            {
                player.Out.SendMessage("You cannot spellcraft an item that has gained levels from Enhancement.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

			if (!base.IsAllowedToCombine(player, item)) 
                return false;

			if (((DbInventoryItem)player.TradeWindow.TradeItems[0]).Model == 525) // first ingredient to combine is Dust => echantement
			{
				if (item.Level < 15)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
						"SpellCrafting.IsAllowedToCombine.NoEnchanted"), eChatType.CT_System, 
						eChatLoc.CL_SystemWindow);

					return false;
				}

				lock (player.TradeWindow.Lock)
				{
					foreach (DbInventoryItem materialToCombine in player.TradeWindow.TradeItems)
					{
						if (materialToCombine.Model != 525)
						{
							player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
								"SpellCrafting.IsAllowedToCombine.FalseMaterial", 
								materialToCombine.Name), 
								eChatType.CT_System, eChatLoc.CL_SystemWindow);

							return false;
						}
					}
				}
			}
			else
			{
				Span<int> bonusToApply = stackalloc int[8];
				int bonusCount = 0;
		
				if (item.Bonus1Type != 0)
				{
					bonusToApply[bonusCount++] = item.Bonus1Type;
					if (item.Bonus2Type != 0)
					{
						bonusToApply[bonusCount++] = item.Bonus2Type;
						if (item.Bonus3Type != 0)
						{
							bonusToApply[bonusCount++] = item.Bonus3Type;
							if (item.Bonus4Type != 0)
							{
								player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.IsAllowedToCombine.AlreadyImbued", item.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
								return false;
							}
						}
					}
				}

				lock (player.TradeWindow.Lock)
				{
					for (int i = 0; i < player.TradeWindow.ItemsCount; i++)
					{
						DbInventoryItem currentItem = (DbInventoryItem)player.TradeWindow.TradeItems[i];

						if ((eObjectType) currentItem.Object_Type is not eObjectType.SpellcraftGem)
						{
							player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.IsAllowedToCombine.FalseItem"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return false;
						}

						if (SkillBase.CheckPropertyType((eProperty) currentItem.Bonus1Type, ePropertyType.Focus) &&
							(eObjectType) item.Object_Type is not eObjectType.Staff)
						{
							player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.IsAllowedToCombine.NotStaff"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return false;
						}

						if (bonusToApply.Contains(currentItem.Bonus1Type))
						{
							player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.IsAllowedToCombine.NoSameBonus"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return false;
						}

						if (bonusCount >= 4)
						{
							player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.IsAllowedToCombine.DifferentTypes", item.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
							return false;
						}

						bonusToApply[bonusCount++] = currentItem.Bonus1Type;
					}
				}

				int bonusLevel = GetTotalImbuePoints(player, item);
				if (bonusLevel > player.GetCraftingSkillValue(eCraftingSkill.SpellCrafting) / 20)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.IsAllowedToCombine.NotEnoughSkill"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return false;
				}

				if (bonusLevel - GetItemMaxImbuePoints(item) > 6)
				{
					player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.IsAllowedToCombine.NoMoreLevels", item.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return false;
				}
			}

			return true;
		}

		#endregion

		#region Apply magical effect

		/// <summary>
		/// Apply all needed magical bonus to the item
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		/// <returns></returns>
		protected override void ApplyMagicalEffect(GamePlayer player, DbInventoryItem item)
		{
			if (item == null) return; // be sure at least one item in each side

			if (player.TradeWindow.TradeItems.Count > 0 && ((DbInventoryItem)player.TradeWindow.TradeItems[0]).Model == 525) // Echant item
			{
				ApplyMagicalDusts(player, item);
			}
			else if (player.TradeWindow.TradeItems.Count > 0 && ((DbInventoryItem)player.TradeWindow.TradeItems[0]).Object_Type == (int)eObjectType.SpellcraftGem) // Spellcraft item
			{
				//make sure to keep this, or you'll be able to add SC gems to non crafted items :c
                if (!item.IsCrafted)
                {
                    player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AdvancedCraftingSkill.IsAllowedToCombine.CraftedItems"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                ApplySpellcraftGems(player, item);
			} else
            {

               
            }
			/*
			if (item.Template is DbItemUnique)
			{
				GameInventoryObjectExtensions.SaveItem(item);
				GameServer.Database.SaveObject(item.Template as DbItemUnique);
			}
			else
			{
				ChatUtil.SendErrorMessage(player, "Spellcrafting error: Item was not an ItemUnique, crafting changes not saved to DB!");
				log.ErrorFormat("Spellcrafting error: Item {0} was not an ItemUnique for player {1}, crafting changes not saved to DB!", item.Id_nb, player.Name);
			}*/
		}

		/// <summary>
		/// Apply all magical dust
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		/// <returns></returns>
		private void ApplyMagicalDusts(GamePlayer player, DbInventoryItem item)
		{
			int spellCrafterLevel = player.GetCraftingSkillValue(eCraftingSkill.SpellCrafting);

			int bonusCap;
			if (spellCrafterLevel < 300 || item.Level < 15) bonusCap = 0;
			else if (spellCrafterLevel < 400 || item.Level < 20) bonusCap = 5;
			else if (spellCrafterLevel < 500 || item.Level < 25) bonusCap = 10;
			else if (spellCrafterLevel < 600 || item.Level < 30) bonusCap = 15;
			else if (spellCrafterLevel < 700 || item.Level < 35) bonusCap = 20;
			else if (spellCrafterLevel < 800 || item.Level < 40) bonusCap = 25;
			else if (spellCrafterLevel < 900 || item.Level < 45) bonusCap = 30;
			else bonusCap = 35;

			player.Inventory.BeginChanges();

			try
			{
				int bonusMod = item.Bonus;
				lock (player.TradeWindow.Lock)
				{
					foreach (DbInventoryItem gemme in player.TradeWindow.TradeItems.ToList())
					{
						if (gemme.Model != 525)
							continue;

						switch (gemme.Name)
						{
							case "coppery imbued dust": bonusMod += 2; break;
							case "coppery enchanted dust": bonusMod += 4; break;
							case "coppery glowing dust": bonusMod += 6; break;
							case "coppery ensorcelled dust": bonusMod += 8; break;

							case "silvery imbued dust": bonusMod += 10; break;
							case "silvery enchanted dust": bonusMod += 12; break;
							case "silvery glowing dust": bonusMod += 14; break;
							case "silvery ensorcelled dust": bonusMod += 16; break;

							case "golden imbued dust": bonusMod += 18; break;
							case "golden enchanted dust": bonusMod += 20; break;
							case "golden glowing dust": bonusMod += 22; break;
							case "golden ensorcelled dust": bonusMod += 24; break;

							case "mithril imbued dust": bonusMod += 26; break;
							case "mithril enchanted dust": bonusMod += 28; break;
							case "mithril glowing dust": bonusMod += 30; break;
							case "mithril ensorcelled dust": bonusMod += 32; break;

							case "platinum imbued dust": bonusMod += 34; break;
							case "platinum enchanted dust": bonusMod += 36; break;
							case "platinum glowing dust": bonusMod += 38; break;
							case "platinum ensorcelled dust": bonusMod += 40; break;

						}
						player.Inventory.RemoveCountFromStack(gemme, 1);
						InventoryLogging.LogInventoryAction(player, "(craft)", eInventoryActionType.Craft, gemme.Template);
					}
				}

				if (item.Template is DbItemUnique)
				{
					item.Bonus = Math.Min(bonusMod, bonusCap);
					MarkCombinedItemChanged(player, item);
				}
			}
			finally
			{
				player.Inventory.CommitChanges();
			}
		}

		/// <summary>
		/// Apply all spellcraft gems bonus
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		/// <returns></returns>
		private void ApplySpellcraftGems(GamePlayer player, DbInventoryItem item)
		{
			int maxBonusLevel = GetItemMaxImbuePoints(item);
			int bonusLevel = GetTotalImbuePoints(player, item);

			int sucessChances = 100;
			if (bonusLevel > maxBonusLevel) sucessChances = CalculateChanceToOverchargeItem(player, item, maxBonusLevel, bonusLevel);
			int destroyChance = 100 - CalculateChanceToPreserveItem(player, item, maxBonusLevel, bonusLevel);


			GamePlayer tradePartner = player.TradeWindow.Partner;

			if (Util.Chance(sucessChances))
			{
				lock (player.TradeWindow.Lock)
				{
					player.Inventory.BeginChanges();
					foreach (DbInventoryItem gem in player.TradeWindow.TradeItems.ToList())
					{
						if (gem.Object_Type != (int)eObjectType.SpellcraftGem)
							continue;

						if (item.Bonus1Type == 0)
						{
							item.Bonus1Type = gem.Bonus1Type;
							item.Bonus1 = gem.Bonus1;
						}
						else if (item.Bonus2Type == 0)
						{
							item.Bonus2Type = gem.Bonus1Type;
							item.Bonus2 = gem.Bonus1;
						}
						else if (item.Bonus3Type == 0)
						{
							item.Bonus3Type = gem.Bonus1Type;
							item.Bonus3 = gem.Bonus1;
						}
						else if (item.Bonus4Type == 0)
						{
							item.Bonus4Type = gem.Bonus1Type;
							item.Bonus4 = gem.Bonus1;
						}
						player.Inventory.RemoveCountFromStack(gem, 1);
						InventoryLogging.LogInventoryAction(player, "(craft)", eInventoryActionType.Craft, gem.Template);
					}

					// The gems flush themselves, but the imbued item's bonuses were written straight onto it.
					MarkCombinedItemChanged(player, item);
					player.Inventory.CommitChanges();
				}

				if (tradePartner != null)
				{
					tradePartner.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.ImbuedItem", player.Name), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				}
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.ImbuedItem", player.Name), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}
			else if (Util.Chance(destroyChance))
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.PowerExplodes"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);

				lock (player.TradeWindow.Lock)
				{
					player.Inventory.BeginChanges();
                    // Luhz Crafting Update:
                    // The base item is no longer lost when spellcrafting explodes - only gems are destroyed.
                    foreach (DbInventoryItem gem in player.TradeWindow.TradeItems.ToList())
                    {
                        if (gem.Object_Type == (int)eObjectType.SpellcraftGem)
						{
                            player.Inventory.RemoveCountFromStack(gem, 1);
							InventoryLogging.LogInventoryAction(player, "(craft)", eInventoryActionType.Craft, gem.Template);
						}
                    }
                    player.Inventory.CommitChanges();
				}

				player.Emote(eEmote.SpellGoBoom);
				player.Health = 0;
				player.Die(player); // On official you take damages
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.Failed"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);

				if (tradePartner != null)
				{
					if (Util.Chance(40))
					{
						tradePartner.Emote(eEmote.SpellGoBoom);
						tradePartner.Health = 0;
						tradePartner.Die(player);
					}
					tradePartner.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.Failed"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				}
			}
			else
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.Failed"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				if (tradePartner != null)
				{
					tradePartner.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ApplySpellcraftGems.Failed"), eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				}
			}
		}

		#endregion

		# region Show informations to player

		public virtual void ShowSpellCraftingInfo(GamePlayer player, DbInventoryItem item)
		{
			// 525 == dust.
			if ((player.TradeWindow.TradeItems[0] as DbInventoryItem).Model == 525)
				return;

			// [BT] Stuff.
            List<DbInventoryItem> tradeItems = new List<DbInventoryItem>();
            foreach (DbInventoryItem tradeItem in player.TradeWindow.TradeItems.ToList())
            {
				if (tradeItem.Object_Type != (int)eObjectType.SpellcraftGem)
					return;
            }

            ArrayList spellCraftingInfo = new ArrayList(10);

			int totalItemCharges = GetItemMaxImbuePoints(item);
			int totalGemCharges = GetTotalImbuePoints(player, item);
			spellCraftingInfo.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfo.TotalImbue", item.Name, totalItemCharges));
			spellCraftingInfo.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfo.CurrentBonus", item.Name));

			if (item.Bonus1Type != 0)
			{
				spellCraftingInfo.Add($"* {SkillBase.GetPropertyName((eProperty) item.Bonus1Type)}: {item.Bonus1} {(item.Bonus1Type is >= (int) eProperty.Resist_First and <= (int) eProperty.Resist_Last ? "%" : " pts")}");

				if (item.Bonus2Type != 0)
				{
					spellCraftingInfo.Add($"* {SkillBase.GetPropertyName((eProperty) item.Bonus2Type)}: {item.Bonus2} {(item.Bonus2Type is >= (int) eProperty.Resist_First and <= (int) eProperty.Resist_Last ? "%" : "pts")}");

					if (item.Bonus3Type != 0)
					{
						spellCraftingInfo.Add($"* {SkillBase.GetPropertyName((eProperty) item.Bonus3Type)}: {item.Bonus3} {(item.Bonus3Type is >= (int) eProperty.Resist_First and <= (int) eProperty.Resist_Last ? "%" : "pts")}");

						if (item.Bonus4Type != 0)
							spellCraftingInfo.Add($"* {SkillBase.GetPropertyName((eProperty) item.Bonus4Type)}: {item.Bonus4} {(item.Bonus4Type is >= (int) eProperty.Resist_First and <= (int) eProperty.Resist_Last ? "%" : "pts")}");
					}
				}
			}

			spellCraftingInfo.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfo.GemBonuses"));

			lock (player.TradeWindow.Lock)
			{
				for (int i = 0; i < player.TradeWindow.ItemsCount; i++)
				{
					DbInventoryItem currentGem = player.TradeWindow.TradeItems[i] as DbInventoryItem;
					spellCraftingInfo.Add($"* {currentGem.Name} - {SkillBase.GetPropertyName((eProperty) currentGem.Bonus1Type)}: ({GetGemImbuePoints(currentGem.Bonus1Type, currentGem.Bonus1)}) {currentGem.Bonus1} {(currentGem.Bonus1Type >= (int) eProperty.Resist_First && currentGem.Bonus1Type <= (int) eProperty.Resist_Last ? "%" : "pts")}");
				}
			}

			spellCraftingInfo.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfo.ImbueCapacity", totalGemCharges, totalItemCharges));

			if (totalGemCharges > totalItemCharges)
			{
				int maxBonusLevel = GetItemMaxImbuePoints(item);
				int bonusLevel = GetTotalImbuePoints(player, item);
				spellCraftingInfo.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfo.Penalty", GetOverchargePenality(totalItemCharges, totalGemCharges)));
				spellCraftingInfo.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfo.Success", CalculateChanceToOverchargeItem(player, item, maxBonusLevel, bonusLevel)));
				spellCraftingInfo.Add($"max bonus level: {maxBonusLevel}, BonusLevel: {bonusLevel}, item quality: {item.Quality}%, total imbue points: {totalGemCharges}, max item imbue points: {totalItemCharges} ");


			}


            GamePlayer partner = player.TradeWindow.Partner;

			foreach (string line in spellCraftingInfo)
			{
				player.Out.SendMessage(line, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				partner?.Out.SendMessage(line, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}

			if (totalGemCharges > totalItemCharges)
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "SpellCrafting.ShowSpellCraftingInfos.Modified"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		# endregion

		#region Calcul functions

		/// <summary>
        /// Get the sucess chance to overcharge the item
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		/// <param name="maxBonusLevel"></param>
		/// <param name="bonusLevel"></param>
		/// <returns></returns>
		protected int CalculateChanceToOverchargeItem(GamePlayer player, DbInventoryItem item, int maxBonusLevel, int bonusLevel)
		{
            // Luhz Crafting Update:
            // Overcharge success rate is now dependent only on item quality, points overcharged, and spellcrafter skill.
            // This formula is taken from Kort's Spellcrafting Calculator, which appears to be correct (for 1.87). Much Thanks!
            if(bonusLevel - maxBonusLevel > 5) return 0;
            if(bonusLevel - maxBonusLevel < 0) return 100;

            try {
            int success = 34 + ItemQualOCModifiers[item.Quality - 94];
            success -= OCStartPercentages[bonusLevel-maxBonusLevel];
            int skillbonus = (player.GetCraftingSkillValue(eCraftingSkill.SpellCrafting) / 10);
            if (skillbonus > 100) 
                skillbonus = 100;
            success += skillbonus;
            int fudgefactor = (int)(100.0 * ((skillbonus / 100.0 - 1.0) * (OCStartPercentages[bonusLevel-maxBonusLevel] / 200.0)));
            success += fudgefactor;
            if (success > 100)
                success = 100;
            return success;
            }
            catch(Exception)
            {
                // Array access exception: someone is trying to imbue 100 < item.Quality < 94
                // Probably a GM or someone testing; I suppose we should just let them.
                return 100;
            }

            
		}

		/// <summary>
		/// Get the maximum bonus level the item can hold
		/// </summary>
		/// <param name="item"></param>
		/// <returns></returns>
		protected int GetItemMaxImbuePoints(DbInventoryItem item)
		{
			//if (item.Level > 51) return 32;
			if (item.Level < 1) return 0;
            // Luhz Crafting Update:
            // All items have MP level imbue points
            //return itemMaxBonusLevel[item.Level - 1, 100 - 94];
            
            if (item.Quality == 100)
	            return (int)Math.Round(0.625 * item.Level);
            if (item.Quality == 99)
	            return (int)Math.Round(0.55 * item.Level);
            if (item.Quality == 98)
	            return (int)Math.Round(0.475 * item.Level);
            if (item.Quality == 97)
	            return (int)Math.Round(0.42 * item.Level);
            if (item.Quality == 96)
	            return (int)Math.Round(0.353 * item.Level);
            if (item.Quality == 95)
	            return (int)Math.Round(0.295 * item.Level);
            
            return (int)Math.Round(0.2 * item.Level);
            
		}

		/// <summary>
		/// Get gems bonus level
		/// </summary>
		/// <param name="player">player spellcrafting</param>
		/// <param name="item">item to calculate imbues for</param>
		/// <returns></returns>
		protected int GetTotalImbuePoints(GamePlayer player, DbInventoryItem item)
		{
			int totalGemBonus = 0;
			int biggerGemCharge = 0;

			if (item.Bonus1Type != 0)
			{
				int currentBonusImbuePoint = GetGemImbuePoints(item.Bonus1Type, item.Bonus1);
				totalGemBonus += currentBonusImbuePoint;
				if (currentBonusImbuePoint > biggerGemCharge) biggerGemCharge = currentBonusImbuePoint;

				if (item.Bonus2Type != 0)
				{
					currentBonusImbuePoint = GetGemImbuePoints(item.Bonus2Type, item.Bonus2);
					totalGemBonus += currentBonusImbuePoint;
					if (currentBonusImbuePoint > biggerGemCharge) biggerGemCharge = currentBonusImbuePoint;

					if (item.Bonus3Type != 0)
					{
						currentBonusImbuePoint = GetGemImbuePoints(item.Bonus3Type, item.Bonus3);
						totalGemBonus += currentBonusImbuePoint;
						if (currentBonusImbuePoint > biggerGemCharge) biggerGemCharge = currentBonusImbuePoint;
					}
				}
			}

			lock (player.TradeWindow.Lock)
			{
				for (int i = 0; i < player.TradeWindow.TradeItems.Count; i++)
				{
					DbInventoryItem currentGem = (DbInventoryItem)player.TradeWindow.TradeItems[i];
					int currentGemCharge = GetGemImbuePoints(currentGem.Bonus1Type, currentGem.Bonus1);
					if (currentGemCharge > biggerGemCharge) biggerGemCharge = currentGemCharge;

					totalGemBonus += currentGemCharge;
				}
			}
			totalGemBonus += biggerGemCharge;
			totalGemBonus /= 2;

			return (int)Math.Floor((double)totalGemBonus);
		}

		/// <summary>
		/// Get how much the gem use like bonus point
		/// </summary>
		/// <param name="bonusType"></param>
		/// <param name="bonusValue"></param>
		/// <returns></returns>
		protected int GetGemImbuePoints(int bonusType, int bonusValue)
		{
			int gemBonus;
			if (bonusType <= (int)eProperty.Stat_Last) gemBonus = (int)(((bonusValue - 1) * 2 / 3) + 1); //stat
			else if (bonusType == (int)eProperty.MaxMana) gemBonus = (int)((bonusValue * 2) - 2); //mana
			else if (bonusType == (int)eProperty.MaxHealth) gemBonus = (int)(bonusValue / 4); //HP
			else if (bonusType <= (int)eProperty.Resist_Last) gemBonus = (int)((bonusValue * 2) - 2);//resist
			else if (bonusType <= (int)eProperty.Skill_Last) gemBonus = (int)((bonusValue - 1) * 5);//skill
			else gemBonus = 1;// focus
			if (gemBonus < 1) gemBonus = 1;

			return gemBonus;
		}

		/// <summary>
		/// Get the % overcharge penality
		/// </summary>
		/// <param name="maxBonusLevel"></param>
		/// <param name="bonusLevel"></param>
		/// <returns></returns>
		protected int GetOverchargePenality(int maxBonusLevel, int bonusLevel)
		{
			int diff = bonusLevel - maxBonusLevel;
			if (diff == 1) return -10;
			else if (diff == 2) return -20;
			else if (diff == 3) return -30;
			else if (diff == 4) return -50;
			else return -70;
		}

		/// <summary>
        /// Get the chance to preserve item while overcharging
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		/// <param name="maxBonusLevel"></param>
		/// <param name="bonusLevel"></param>
		/// <returns></returns>
		protected int CalculateChanceToPreserveItem(GamePlayer player, DbInventoryItem item, int maxBonusLevel, int bonusLevel)
		{
			int baseChance = 0;

			double gemModifier = 0;
			lock (player.TradeWindow.Lock)
			{
				foreach (DbInventoryItem gem in player.TradeWindow.TradeItems)
					gemModifier += (gem.Quality - 92) * 1.8;
			}

			gemModifier = gemModifier * item.Quality / 100;

			int intSkill = player.GetCraftingSkillValue(eCraftingSkill.SpellCrafting);
			int intSkillMod;
			if (intSkill < 50) { intSkillMod = -50; }
			else if (intSkill < 100) { intSkillMod = -45; }
			else if (intSkill < 150) { intSkillMod = -40; }
			else if (intSkill < 200) { intSkillMod = -35; }
			else if (intSkill < 250) { intSkillMod = -30; }
			else if (intSkill < 300) { intSkillMod = -25; }
			else if (intSkill < 350) { intSkillMod = -20; }
			else if (intSkill < 400) { intSkillMod = -15; }
			else if (intSkill < 450) { intSkillMod = -10; }
			else if (intSkill < 500) { intSkillMod = -5; }
			else if (intSkill < 550) { intSkillMod = 0; }
			else if (intSkill < 600) { intSkillMod = 5; }
			else if (intSkill < 650) { intSkillMod = 10; }
			else if (intSkill < 700) { intSkillMod = 15; }
			else if (intSkill < 750) { intSkillMod = 20; }
			else if (intSkill < 800) { intSkillMod = 25; }
			else if (intSkill < 850) { intSkillMod = 30; }
			else if (intSkill < 900) { intSkillMod = 35; }
			else if (intSkill < 950) { intSkillMod = 40; }
			else if (intSkill < 1000) { intSkillMod = 45; }
			else { intSkillMod = 50; }

			int finalChances = (int)(intSkillMod + gemModifier + baseChance);
			if (finalChances > 100) finalChances = 100;
			else if (finalChances < 0) finalChances = 0;

			return finalChances;
		}

		#endregion

 
		public override EnhancementPreviewResponse PreviewEnhancement(BTPlayer player, GameInventoryItem weapon, bool inclBars, bool silent = false, BTPlayer targetPlayer = null, bool allowDarknessFallsSeals = true)
        {
			EnhancementPreviewResponse response = base.PreviewEnhancement(player, weapon, inclBars, silent, targetPlayer, allowDarknessFallsSeals);
			if (!string.IsNullOrEmpty(response.Error) && response.Preview == null) return response;
			if (response.Preview != null)
			{
				// The stat adapts to the wearer, so the preview gives its size rather than naming one.
				int itemLevel = weapon.ItemData?.ItemLevelPreEnhancement > 0 ? weapon.ItemData.ItemLevelPreEnhancement : weapon.Level;
				response.Preview.statToAdd = "weakest main stat";
				response.Preview.statToAddValue = SpellcraftAdaptiveStat.GetFullValue(itemLevel);

				SpellcraftEnhancementSpellSpec selectedSpell = GetSelectedSpellSpec(weapon, GetInfusionTier(weapon));
				if (selectedSpell != null)
				{
					response.Preview.spellcraftSpellName = GetSpellcraftEnhancementSpellName(selectedSpell);
					response.Preview.spellcraftSpellDescription = DescribeSpellcraftEnhancementSpell(selectedSpell);
					response.Preview.spellcraftSpellIcon = selectedSpell.Icon;
				}

            }

            return response;
		}


        public static (eProperty property, string propertyName, int value) GetLackingStatForPlayer(BTPlayer player, DbInventoryItem item)
		{
			return GetLackingStatForPlayer(player, new GameInventoryItem(item));
		}

        public static (eProperty property, string propertyName, int value) GetLackingStatForPlayer(BTPlayer player, GameInventoryItem item)
        {
			// We're preventing an item from getting the same property it already has.
            var previousItemProperties = QualityAssessmentService.GetItemProperties(item, true);

            eProperty propertyToAdd = eProperty.Undefined;

			// maybe there is util from spellcrafting before the item was enhanced
            double itemCurrentUtility = item.GetTotalUtility();

			// take whatever is smaller, the cap util for enhanced items, or the items level x the util property
			// then minus the current util from that to determine what our max util is.
			double utilOfNewStat = Math.Min(item.Level * Properties.UTIL_ITEM_LEVEL_FACTOR, Properties.MAX_UTIL_AFTER_ENHANCEMENT) - itemCurrentUtility;

			// Don't always give max util, instead give a range, like 50-100% of the max.
            utilOfNewStat *= (double)Util.Random(Properties.MIN_MULTIPLIER_OF_REMAINING_UTIL, 100) / 100.0; 

            int addedStatValue = 0;

            if (Util.Chance(Properties.PERCENT_CHANCE_FOR_REGULAR_STAT))
            {
                List<eProperty> playerMainProperties =
                [
                    player.CharacterClass.PrimaryStat.StatToProperty(),
                    player.CharacterClass.SecondaryStat.StatToProperty(),
                    player.CharacterClass.TertiaryStat.StatToProperty(),
                    player.CharacterClass.ManaStat.StatToProperty()
                ];

                if (!playerMainProperties.Contains(eProperty.Constitution))
                {
                    playerMainProperties.Add(eProperty.Constitution);
                }

                // shuffle the main stats, then find one that the item doesn't already have and that the player is not capped on.
                playerMainProperties.Shuffle();
                int maxStatForLevel = (int)((double)item.Level * 1.5d); // 50 x 1.5 = 75

                propertyToAdd = playerMainProperties.FirstOrDefault(a => player.ItemBonus[a] < maxStatForLevel && !previousItemProperties.Contains(a) && IsPropertyAppropriateForItem(a, (eObjectType)item.Object_Type, item.Item_Type));
                if (propertyToAdd != eProperty.Undefined)
                    addedStatValue = (int)(utilOfNewStat / 0.6667d); // the util of stats is this value, so if there was 6.66 util available, you'd get +10 stat
            }

			// Either the random above didn't pick a stat, or they were capped on all their stats already
            if (propertyToAdd == eProperty.Undefined)
            {
                List<eProperty> validStatsToPick = new List<eProperty>
                {
                    eProperty.MaxHealth,
                    eProperty.Resist_Body,
                    eProperty.Resist_Cold,
                    eProperty.Resist_Crush,
                    eProperty.Resist_Energy,
                    eProperty.Resist_Heat,
                    eProperty.Resist_Matter,
                    eProperty.Resist_Slash,
                    eProperty.Resist_Spirit,
                    eProperty.Resist_Thrust,
                };

				// add any valid skills given their class
                for (int skill = (int)eProperty.Skill_First; skill <= (int)eProperty.Skill_Last; skill++)
                {
                    if (skill >= (int)eProperty.Skill_Dementia)
                        continue;

                    eProperty prop = (eProperty)skill;
                    if (prop.SkillIsValidForMagical((eCharacterClass)player.CharacterClass.ID))
                        validStatsToPick.Add((eProperty)skill);
                }

				// shuffle the valid stats
                validStatsToPick = validStatsToPick.OrderBy(a => System.Guid.NewGuid().ToString()).ToList();

				int maxResistForLevel = (int)((double)player.Level / 2 + 1); // 50 / 2 + 1 = 26
                int maxHealthForLevel = (int)((double)player.Level * 4); // 50 x 4 = 200
				int maxSkillForLevel = (int)((double)player.Level / 5 + 1); // 50 / 5 + 1 = 11
                int resistStatValue = (int)(utilOfNewStat / 2); // 3 resist is 6 util
                int healthStatValue= (int)(utilOfNewStat / 0.25); // 20 hp is 5 util
                int skillStatValue = (int)(utilOfNewStat / 5); // each rank of a skill is 5 util
                
                foreach (var valid in validStatsToPick)
                {
                    if (previousItemProperties.Contains(valid) || IsPropertyAppropriateForItem(valid, (eObjectType)item.Object_Type, item.Item_Type) == false)
                        continue;

                    int maxForLevel = 0;
                    if (valid is >= eProperty.Resist_First and <= eProperty.Resist_Last)
                    {
                        maxForLevel = maxResistForLevel;
                        addedStatValue = resistStatValue;
                    }
                    else if (valid == eProperty.MaxHealth)
                    {
                        maxForLevel = maxHealthForLevel;
                        addedStatValue = healthStatValue;
                    }
                    else if (valid is >= eProperty.Skill_First and <= eProperty.Skill_Last)
                    {
                        maxForLevel = maxSkillForLevel;
                        addedStatValue = skillStatValue;
                    }

                    if (player.ItemBonus[valid] < maxForLevel)
                    {
                        propertyToAdd = valid;
                        player.Debug($"Set stat to random property ({propertyToAdd} as its below {maxForLevel}, addedStatValue: {addedStatValue}");
                        break;
                    }
                }
            }

            if (addedStatValue <= 0) 
                addedStatValue = 1;

			return (propertyToAdd, SkillBase.GetPropertyName(propertyToAdd), addedStatValue);
        }

        // This function assumes that the property is already appropriate for the class using it.
        // That means we don't bother to check whether instruments is on a bow because any bow user can use instruments.
        public static bool IsPropertyAppropriateForItem(eProperty property, eObjectType objType, int itemType)
        {
            /*
			 * Goal: prevent adding a stat that is not appropriate for the item type.
			 * Example: Melee weapon skills on instruments or ranged weapons
             * Bow skills on melee weapons
			 * CON or HP on any weapons - technically okay but makes you lose hp when you alternate between them which sucks.
			 */

            // resists are always valid
            if (property is >= eProperty.Resist_First and <= eProperty.Resist_Last)
                return true;

			bool isWeapon = objType is >= eObjectType._FirstWeapon and <= eObjectType._LastWeapon;
			bool isInstrument = objType == eObjectType.Instrument;
			bool isShield = objType == eObjectType.Shield;

            // No hp or con on weapons, instruments, or shields
            if ((isWeapon || isInstrument || isShield) && (property == eProperty.Constitution || property == eProperty.MaxHealth))
				return false;

			bool isTwoHandedWeapon = objType == eObjectType.TwoHandedWeapon || objType == eObjectType.Longbow || objType == eObjectType.RecurveBow || objType == eObjectType.CompositeBow || objType == eObjectType.Crossbow
                || objType == eObjectType.PolearmWeapon || objType == eObjectType.CelticSpear || objType == eObjectType.LargeWeapons || objType == eObjectType.Spear || objType == eObjectType.Staff 
                || itemType == (int)eInventorySlot.TwoHandWeapon;
            bool isRangedWeapon = objType == eObjectType.Longbow || objType == eObjectType.RecurveBow || objType == eObjectType.CompositeBow || objType == eObjectType.Crossbow || objType == eObjectType.Fired;

            switch (property)
            {
				case eProperty.Skill_Long_bows:
                    if (isWeapon && objType != eObjectType.Longbow)
                        return false;
                    break;
                case eProperty.Skill_RecurveBow:
                    if (isWeapon && objType != eObjectType.RecurveBow)
                        return false;
                    break;
                case eProperty.Skill_Composite:
                    if (isWeapon && objType != eObjectType.CompositeBow)
                        return false;
                    break;
                case eProperty.Skill_Cross_Bows:
                    if (isWeapon && objType != eObjectType.Crossbow)
                        return false;
                    break;
				case eProperty.Skill_Shields:
                    if (isTwoHandedWeapon || isRangedWeapon)
                        return false;
                    break;
				case eProperty.Skill_Celtic_Spear:
					if (isWeapon && objType != eObjectType.CelticSpear)
						return false;
					break;
                case eProperty.Skill_Large_Weapon:
                    if (isWeapon && objType != eObjectType.LargeWeapons)
                        return false;
                    break;
                case eProperty.Skill_Polearms:
                    if (isWeapon && objType != eObjectType.PolearmWeapon)
                        return false;
                    break;
                case eProperty.Skill_Two_Handed:
                    if (isWeapon && objType != eObjectType.TwoHandedWeapon)
                        return false;
                    break;
                case eProperty.Skill_Spear:
                    if (isWeapon && objType != eObjectType.Spear)
                        return false;
                    break;
				case eProperty.Skill_Left_Axe:
				case eProperty.Skill_Dual_Wield:
				case eProperty.Skill_Celtic_Dual:
                    if (objType == eObjectType.Shield || isTwoHandedWeapon || objType == eObjectType.Fired)
                        return false;
                    break;
				case eProperty.Skill_Critical_Strike:
				case eProperty.Skill_Stealth:
				case eProperty.Skill_Envenom:
				case eProperty.Skill_Parry:
                    if (isRangedWeapon)
                        return false;
                    break;
				case eProperty.Skill_Thrown_Weapons:
                    if (isWeapon)
                        return false;
                    break;
				case eProperty.MaxMana:
                    if (objType != eObjectType.Staff)
                        return false;
                    break;
            }

            if (isRangedWeapon)
            {
                // If it's a ranged weapon, then only allow skills that are valid for ranged weapons.
                // Remember that at this point we're only considering class valid skills
                switch (property)
                {
                    case eProperty.Skill_Long_bows:
                    case eProperty.Skill_RecurveBow:
                    case eProperty.Skill_Composite:
                    case eProperty.Skill_Cross_Bows:
                    case eProperty.Skill_Thrown_Weapons:
                    case eProperty.Skill_Stealth:
                    case eProperty.Skill_BeastCraft:
                    case eProperty.Skill_Pathfinding:
                        break;
                    default:
                        return false;
                }
            }

            return true;
        }

        public override EnhancementResult EnhanceItem(BTPlayer enhancerPlayer, BTPlayer playerWithItemBeingEnhanced, EnhancementPreview preview, DbItemUnique unique, GameInventoryItem originalItem)
        {
			if (originalItem?.ItemData != null)
			{
				int tier = GetInfusionTier(originalItem);
				SetSpellcraftEnhancementTier(originalItem.ItemData, tier);

				SpellcraftEnhancementSpellSpec selectedSpell = GetSelectedSpellSpec(originalItem, tier);
				if (selectedSpell != null)
					SetSpellcraftEnhancementPassive(originalItem.ItemData, selectedSpell);
			}

			if (originalItem?.IsCrafted == true && originalItem.ItemData != null)
			{
				int previousStatSlot = GetAppliedSpellcraftStatSlot(originalItem);
				if (previousStatSlot is >= 1 and <= 4)
				{
					unique.SetBonusType(previousStatSlot - 1, 0);
					unique.SetBonusAmount2(previousStatSlot - 1, 0);
				}
			}

            return new EnhancementResult();

        }

        public override List<string> EnhancementCompletionMessages(GamePlayer player, EnhancementPreview preview, DbItemUnique unique)
        {
            List<string> msgs = new List<string>();
			int tier = GetEnhancementTierForLevel(unique.Level);
			SpellcraftEnhancementSpellSpec selectedSpell = GetSelectedSpellSpec(unique.Id_nb ?? unique.Name ?? string.Empty, tier);
			msgs.Add($"{unique.Name} now carries Spellcraft Enhancement tier {tier}.");
			msgs.Add(selectedSpell != null
				? $"The item grants {GetSpellcraftEnhancementSpellName(selectedSpell)} while equipped."
				: "The item grants a spellcraft enhancement while equipped.");
            return msgs;
        }
    }
}
