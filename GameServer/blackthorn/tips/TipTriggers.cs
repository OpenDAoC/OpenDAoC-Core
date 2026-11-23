using System;
using DOL.Database;
using DOL.Events;

namespace DOL.GS.Tips
{
    /// <summary>
    /// Tip ids from apps/launcher/src/data/tip_data.json that the server triggers.
    /// </summary>
    public static class TipIds
    {
        public const int Salvaging = 1;
        public const int Crafting = 2;
        public const int Enhancing = 3;
        public const int LookingForGroup = 4;
        public const int MarketExplorer = 5;
        public const int Bags = 6;
        public const int ItemDatabase = 7;
        public const int Map = 8;
        public const int KeepReforging = 9;
        public const int RealmWarMap = 10;
        public const int RealmStanding = 11;
        public const int TemplateBuilder = 12;
        public const int Guild = 14;
        public const int Doublebind = 15;
        public const int BackupStyle = 16;
        public const int StyleChains = 17;
        public const int WeaponSets = 18;
        public const int BuffPotions = 19;
        public const int Poisons = 20;
        public const int Chests = 21;
        public const int EffectWindows = 22;
        public const int Downlevel = 23;
        public const int Thidranki = 24;
        public const int SpecSwap = 25;
        public const int FreeRespecs = 26;
        public const int BtKeybinds = 28;
        public const int BtUiBasics = 29;
        public const int ZoneXpBonuses = 30;
        public const int ExplorationPoints = 31;
        public const int NamedMobs = 32;
        public const int Dig = 33;
        public const int DarknessFalls = 34;
        public const int KillTasks = 35;
        public const int FirstTimeKills = 36;
        public const int RestedXp = 37;
        public const int Contender = 39;
        public const int RvRParticipation = 42;
        public const int BountyPointBonuses = 43;
        public const int Nameplates = 44;
        public const int Patterns = 45;
        public const int Guard = 47;
        public const int Protect = 48;
        public const int Block = 49;
        public const int Evade = 50;
        public const int Parry = 51;
        public const int Quickcast = 52;
        public const int Dungeons = 56;
        public const int FrontierDungeons = 57;
        public const int SpeedGems = 58;
        public const int Stealth = 59;
        public const int Archery = 60;
        public const int DualWielding = 61;
        public const int LeftAxe = 62;
        public const int Herald = 65;
        public const int Teleporters = 66;
        public const int RecallStone = 67;
        public const int LootRolling = 68;
        public const int FloatingCombatText = 69;
        public const int Tinderboxes = 70;
        public const int ScoutOutposts = 71;
        public const int CraftingQuests = 72;
        public const int FirstClassTip = 73;
        public const int LastClassTip = 111;
        public const int VeilDust = 112;
        public const int EpicQuests = 113;
        public const int UniqueItems = 114;
        public const int DailyFrontierQuests = 115;
        public const int FrontierExperience = 118;
        public const int CashingInBounty = 119;
    }

    /// <summary>
    /// Decides which tip an action is about and hands it to <see cref="TipService"/>, which handles
    /// once-per-account, /tips off, eligibility and pacing. Every entry point returns at once when
    /// the player has tips off, so the hooks are cheap on hot paths.
    /// </summary>
    public static class TipTriggers
    {
        public const int DarknessFallsRegionId = 249;

        /// <summary>A bonus bounty pool this size (a quarter of ~1,000 BPs earned) brings the cash-in tip.</summary>
        public const long CashInPoolThreshold = 250;

        /// <summary>Called from <see cref="BTPlayer.OnDoAction"/> for every player action.</summary>
        public static void OnAction(BTPlayer player, EPlayerAction action, EventArgs args)
        {
            if (!Enabled(player))
                return;

            switch (action)
            {
                case EPlayerAction.ItemAdded when args is ItemAddedArgs added:
                    OnBackpackChanged(player);
                    OnItemReceived(player, added.Item);
                    break;

                case EPlayerAction.LootItem when args is LootItemEventArgs loot:
                    OnItemReceived(player, loot.Item);
                    break;

                case EPlayerAction.ItemEquipped when args is ItemEquippedArgs equipped:
                    OnItemEquipped(player, equipped.Item);
                    break;

                case EPlayerAction.ChangeZone when args is ChangeZoneEventArgs zone:
                    OnZoneEntered(player, zone.NewZone);
                    break;

                case EPlayerAction.LevelUp:
                    OnLevelUp(player);
                    break;

                case EPlayerAction.RealmRankUp:
                    TipService.Trigger(player, TipIds.Herald);
                    break;

                case EPlayerAction.KillMob:
                    TipService.Trigger(player, TipIds.FloatingCombatText);
                    if (player.RestedExperience?.RestedBuffer > 0)
                        TipService.Trigger(player, TipIds.RestedXp);
                    break;

                case EPlayerAction.KillPlayer:
                    TipService.Trigger(player, TipIds.RvRParticipation);
                    break;

                case EPlayerAction.InteractWithNPC when args is InteractWithEventArgs interact:
                    OnInteract(player, interact.Target);
                    break;

                case EPlayerAction.CraftItem:
                    // Fired when the player picks a crafting skill.
                    TipService.Trigger(player, TipIds.Crafting);
                    break;

                case EPlayerAction.BtTaskCompleted:
                    TipService.Trigger(player, TipIds.KillTasks);
                    break;

                case EPlayerAction.CaptureScoutCamp:
                    TipService.Trigger(player, TipIds.ScoutOutposts);
                    break;

                case EPlayerAction.CaptureKeep:
                    TipService.Trigger(player, TipIds.KeepReforging);
                    break;
            }
        }

        /// <summary>The player finished crafting an item.</summary>
        public static void OnItemCrafted(GamePlayer player)
        {
            if (Enabled(player))
                TipService.Trigger(player, TipIds.Enhancing);
        }

        /// <summary>The player earned bounty points (after bonuses).</summary>
        public static void OnBountyPointsGained(GamePlayer player, long amount)
        {
            if (amount <= 0 || !Enabled(player))
                return;

            TipService.Trigger(player, TipIds.BountyPointBonuses);

            if (player is BTPlayer btPlayer &&
                player.CurrentZone?.IsRvR == true &&
                btPlayer.FrontierParticipant?.PersonalBountyPool >= CashInPoolThreshold)
            {
                TipService.Trigger(player, TipIds.CashingInBounty);
            }
        }

        /// <summary>The player killed a monster for the first time (first-kill bonus).</summary>
        public static void OnFirstKill(GamePlayer player, GameNPC npc)
        {
            if (!Enabled(player))
                return;

            TipService.Trigger(player, TipIds.FirstTimeKills);

            if (npc?.IsNamed == true)
            {
                TipService.Trigger(player, TipIds.NamedMobs);
                TipService.Trigger(player, TipIds.Dig);
            }
        }

        /// <summary>A group loot roll opened with the player in it.</summary>
        public static void OnLootRollStarted(GamePlayer player)
        {
            if (Enabled(player))
                TipService.Trigger(player, TipIds.LootRolling);
        }

        /// <summary>The player took an item from a chest.</summary>
        public static void OnChestLooted(GamePlayer player)
        {
            if (Enabled(player))
                TipService.Trigger(player, TipIds.Chests);
        }

        /// <summary>The player went into stealth.</summary>
        public static void OnStealth(GamePlayer player)
        {
            if (Enabled(player))
                TipService.Trigger(player, TipIds.Stealth);
        }

        /// <summary>The player's spell was interrupted during its cast.</summary>
        public static void OnCastInterrupted(GameLiving living)
        {
            if (living is GamePlayer player && Enabled(player))
                TipService.Trigger(player, TipIds.Quickcast);
        }

        private static bool Enabled(GamePlayer player)
        {
            DbAccount account = player?.Client?.Account;
            return account != null && !account.HideTips && player is BTPlayer;
        }

        private static void OnBackpackChanged(BTPlayer player)
        {
            const int backpackSlots = eInventorySlot.LastBackpack - eInventorySlot.FirstBackpack + 1;
            int free = player.Inventory.CountSlots(false, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

            // Full bags are what Salvaging is about, so it comes before the Bags tip.
            if (free == 0)
                TipService.Trigger(player, TipIds.Salvaging);

            if (free <= backpackSlots / 4)
                TipService.Trigger(player, TipIds.Bags);
        }

        private static void OnItemReceived(BTPlayer player, DbInventoryItem item)
        {
            if (item == null)
                return;

            if (item is BlackthornPattern)
                TipService.Trigger(player, TipIds.Patterns);

            if (item.Template is GeneratedUniqueItem)
                TipService.Trigger(player, TipIds.UniqueItems);

            string name = item.Name;
            if (name != null && name.Contains("Veil Dust", StringComparison.OrdinalIgnoreCase))
                TipService.Trigger(player, TipIds.VeilDust);

            CheckItemSpell(player, item.SpellID);
            CheckItemSpell(player, item.SpellID1);
        }

        private static void CheckItemSpell(BTPlayer player, int spellId)
        {
            if (spellId <= 0)
                return;

            Spell spell = SkillBase.GetSpellByID(spellId);
            if (spell == null)
                return;

            if (spell.SpellType == eSpellType.SpeedGem)
                TipService.Trigger(player, TipIds.SpeedGems);
            else if (spell.SpellType == eSpellType.Tinderbox)
                TipService.Trigger(player, TipIds.Tinderboxes);
        }

        private static void OnItemEquipped(BTPlayer player, DbInventoryItem item)
        {
            if (item == null)
                return;

            switch ((eObjectType) item.Object_Type)
            {
                case eObjectType.Longbow:
                case eObjectType.CompositeBow:
                case eObjectType.RecurveBow:
                case eObjectType.Fired:
                    TipService.Trigger(player, TipIds.Archery);
                    break;
            }

            if (item.SlotPosition == (int) eInventorySlot.LeftHandWeapon &&
                (eObjectType) item.Object_Type != eObjectType.Shield)
            {
                // Class lists in the catalog pick the right one (Left Axe for Berserkers/Savages).
                TipService.Trigger(player, TipIds.DualWielding);
                TipService.Trigger(player, TipIds.LeftAxe);
            }
        }

        private static void OnZoneEntered(BTPlayer player, Zone zone)
        {
            if (zone == null)
                return;

            if (zone.ZoneRegion?.ID == DarknessFallsRegionId)
            {
                TipService.Trigger(player, TipIds.DarknessFalls);
                return;
            }

            if (zone.ID == OldThidranki.ZoneId)
            {
                TipService.Trigger(player, TipIds.Thidranki);
                return;
            }

            if (zone.IsRvR && zone.IsDungeon)
            {
                TipService.Trigger(player, TipIds.FrontierDungeons);
                return;
            }

            if (zone.IsRvR)
            {
                TipService.Trigger(player, TipIds.FrontierExperience);
                TipService.Trigger(player, TipIds.RvRParticipation);
                TipService.Trigger(player, TipIds.RealmWarMap);
                TipService.Trigger(player, TipIds.DailyFrontierQuests);
                return;
            }

            if (zone.IsDungeon)
            {
                TipService.Trigger(player, TipIds.Dungeons);
                return;
            }

            TipService.Trigger(player, TipIds.Map);
            TipService.Trigger(player, TipIds.ZoneXpBonuses);
            TipService.Trigger(player, TipIds.ExplorationPoints);
        }

        private static void OnLevelUp(BTPlayer player)
        {
            switch (player.Level)
            {
                case 2:
                    TipService.Trigger(player, TipIds.BtUiBasics);
                    break;
                case 3:
                    TipService.Trigger(player, TipIds.BtKeybinds);
                    break;
                case 5:
                    if (player.Group == null)
                        TipService.Trigger(player, TipIds.LookingForGroup);
                    TipService.Trigger(player, TipIds.RecallStone);
                    TipService.Trigger(player, TipIds.Poisons);
                    TipService.Trigger(player, TipIds.BackupStyle);
                    break;
                case 7:
                    TipService.Trigger(player, TipIds.EpicQuests);
                    TipService.Trigger(player, TipIds.ItemDatabase);
                    break;
                case 10:
                    if (player.Guild == null)
                        TipService.Trigger(player, TipIds.Guild);
                    TipService.Trigger(player, TipIds.Thidranki);
                    TipService.Trigger(player, TipIds.Guard);
                    TipService.Trigger(player, TipIds.Protect);
                    TipService.Trigger(player, TipIds.Block);
                    TipService.Trigger(player, TipIds.Evade);
                    TipService.Trigger(player, TipIds.Parry);
                    TipService.Trigger(player, TipIds.Nameplates);
                    break;
                case 15:
                    TipService.Trigger(player, TipIds.Doublebind);
                    TipService.Trigger(player, TipIds.WeaponSets);
                    break;
                case 20:
                    TipService.Trigger(player, TipIds.BuffPotions);
                    TipService.Trigger(player, TipIds.SpeedGems);
                    break;
                case 25:
                    TipService.Trigger(player, TipIds.Downlevel);
                    break;
                case 35:
                    TipService.Trigger(player, TipIds.SpecSwap);
                    TipService.Trigger(player, TipIds.CraftingQuests);
                    break;
                case 40:
                    TipService.Trigger(player, TipIds.TemplateBuilder);
                    break;
                case 47:
                    TipService.Trigger(player, TipIds.Contender);
                    break;
            }
        }

        private static void OnInteract(BTPlayer player, GameObject target)
        {
            switch (target)
            {
                case GameTeleporter:
                    TipService.Trigger(player, TipIds.Teleporters);
                    break;

                case GameTrainer:
                    TriggerClassTip(player);
                    TipService.Trigger(player, TipIds.FreeRespecs);
                    TipService.Trigger(player, TipIds.SpecSwap);
                    break;

                case GameConsignmentMerchant:
                    TipService.Trigger(player, TipIds.MarketExplorer);
                    break;
            }
        }

        /// <summary>The class tips (73-111) are each limited to their own class in the catalog.</summary>
        private static void TriggerClassTip(BTPlayer player)
        {
            int classId = player.CharacterClass?.ID ?? 0;

            for (int tipId = TipIds.FirstClassTip; tipId <= TipIds.LastClassTip; tipId++)
            {
                if (TipCatalog.TryGet(tipId, out TipCatalog.Entry entry) &&
                    entry.ClassIds != null &&
                    Array.IndexOf(entry.ClassIds, classId) >= 0)
                {
                    TipService.Trigger(player, tipId);
                    return;
                }
            }
        }
    }
}
