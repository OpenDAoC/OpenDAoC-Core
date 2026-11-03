using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;

namespace DOL.GS
{
    /// <summary>
    /// Thidranki custom relic. When picked up it grants the carrier and their group
    /// a 25% XP and realm points bonus for a fixed duration. The relic window bar reflects remaining time.
    /// The relic auto-drops when the carrier dies, changes region, quits, or disconnects.
    /// </summary>
    public class ThidrankirelicXP : GameStaticItem
    {
        // ── Configuration ────────────────────────────────────────────────────────
        public  const string RELIC_CARRIER_PROPERTY  = "CustomRelic_Thidranki";
        public  const string RELIC_DISPLAY_NAME      = "Thidranki Relic";
        public  const int    XP_BONUS_PERCENT        = 25;
        public  const int    ORB_CHANCE_MOB          = 5;    // % chance per mob kill
        public  const int    ORB_CHANCE_PLAYER       = 25;   // % chance per player kill
        private const int    RELIC_DURATION_MS       = 900000; // 15 min
        private const int    RELIC_DURATION_MINUTES  = RELIC_DURATION_MS / 60000;
        private const int    BAR_TICK_MS             = 1000;   // tick interval for bar update
        private const int    FLOOR_DECAY_MULTIPLIER  = 5;      // dropped relic burns time 5x faster than a carried relic
        private const int    BAR_MAX                 = (int)MinotaurRelicManager.MAX_RELIC_EXP; // 3750 is the value where the minotaur relic bar is full
        public  const ushort BUFF_ICON               = 10737;
        private const int    BEAM                    = 0;   // 0 = no beam, 159 = red, 160 = white, 161 = gold
        private const int    RELIC_BUFF_RANGE         = 10000; // covers the entire Thidranki battleground zone
        // ── Runtime state ────────────────────────────────────────────────────────
        private GamePlayer   _currentCarrier;
        private ECSGameTimer _tickTimer;
        private long         _pickupTime;
        private ushort       _spawnRegion;
        private int          _spawnX, _spawnY, _spawnZ;
        private ushort       _spawnHeading;
        private bool         _spawnCaptured;
        private GameNPC      _floorIndicatorNpc;

        // Tracks which players currently hold the XP buff so it can be removed precisely.
        private readonly HashSet<GamePlayer> _buffedPlayers = new();
        // Pre-allocated reusable buffers – avoids per-tick heap allocations in SyncGroupBonuses.
        private readonly HashSet<GamePlayer> _desiredBuffer = new();
        private readonly List<GamePlayer>    _removeBuffer  = new();

        // Cached immutable spell objects – allocated once, reused for every ApplyBonusTo call.
        private static readonly Spell _relicSpell = new Spell(new DbSpell
        {
            Name         = RELIC_DISPLAY_NAME,
            Description  = $"You gain {XP_BONUS_PERCENT}% more experience and realm points. In addition the drop chance for Rare Ethereal Orbs is increased by +{ORB_CHANCE_MOB}% on mob kills and +{ORB_CHANCE_PLAYER}% on enemy player kills.",
            ClientEffect = 0,
            Icon         = BUFF_ICON,
            Target       = eSpellTarget.GROUP.ToString(), // Cast on carrier; spell handler distributes to the full group
            Range        = RELIC_BUFF_RANGE,
            Power        = 0,
            CastTime     = 0,
            Type         = eSpellType.ThidrankiRelicXPBuff.ToString(),
            Duration     = RELIC_DURATION_MS / 1000, // 900 seconds = 15 minutes; Spell.Duration = Duration * 1000 ms
            Value        = XP_BONUS_PERCENT
        }, 1);
        private static readonly SpellLine _relicSpellLine = new SpellLine("RelicSpell", "Relic Spell", "none", false);

        // ── Constructor ──────────────────────────────────────────────────────────
        public ThidrankirelicXP() : base()
        {
            Name  = RELIC_DISPLAY_NAME;
            Model = 3497;
            Level = 1;
            Realm = eRealm.None;
        }

        // ── Interact (pickup) ────────────────────────────────────────────────────
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            if (!IsWithinRadius(player, WorldMgr.INTERACT_DISTANCE))
            {
                player.Out.SendMessage("You are too far away to pick up the relic!", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                return false;
            }
        
            if (!player.IsAlive)
            {
                player.Out.SendMessage("You cannot pick up the relic while dead!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Defensive: if another carrier desynced without a proper release, clean them up first.
            if (_currentCarrier != null && _currentCarrier != player)
                ReleaseCarrier(_currentCarrier);

            _currentCarrier = player;
            player.TempProperties.SetProperty(RELIC_CARRIER_PROPERTY, this);
            AttachCarrierEvents(player);

            if (_tickTimer == null)
            {
                // _pickupTime is only set when the cycle is truly fresh (0 means never started
                // or explicitly cleared after natural expiry). This ensures a drop + re-pickup
                // never resets the clock — only natural expiry followed by a spawn-pickup does.
                if (_pickupTime <= 0)
                    _pickupTime = GameLoop.GameLoopTime;

                _tickTimer = new ECSGameTimer(this, OnTick, BAR_TICK_MS);
            }

            SyncGroupBonuses();

            player.Out.SendMinotaurRelicWindow(player, BEAM, true);
            player.Out.SendMinotaurRelicBarUpdate(player, GetBarValue());

            HideFloorQuestIndicator();
            BroadcastMapUpdate();
            RemoveFromWorld();
            return true;
        }

        public override bool AddToWorld()
        {
            if (!_spawnCaptured)
            {
                _spawnRegion  = CurrentRegionID;
                _spawnX       = X;
                _spawnY       = Y;
                _spawnZ       = Z;
                _spawnHeading = Heading;
                _spawnCaptured = true;
            }

            bool added = base.AddToWorld();

            if (added && _currentCarrier == null)
                ShowFloorQuestIndicator();

            return added;
        }

        // ── Delete ───────────────────────────────────────────────────────────────
        public override void Delete()
        {
            StopTimer();

            GamePlayer carrier = _currentCarrier;
            _currentCarrier = null;

            if (carrier != null)
            {
                ReleaseCarrier(carrier);
                RemoveMapUpdate(carrier);
                carrier.Out?.SendMinotaurRelicWindow(carrier, BEAM, false);
            }

            ClearAllBonuses();
            HideFloorQuestIndicator();
            _spawnCaptured = false;

            base.Delete();
        }

        // ── Drop (player command) ────────────────────────────────────────────────
        /// <summary>Called by /dropmr when the carrier intentionally drops the relic.</summary>
        public void DropRelicHandler(GamePlayer player)
        {
            if (player != _currentCarrier)
                return;

            DropAtPosition(player);
            player.Out.SendMessage($"You dropped the {RELIC_DISPLAY_NAME}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        // ── Timer tick ───────────────────────────────────────────────────────────
        private int OnTick(ECSGameTimer timer)
        {
            if (_currentCarrier == null && _pickupTime > 0)
                // Wall-clock time already advances the cycle by 1x. Move pickupTime backward by
                // the extra 4x so a dropped relic burns down at a total 5x rate.
                _pickupTime -= BAR_TICK_MS * (FLOOR_DECAY_MULTIPLIER - 1);

            SyncGroupBonuses();

            long remaining = GetTimeRemainingMs();
            _currentCarrier?.Out.SendMinotaurRelicBarUpdate(_currentCarrier, GetBarValue(remaining));

            if (remaining <= 0)
            {
                OnExpired();
                return 0; // stops the timer
            }

            // Broadcast map location periodically while carried
            BroadcastMapUpdate();
            return BAR_TICK_MS;
        }

        // ── Expiry ───────────────────────────────────────────────────────────────
        private void OnExpired()
        {
            StopTimer();

            GamePlayer carrier = _currentCarrier;
            _currentCarrier = null;

            if (carrier != null)
            {
                ReleaseCarrier(carrier);
                RemoveMapUpdate(carrier);
            }

            ClearAllBonuses();

            carrier?.Out.SendMessage($"The {RELIC_DISPLAY_NAME} bonus has expired and returned to spawn.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            carrier?.Out.SendMinotaurRelicWindow(carrier, BEAM, false);

            ReturnToSpawn();
        }

        // ── Event callbacks ──────────────────────────────────────────────────────
        private void OnCarrierAbsence(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is not GamePlayer player || player != _currentCarrier)
                return;

            // Guard: prevent multiple event callbacks from calling DropAtPosition.
            _currentCarrier = null;
            DropAtPosition(player);
        }

        // ── Carrier lifecycle helpers ────────────────────────────────────────────
        private void AttachCarrierEvents(GamePlayer player)
        {
            GameEventMgr.AddHandler(player, GamePlayerEvent.Dying,          OnCarrierAbsence);
            GameEventMgr.AddHandler(player, GamePlayerEvent.Quit,           OnCarrierAbsence);
            GameEventMgr.AddHandler(player, GamePlayerEvent.Linkdeath,      OnCarrierAbsence);
            GameEventMgr.AddHandler(player, GamePlayerEvent.RegionChanging, OnCarrierAbsence);
            GameEventMgr.AddHandler(player, GamePlayerEvent.RegionChanged,  OnCarrierAbsence);
        }

        private void DetachCarrierEvents(GamePlayer player)
        {
            GameEventMgr.RemoveHandler(player, GamePlayerEvent.Dying,          OnCarrierAbsence);
            GameEventMgr.RemoveHandler(player, GamePlayerEvent.Quit,           OnCarrierAbsence);
            GameEventMgr.RemoveHandler(player, GamePlayerEvent.Linkdeath,      OnCarrierAbsence);
            GameEventMgr.RemoveHandler(player, GamePlayerEvent.RegionChanging, OnCarrierAbsence);
            GameEventMgr.RemoveHandler(player, GamePlayerEvent.RegionChanged,  OnCarrierAbsence);
        }

        /// <summary>Detaches events and clears temp property. Does not touch world state.</summary>
        private void ReleaseCarrier(GamePlayer carrier)
        {
            DetachCarrierEvents(carrier);
            carrier.TempProperties.RemoveProperty(RELIC_CARRIER_PROPERTY);
        }

        /// <summary>
        /// Clears the carrier slot, releases events, removes buffs, closes the relic
        /// window, and places the relic back in the world. The timer keeps running so
        /// it will expire and return to spawn if nobody picks it up.
        /// </summary>
        private void DropAtPosition(GamePlayer carrier)
        {
            if (carrier == null)
                return;

            _currentCarrier = null;

            ReleaseCarrier(carrier);
            ClearAllBonuses();
            RemoveMapUpdate(carrier);

            // Guard: carrier may have disconnected.
            if (carrier.Out != null)
                carrier.Out.SendMinotaurRelicWindow(carrier, BEAM, false);

            // Place relic back in the world at carrier's position.
            if (ObjectState == eObjectState.Active)
                RemoveFromWorld();

            CurrentRegionID = carrier.CurrentRegionID;
            X       = carrier.X;
            Y       = carrier.Y;
            Z       = carrier.Z;
            Heading = carrier.Heading;

            AddToWorld();
        }

        // ── Group bonus sync ─────────────────────────────────────────────────────
        private void SyncGroupBonuses()
        {
            if (_currentCarrier == null)
            {
                ClearAllBonuses();
                return;
            }

            _desiredBuffer.Clear();
            _desiredBuffer.Add(_currentCarrier);

            if (_currentCarrier.Group != null)
            {
                foreach (GamePlayer member in _currentCarrier.Group.GetPlayersInTheGroup())
                {
                    if (member != null)
                        _desiredBuffer.Add(member);
                }
            }

            // Remove players who are no longer in the group.
            _removeBuffer.Clear();
            foreach (GamePlayer buffed in _buffedPlayers)
            {
                if (!_desiredBuffer.Contains(buffed))
                    _removeBuffer.Add(buffed);
            }

            foreach (GamePlayer player in _removeBuffer)
            {
                RemoveBonusFrom(player);
                _buffedPlayers.Remove(player);
            }

            // If any desired player doesn't yet have the buff, cast the GROUP spell on the
            // carrier once. The spell handler applies it to the entire group in a single pass;
            // the ECS system deduplicates existing effects (RenewedActive) without re-firing
            // OnStartEffect, so ItemBonus is never double-applied.
            bool hasNew = false;
            foreach (GamePlayer player in _desiredBuffer)
            {
                if (!_buffedPlayers.Contains(player))
                {
                    hasNew = true;
                    break;
                }
            }

            if (hasNew)
            {
                if (ApplyBonusTo(_currentCarrier))
                {
                    foreach (GamePlayer player in _desiredBuffer)
                        _buffedPlayers.Add(player);
                }
            }

            _desiredBuffer.Clear();
            _removeBuffer.Clear();
        }

        private void ClearAllBonuses()
        {
            foreach (GamePlayer player in _buffedPlayers)
                RemoveBonusFrom(player);

            _buffedPlayers.Clear();
        }

        private bool ApplyBonusTo(GamePlayer carrier)
        {
            if (carrier == null)
                return false;

            ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(carrier, _relicSpell, _relicSpellLine);

            if (spellHandler == null)
                return false;

            // Inject the actual remaining relic time so the ECS effect expires together with
            // the relic cycle, not at the full 15 min from now.
            if (spellHandler is ThidrankiRelicXPBuffSpellHandler relicHandler)
                relicHandler.RemainingDurationMs = GetTimeRemainingMs();

            // GROUP target: the spell handler selects all current group members and
            // applies/refreshes the effect for each in a single StartSpell call.
            spellHandler.StartSpell(carrier);
            return true;
        }

        private void RemoveBonusFrom(GamePlayer player)
        {
            if (player == null)
                return;

            var effect = EffectListService.GetEffectOnTarget(player, eEffect.ThidrankirelicXPBuff);
            effect?.End();
        }

        // ── Time / bar helpers ───────────────────────────────────────────────────
        private long GetTimeRemainingMs()
        {
            if (_pickupTime <= 0)
                return RELIC_DURATION_MS;

            return Math.Max(0, RELIC_DURATION_MS - (GameLoop.GameLoopTime - _pickupTime));
        }

        private int GetBarValue() => GetBarValue(GetTimeRemainingMs());

        private static int GetBarValue(long remainingMs)
            => (int)(BAR_MAX * remainingMs / RELIC_DURATION_MS);

        // ── Misc helpers ─────────────────────────────────────────────────────────
        private void StopTimer()
        {
            _tickTimer?.Stop();
            _tickTimer  = null;
            _pickupTime = 0;
        }

        private void ReturnToSpawn()
        {
            if (ObjectState == eObjectState.Active)
                RemoveFromWorld();

            CurrentRegionID = _spawnRegion;
            X       = _spawnX;
            Y       = _spawnY;
            Z       = _spawnZ;
            Heading = _spawnHeading;

            AddToWorld();
        }

        // ── Warmap broadcasting ──────────────────────────────────────────────────────
        private byte GetRelicMapIconIdForRealm(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => 29,
                eRealm.Hibernia => 19,
                eRealm.Midgard => 9,
                _ => 0,
            };
        }

        private void BroadcastMapUpdate()
        {
            if (_currentCarrier == null)
                return;

            // Sync relic position to carrier for map updates
            X = _currentCarrier.X;
            Y = _currentCarrier.Y;
            Z = _currentCarrier.Z;
            ushort regionId = _currentCarrier.CurrentRegionID;
            CurrentRegionID = regionId;

            byte iconId = GetRelicMapIconIdForRealm(_currentCarrier.Realm);

            // Cache region to avoid stale references during broadcast.
            Region region = CurrentRegion;
            if (region == null)
                return;

            foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRegion(region))
            {
                if (player?.Out != null)
                    player.Out.SendMinotaurRelicMapUpdate(iconId, regionId, X, Y, Z);
            }
        }

        private void RemoveMapUpdate(GamePlayer carrier)
        {
            if (carrier == null)
                return;

            byte iconId = GetRelicMapIconIdForRealm(carrier.Realm);
            Region region = CurrentRegion;
            if (region == null)
                return;

            foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRegion(region))
            {
                if (player?.Out != null)
                    player.Out.SendMinotaurRelicMapRemove(iconId);
            }
        }

        // ── Floor quest indicator (NPC quest effect) ─────────────────────────────
        // GetQuestIndicator() on RelicFloorQuestIndicatorNpc returns Available, so the
        // standard NPC create packet embeds the indicator flag for every player who
        // enters visible range — no manual per-player broadcasting needed.
        private void ShowFloorQuestIndicator()
        {
            if (_currentCarrier != null)
                return;

            EnsureFloorIndicatorNpc();
        }

        private void HideFloorQuestIndicator()
        {
            if (_floorIndicatorNpc?.ObjectState == eObjectState.Active)
                _floorIndicatorNpc.RemoveFromWorld();
        }

        private void EnsureFloorIndicatorNpc()
        {
            if (_floorIndicatorNpc == null)
            {
                _floorIndicatorNpc = new RelicFloorQuestIndicatorNpc
                {
                    Name = RELIC_DISPLAY_NAME,
                    Model = 0,
                    Level = 1,
                    Realm = eRealm.None,
                };
            }

            _floorIndicatorNpc.CurrentRegionID = CurrentRegionID;
            _floorIndicatorNpc.X = X;
            _floorIndicatorNpc.Y = Y;
            _floorIndicatorNpc.Z = Z;
            _floorIndicatorNpc.Heading = Heading;

            if (_floorIndicatorNpc.ObjectState != eObjectState.Active)
                _floorIndicatorNpc.AddToWorld();
        }
    }

    internal class RelicFloorQuestIndicatorNpc : GameNPC
    {
        public RelicFloorQuestIndicatorNpc()
        {
            Flags = eFlags.PEACE;
        }

        public override bool Interact(GamePlayer player) => false;
        public override eQuestIndicator GetQuestIndicator(GamePlayer player) => eQuestIndicator.Available;
    }

    // ── Spell Handler ────────────────────────────────────────────────────────────
    /// <summary>
    /// Registered spell handler for <see cref="eSpellType.ThidrankiRelicXPBuff"/>.
    /// Discovered by <see cref="ScriptMgr"/> via reflection so the relic's
    /// <c>ApplyBonusTo</c> call to <c>ScriptMgr.CreateSpellHandler</c> succeeds.
    /// </summary>
    [SpellHandlerAttribute(eSpellType.ThidrankiRelicXPBuff)]
    public class ThidrankiRelicXPBuffSpellHandler : SpellHandler
    {
        public override bool HasPositiveEffect => true; // positive = no resist chance; player cancellation blocked in the effect class

        /// <summary>Set by the relic before <see cref="StartSpell"/> to reflect actual remaining cycle time.</summary>
        public long RemainingDurationMs { get; set; }

        public ThidrankiRelicXPBuffSpellHandler(GameLiving caster, Spell spell, SpellLine line)
            : base(caster, spell, line) { }

        // Use the injected remaining time so the effect expires with the relic cycle.
        // Skip all caster modifiers — the relic timer is the authoritative source.
        protected override int CalculateEffectDuration(GameLiving target)
            => RemainingDurationMs > 0 ? (int)RemainingDurationMs : (int)Spell.Duration;

        public override ECSGameSpellEffect CreateECSEffect(in ECSGameEffectInitParams initParams)
            => ECSGameEffectFactory.Create(initParams, static (in i) => new ThidrankirelicXPEffect(i));
    }

    // ── Buff Effect ──────────────────────────────────────────────────────────────
    /// <summary>
    /// ECS spell effect that applies the XP/RP <see cref="GameLiving.ItemBonus"/> on start
    /// and cleans it up on stop. <see cref="eEffect.ThidrankirelicXPBuff"/> is mapped in
    /// <see cref="EffectHelper.GetEffectFromSpell"/> so the effect is findable via
    /// <see cref="EffectListService.GetEffectOnTarget"/>.
    /// </summary>
    public class ThidrankirelicXPEffect : ECSGameSpellEffect
    {
        // HasPositiveEffect = false blocks player shift+right-click removal via End(playerCanceled: true).
        // Resist chance is determined by the handler's HasPositiveEffect (= true), not this value.
        public override bool HasPositiveEffect => false;

        public ThidrankirelicXPEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }

        public override void OnStartEffect()
        {
            if (OwnerPlayer == null)
                return;

            OwnerPlayer.ItemBonus[eProperty.XpPoints]     = (int)SpellHandler.Spell.Value;
            OwnerPlayer.ItemBonus[eProperty.RealmPoints]  = (int)SpellHandler.Spell.Value;
        }

        public override void OnStopEffect()
        {
            if (OwnerPlayer == null)
                return;

            OwnerPlayer.ItemBonus[eProperty.XpPoints]    = 0;
            OwnerPlayer.ItemBonus[eProperty.RealmPoints] = 0;
        }

        public override List<string> DelveInfo()
        {
            return
            [
                ThidrankirelicXP.RELIC_DISPLAY_NAME,
                "",
                $"You gain {ThidrankirelicXP.XP_BONUS_PERCENT}% more experience and realm points. In addition the drop chance for Rare Ethereal Orbs is increased by +{ThidrankirelicXP.ORB_CHANCE_MOB}% on mob kills and +{ThidrankirelicXP.ORB_CHANCE_PLAYER}% on enemy player kills.",
            ];
        }
    }
}
