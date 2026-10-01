using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Spells;

namespace DOL.GS
{
    /// <summary>
    /// A temporary campfire spawned by the Tinderbox item spell.
    /// </summary>
    public class CampfireWorldObject : GameStaticItem
    {
        public const int RecentPvPCombatBlockMilliseconds = 90_000;
        private const int CampfireBuffSpellIdBase = 500001;
        public const ushort CampfireBuffTooltipIdBase = 23020;
        private static readonly ushort[] BuffIconByTier = [301, 305, 306, 2302, 2303];
        private static readonly double[] DamageAddDpsByTier = [2.5, 5.0, 10.0, 17.5, 25.0];
        private static readonly int[] HealthRegenByTier = [10, 20, 30, 40, 50];
        private static readonly int[] PowerRegenByTier = [1, 2, 3, 4, 5];
        private static readonly int[] EnduranceRegenByTier = [1, 2, 3, 4, 5];
        private static readonly SpellLine _campfireBuffSpellLine = new("TinderboxCampfire", "Tinderbox Campfire", "none", false);
        private static readonly Spell[] _campfireBuffSpells = CreateCampfireBuffSpells();

        private readonly HashSet<GamePlayer> _buffedPlayers = new();

        public uint LifetimeMilliseconds { get; set; }
        public long ExpireTick { get; set; }

        public CampfireWorldObject()
        {
            Name = "Campfire";
            Model = 2656;
        }

        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
                return false;

            ExpireTick = GameLoop.GameLoopTime + LifetimeMilliseconds;
            CampfireExpiryService.Instance.Register(this);
            return true;
        }

        public override bool RemoveFromWorld()
        {
            ClearAllBonuses();
            CampfireExpiryService.Instance.Unregister(this);
            return base.RemoveFromWorld();
        }

        public ushort GetBuffRadius()
        {
            return TinderboxSpellHandler.GetCampfirePlacementRadius(this);
        }

        public bool IsPlayerInBuffRange(GamePlayer player)
        {
            return IsPlayerInBuffRange(player, GetBuffRadius());
        }

        /// <summary>
        /// How long the rest buff lasts once the player is out of range. Realm standing adds whole
        /// minutes on top of the normal duration.
        /// </summary>
        public long GetLeaveDurationMilliseconds(GamePlayer player)
        {
            long duration = TinderboxCampfireEffect.NormalLeaveDurationMilliseconds;

            if (RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.TinderboxDuration, value: out double extraMinutes) && extraMinutes > 0)
                duration += (long) (extraMinutes * 60_000.0);

            return duration;
        }

        public int GetHealthRegen(GamePlayer player)
        {
            return HealthRegenByTier[GetTierIndex(player)];
        }

        public int GetPowerRegen(GamePlayer player)
        {
            return PowerRegenByTier[GetTierIndex(player)];
        }

        public int GetEnduranceRegen(GamePlayer player)
        {
            return EnduranceRegenByTier[GetTierIndex(player)];
        }

        public double GetDamageAddDps(GamePlayer player)
        {
            return DamageAddDpsByTier[GetTierIndex(player)];
        }

        public int GetTier(GamePlayer player)
        {
            return GetTierIndex(player) + 1;
        }

        public void SyncBonuses()
        {
            if (ObjectState != GameObject.eObjectState.Active)
                return;

            ushort buffRadius = GetBuffRadius();
            List<GamePlayer> playersInRange = GetPlayersInRadius(buffRadius);
            for (int i = 0; i < playersInRange.Count; i++)
            {
                GamePlayer player = playersInRange[i];

                if (!IsPlayerInBuffRange(player, buffRadius))
                    continue;

                ApplyOrRefreshBonus(player);
                _buffedPlayers.Add(player);
            }

            List<GamePlayer> playersToForget = GameLoop.GetListForTick<GamePlayer>();

            foreach (GamePlayer player in _buffedPlayers)
            {
                if (IsPlayerInBuffRange(player, buffRadius))
                    continue;

                if (!HasFriendlyCampfireInRange(player, this, buffRadius))
                    HandleCoverageLost(player);

                playersToForget.Add(player);
            }

            for (int i = 0; i < playersToForget.Count; i++)
                _buffedPlayers.Remove(playersToForget[i]);
        }

        public void ClearAllBonuses()
        {
            ushort buffRadius = GetBuffRadius();

            foreach (GamePlayer player in _buffedPlayers)
            {
                if (!HasFriendlyCampfireInRange(player, this, buffRadius))
                    HandleCoverageLost(player);
            }

            _buffedPlayers.Clear();
        }

        public string GetDamageAddDelveText(GamePlayer player)
        {
            return $"{GetDamageAddDps(player):0.###} damage per second";
        }

        private static int GetTierIndex(GamePlayer player)
        {
            int level = player?.LevelToUse ?? 1;

            if (level <= 10)
                return 0;

            if (level <= 20)
                return 1;

            if (level <= 30)
                return 2;

            if (level <= 40)
                return 3;

            return 4;
        }

        public static bool HasFriendlyCampfireInRange(GamePlayer player, CampfireWorldObject excludedCampfire, ushort searchRadius)
        {
            if (player == null)
                return false;

            ushort maxSearchRadius = Math.Max(searchRadius, TinderboxSpellHandler.DefaultCampfirePlacementRadius);
            List<GameStaticItem> nearbyItems = player.GetItemsInRadius(maxSearchRadius);

            for (int i = 0; i < nearbyItems.Count; i++)
            {
                if (nearbyItems[i] is not CampfireWorldObject campfire ||
                    campfire == excludedCampfire ||
                    !campfire.IsFriendlyTo(player))
                {
                    continue;
                }

                if (campfire.IsPlayerInBuffRange(player))
                    return true;
            }

            return false;
        }

        public static bool HasFriendlyCampfireNearby(GamePlayer player, ushort searchRadius)
        {
            if (player == null)
                return false;

            List<GameStaticItem> nearbyItems = player.GetObjectsInRadius<GameStaticItem>(eGameObjectType.ITEM, searchRadius);

            for (int i = 0; i < nearbyItems.Count; i++)
            {
                if (nearbyItems[i] is not CampfireWorldObject campfire || !campfire.IsFriendlyTo(player))
                    continue;

                if (campfire.IsWithinRadius(player, searchRadius))
                    return true;
            }

            return false;
        }

        private void ApplyOrRefreshBonus(GamePlayer player)
        {
            if (!CanReceiveCampfireBuff(player))
            {
                HandleCoverageLost(player);
                return;
            }

            Spell desiredSpell = CreateCampfireBuffSpell(player);

            if (EffectListService.GetEffectOnTarget(player, eEffect.DamageAdd, eSpellType.TinderboxCampfireBuff) is TinderboxCampfireEffect existingEffect)
            {
                if (existingEffect.SpellHandler?.Spell?.ID != desiredSpell.ID)
                    existingEffect.ReplaceWithSpell(this, desiredSpell, _campfireBuffSpellLine);
                else
                    existingEffect.RefreshFromCampfire(this);

                return;
            }

            ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(player, desiredSpell, _campfireBuffSpellLine);

            if (spellHandler is not TinderboxCampfireBuffSpellHandler campfireHandler)
                return;

            campfireHandler.SourceCampfire = this;
            spellHandler.StartSpell(player);
        }

        public static bool CanReceiveCampfireBuff(GamePlayer player)
        {
            return player != null && !player.InCombatPvPInLast(RecentPvPCombatBlockMilliseconds);
        }

        private static void HandleCoverageLost(GamePlayer player)
        {
            if (EffectListService.GetEffectOnTarget(player, eEffect.DamageAdd, eSpellType.TinderboxCampfireBuff) is TinderboxCampfireEffect effect)
                effect.HandleCoverageLost();
        }

        private static Spell[] CreateCampfireBuffSpells()
        {
            Spell[] spells = new Spell[DamageAddDpsByTier.Length];

            for (int tierIndex = 0; tierIndex < spells.Length; tierIndex++)
            {
                int tier = tierIndex + 1;
                double damageAddDps = DamageAddDpsByTier[tierIndex];
                int healthRegen = HealthRegenByTier[tierIndex];
                int powerRegen = PowerRegenByTier[tierIndex];
                int enduranceRegen = EnduranceRegenByTier[tierIndex];

                spells[tierIndex] = new Spell(new DbSpell
                {
                    SpellID = CampfireBuffSpellIdBase + tierIndex,
                    TooltipId = (ushort)(CampfireBuffTooltipIdBase + tierIndex),
                    Name = $"Tinderbox Tier {tier}",
                    Description = $"The tinderbox grants you up to {damageAddDps:0.###} damage per second based on group size and, while sitting and out of combat, +{healthRegen} health regeneration, +{powerRegen} power regeneration, and +{enduranceRegen} endurance regeneration.",
                    Icon = BuffIconByTier[tierIndex],
                    ClientEffect = 0,
                    Target = eSpellTarget.SELF.ToString(),
                    Range = 0,
                    Power = 0,
                    CastTime = 0,
                    Type = eSpellType.TinderboxCampfireBuff.ToString(),
                    Duration = (int)(TinderboxCampfireEffect.CoveredRefreshMilliseconds / 1000),
                    EffectGroup = 0,
                    Value = 1,
                    Damage = damageAddDps,
                    Message1 = "",
                    Message2 = "",
                    Message3 = "",
                    Message4 = "",
                }, 1);
            }

            return spells;
        }

        private bool IsFriendlyTo(GamePlayer player)
        {
            return player != null &&
                   ObjectState == GameObject.eObjectState.Active &&
                   Realm == player.Realm &&
                   CurrentRegionID == player.CurrentRegionID &&
                   InHouse == player.InHouse &&
                   (!InHouse || CurrentHouse == player.CurrentHouse);
        }

        private bool IsPlayerInBuffRange(GamePlayer player, ushort buffRadius)
        {
            return player != null &&
                   player.ObjectState == GameObject.eObjectState.Active &&
                   player.IsAlive &&
                   player.Realm == Realm &&
                   IsWithinRadius(player, buffRadius);
        }

        private Spell CreateCampfireBuffSpell(GamePlayer player)
        {
            return _campfireBuffSpells[GetTierIndex(player)];
        }
    }
}
