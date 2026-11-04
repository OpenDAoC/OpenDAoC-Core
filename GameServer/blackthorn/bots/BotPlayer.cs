using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.PacketHandler.Client.v168;
using StateFlags = DOL.GS.PacketHandler.Client.v168.PlayerPositionUpdateHandler.StateFlags;

namespace DOL.GS.Bots
{
    public enum BotRole
    {
        Tank,
        Healer,
        Caster,
        Melee,
        /// <summary>Shoots from range with a bow; draws a melee weapon when something reaches it.</summary>
        Archer
    }

    public enum BotStance
    {
        /// <summary>Follow the owner, assist and heal.</summary>
        Follow,
        /// <summary>Hold position, still fight and heal.</summary>
        Stay,
        /// <summary>Follow, never start a fight.</summary>
        Passive
    }

    /// <summary>
    /// A companion bot: a real <see cref="BTPlayer"/> on a <see cref="FakeClient"/>, so combat,
    /// specs, spells, groups and Time Trials treat it exactly like a player. It is driven by a
    /// <see cref="BotBrain"/> ticked from <see cref="BotService"/> instead of client packets.
    /// </summary>
    public partial class BotPlayer : FakePlayer, IGameStaticItemOwner
    {
        public BotPlayer(GameClient client, DbCoreCharacter dbChar, DBBotProfile profile, GamePlayer owner) : base(client, dbChar)
        {
            Profile = profile;
            Owner = owner;
            Role = Enum.TryParse(profile.Role, true, out BotRole role) ? role : BotRoles.DefaultRole((eCharacterClass) profile.ClassId);
            Brain = new BotBrain(this);
            Economy = new BotEconomy(this);
            Habits = new BotHabits(this);
        }

        public DBBotProfile Profile { get; }
        public GamePlayer Owner { get; internal set; }
        public BotRole Role { get; set; }
        public BotStance Stance { get; set; } = BotStance.Follow;
        public BotBrain Brain { get; }

        /// <summary>The autonomous party this bot plays in; null for companions.</summary>
        public BotParty Party { get; internal set; }

        /// <summary>The saved autonomous bot; null for companions.</summary>
        public DBAutoBot AutoBot { get; internal set; }

        public bool IsAutonomous => Party != null;

        // The battleground cap handler must not replace an autobot's release destination with its bind.
        internal bool ReleasingToThidrankiKeep { get; set; }

        internal BotQuestClient QuestClient { get; } = new();
        public BotEconomy Economy { get; }
        public BotHabits Habits { get; }

        public override bool PrivateMessageReceive(GamePlayer source, string str)
        {
            bool received = base.PrivateMessageReceive(source, str);
            if (received && source is not BotPlayer)
                Habits.OnWhisper(source, str);
            return received;
        }

        public override void OnAttackedByEnemy(AttackData attack)
        {
            base.OnAttackedByEnemy(attack);
            Party?.InvalidateThreats();
            Party?.RecordPlayerAttack(this, attack);
        }

        public override void GainExperience(GainedExperienceEventArgs arguments, bool notify = true)
        {
            BotParty party = Party;
            bool hunting = arguments.XPSource == eXPSource.NPC && party?.MeasuringHunting == true;
            long before = Experience;
            base.GainExperience(arguments, notify);
            if (hunting && Experience > before)
                party.RecordHuntingExperience(Experience - before);
        }

        /// <summary>
        /// Autonomous bots take coin, and only the items their party hands them as upgrades
        /// (BotParty.TryLoot); the rest stays on the ground for players. Companions loot as players do.
        /// </summary>
        TryPickUpResult IGameStaticItemOwner.TryAutoPickUpItem(WorldInventoryItem item)
        {
            return IsAutonomous ? TryPickUpResult.DoesNotWant : TryAutoPickUpItem(item);
        }

        TryPickUpResult IGameStaticItemOwner.TryPickUpItem(GamePlayer source, WorldInventoryItem item)
        {
            // Autonomous bots only take what their party hands them as an upgrade (BotParty.TryLoot).
            return IsAutonomous && item != AllowedPickup ? TryPickUpResult.DoesNotWant : TryPickUpItem(source, item);
        }

        /// <summary>
        /// Level ups add stats as for players; bots don't spend spec points, so every line rises with
        /// the level the way <see cref="BuildBody"/> sets them, and new spells and styles come in.
        /// </summary>
        public override void OnLevelUp(int previouslevel)
        {
            base.OnLevelUp(previouslevel);
            RaiseSpecsToLevel();
            RefreshSpecDependantSkills(false);
            Brain.ForgetSpells();
            Party?.OnMemberLevelled(this, previouslevel);
            if (Level > previouslevel)
                Habits.OnLevelUp(GameLoop.GameLoopTime);
        }

        private void RaiseSpecsToLevel()
        {
            foreach (Specialization spec in GetSpecList())
            {
                if (spec != null)
                    spec.Level = Math.Min((int) Level, 50);
            }
        }

        /// <summary>
        /// Bots have no client to report what is in view. Use server LoS where it is
        /// authoritative and treat everything as visible elsewhere.
        /// </summary>
        public override bool TargetInView
        {
            get => !ServerLineOfSight.IsAuthoritative(this, TargetObject) || ServerLineOfSight.HasLineOfSight(this, TargetObject);
            set { }
        }

        public override bool GroundTargetInView
        {
            get => !ServerLineOfSight.IsAuthoritative(this, GroundTarget) || ServerLineOfSight.HasLineOfSight(this, GroundTarget);
            set { }
        }

        /// <summary>
        /// Bots read the capped "fully templated" stat table instant-50 characters use (stats, health,
        /// resists, skills), since generated gear only covers armour, necklace and cloak with random bonuses.
        /// </summary>
        public override bool UsesMaxStats => true;

        protected override bool UsesFakePlayerSpellQueue => false;

        /// <summary>A region change waits for the client to ask to be added again; bots have no client.</summary>
        internal bool PendingWorldAdd { get; set; }

        /// <summary>Set once the bot has been put in its owner's group after first entering the world.</summary>
        internal bool JoinedOwner { get; set; }

        public override bool MoveTo(ushort regionID, int x, int y, int z, ushort heading)
        {
            ushort oldRegion = CurrentRegionID;
            if (!base.MoveTo(regionID, x, y, z, heading))
                return false;

            if (regionID != oldRegion)
                PendingWorldAdd = true;
            Brain.OnTeleported();
            return true;
        }

        /// <summary>Autobots in combat in frontier zones (and Old Thidranki) regenerate power 5x as fast.</summary>
        private const int FrontierCombatPowerRegenMultiplier = 5;

        protected override int PowerRegenerationTimerCallback(ECSGameTimer selfRegenerationTimer)
        {
            int period = base.PowerRegenerationTimerCallback(selfRegenerationTimer);
            if (period > 0 && InCombat && IsAutonomous
                && (BotFrontierRespawn.IsFrontier(CurrentZone) || ThidrankiWarfront.In(this)))
                period = Math.Max(1, period / FrontierCombatPowerRegenMultiplier);
            return period;
        }

        public override void EnemyKilled(GameLiving enemy, PerformanceMeasurer measure = null)
        {
            if (AutoBot != null)
            {
                if (enemy is GameNPC)
                {
                    AutoBot.Kills++;
                    if (Party?.Kills.Note(enemy, GameLoop.GameLoopTime) == true)
                        Party.OnKill((GameNPC) enemy);
                }
                CountForStats(enemy);
            }
            base.EnemyKilled(enemy, measure);
        }

        // Every attacker and group member hears of a death one after another on the thread that
        // handles it; the first autobot told takes it for /autobot stats, so a kill counts once.
        [ThreadStatic] private static GameLiving _lastStatsDeath;
        [ThreadStatic] private static long _lastStatsDeathAt;

        private void CountForStats(GameLiving enemy)
        {
            long now = GameLoop.GameLoopTime;
            if (ReferenceEquals(enemy, _lastStatsDeath) && now - _lastStatsDeathAt < 1000)
                return;
            _lastStatsDeath = enemy;
            _lastStatsDeathAt = now;

            if (enemy is GamePlayer victim)
            {
                if (victim.Realm != Realm)
                    AutoBot.PvpKills++;
            }
            else if (enemy is GameNPC npc && npc.Brain is not IControlledBrain)
                AutoBot.MobKills++;
        }

        public override bool MountSteed(GameNPC steed, bool forced)
        {
            if (!base.MountSteed(steed, forced))
                return false;
            if (AutoBot != null && steed is GameTaxi)
                AutoBot.HorseRides++;
            return true;
        }

        /// <summary>
        /// Other clients see a player sit from the sitting flag in its position updates, which a real
        /// client sets itself. Bots have none, so set it here and send a position update straight away.
        /// </summary>
        public override void Sit(bool sit)
        {
            base.Sit(sit);
            if (!IsAlive)
                return;

            StateFlags flags = IsSitting ? StateFlags | PlayerPositionUpdateHandler.StateFlags.SITTING : StateFlags & ~PlayerPositionUpdateHandler.StateFlags.SITTING;
            if (flags == StateFlags)
                return;
            StateFlags = flags;
            OnPositionUpdateFromPacket(new(X, Y, Z));
        }

        /// <summary>
        /// A rider's client sets the riding flag in its position updates; without it other clients draw the
        /// rider in its riding pose on the ground beside the horse. Keeps the flag in step with the steed.
        /// </summary>
        public void SyncRidingFlag()
        {
            const StateFlags riding = PlayerPositionUpdateHandler.StateFlags.RIDING;
            const StateFlags pose = PlayerPositionUpdateHandler.StateFlags.CLIMBING;
            bool flagged = (StateFlags & pose) == riding;
            if (flagged == IsRiding)
                return;
            StateFlags flags = StateFlags & ~pose;
            if (IsRiding)
                flags |= riding;
            else if (IsSitting)
                flags |= PlayerPositionUpdateHandler.StateFlags.SITTING;
            StateFlags = flags;
            OnPositionUpdateFromPacket(new(X, Y, Z));
        }

        /// <summary>Anyone examining a bot sees how far it is through its level; GMs see what it is up to.</summary>
        public override System.Collections.IList GetExamineMessages(GamePlayer player)
        {
            System.Collections.IList list = base.GetExamineMessages(player);
            if (player.Client.Account.PrivLevel < (uint) ePrivLevel.GM)
                list.Add(ExperienceExamineLine());
            return list;
        }

        /// <summary>
        /// Pass the bot's combat messages (its hits, misses, spells, failed casts, damage taken) on to GMs who
        /// have it targeted, so a GM watching a bot sees its fight the way its own client would.
        /// </summary>
        internal void RelayCombatMessage(string msg, eChatType type, eChatLoc loc)
        {
            if (!IsCombatMessage(type) || ObjectState != eObjectState.Active || CurrentRegion == null)
                return;

            // Only the few GMs online are looked at, not everyone around: this runs for every message every bot
            // gets ("X casts a spell" reaches every bot nearby), and a radius search per message made casts
            // queue on the zone locks, halving the server's tick rate with 19,000 bots.
            GamePlayer[] gms = OnlineGms();
            for (int i = 0; i < gms.Length; i++)
            {
                GamePlayer player = gms[i];
                if (player.TargetObject != this || player.ObjectState != eObjectState.Active
                    || !ReferenceEquals(player.CurrentRegion, CurrentRegion) || !player.IsWithinRadius(this, WorldMgr.VISIBILITY_DISTANCE))
                    continue;
                player.Out.SendMessage($"[{Name}] {msg}", type, loc);
            }
        }

        private static GamePlayer[] _onlineGms = Array.Empty<GamePlayer>();
        private static long _onlineGmsAt = NeverRefreshed;
        private const long NeverRefreshed = long.MinValue / 2;
        private static int _refreshingGms;
        private const int OnlineGmsRefreshMilliseconds = 1000;

        /// <summary>GMs with a real client, refreshed at most once a second by whichever thread asks first.</summary>
        internal static GamePlayer[] OnlineGms()
        {
            long now = GameLoop.GameLoopTime;
            if (now - Volatile.Read(ref _onlineGmsAt) >= OnlineGmsRefreshMilliseconds && Interlocked.Exchange(ref _refreshingGms, 1) == 0)
            {
                try
                {
                    List<GamePlayer> gms = new();
                    foreach (GamePlayer player in ClientService.Instance.GetPlayers<object>(static (player, _) =>
                        player is not FakePlayer && player.Client is not FakeClient
                        && player.Client?.Account?.PrivLevel >= (uint) ePrivLevel.GM))
                        gms.Add(player);
                    Volatile.Write(ref _onlineGms, gms.ToArray());
                    Volatile.Write(ref _onlineGmsAt, now);
                }
                finally
                {
                    Volatile.Write(ref _refreshingGms, 0);
                }
            }
            return Volatile.Read(ref _onlineGms);
        }

        /// <summary>For tests: forget the cached GM list.</summary>
        internal static void ForgetOnlineGms() => Volatile.Write(ref _onlineGmsAt, NeverRefreshed);

        private static bool IsCombatMessage(eChatType type)
        {
            return type is eChatType.CT_Spell or eChatType.CT_YouHit or eChatType.CT_YourDeath
                or eChatType.CT_OthersDeath or eChatType.CT_OthersCombat or eChatType.CT_SpellExpires
                or eChatType.CT_SpellResisted or eChatType.CT_Important or eChatType.CT_Damaged
                or eChatType.CT_SpellPulse or eChatType.CT_ResistsChanged
                or eChatType.CT_KilledByAlb or eChatType.CT_KilledByMid or eChatType.CT_KilledByHib;
        }

        protected override System.Collections.Generic.IEnumerable<string> GetDetailedExamineLines()
        {
            foreach (string line in base.GetDetailedExamineLines())
                yield return line;

            yield return $"Bot: {Role}{(Owner != null ? $" companion of {Owner.Name}, {Stance}" : string.Empty)}{(AutoBot != null ? $", {AutoBot.Kills} kills, {AutoBot.Deaths} deaths" : string.Empty)}.";
            if (Party != null)
            {
                yield return $"Party: {Party.Describe()}";
                yield return $"Pull: {Party.PullInfo}";
            }
            yield return $"Spells: {Brain.SpellSummary}. Heal: {Brain.LastHealInfo}.";
            if (Habits.Last.Length > 0)
                yield return $"Last habit: {Habits.Last}.";
            // What the server last told the bot, e.g. why a spell failed (its client shows nobody).
            if (Client?.Out is DummyPacketLib packets)
                yield return $"Heard: {string.Join(" | ", packets.RecentMessages().TakeLast(4))}";
            yield return $"Last tactic: {(string.IsNullOrEmpty(Brain.LastTactic) ? "none" : Brain.LastTactic)}; said: \"{Brain.LastSaid}\"{(string.IsNullOrEmpty(Brain.LastError) ? string.Empty : $"; error: {Brain.LastError}")}.";
        }

        public override void Die(GameObject killer)
        {
            if (AutoBot != null)
                AutoBot.Deaths++;
            Party?.NoteDeath(this, killer);
            base.Die(killer);
            Brain.OnDied();
        }

        /// <summary>
        /// The base stats a real character of this level has: bots are created at the level directly, so the
        /// level-up code that adds them never runs. 30 creation points (+10 to each of the class's three
        /// stats), then from level 6 +1 primary every level, +1 secondary every 2nd, +1 tertiary every 3rd.
        /// </summary>
        private void ApplyCharacterStatGrowth()
        {
            eStat[] stats = { CharacterClass.PrimaryStat, CharacterClass.SecondaryStat, CharacterClass.TertiaryStat };
            foreach (eStat stat in stats)
            {
                if (stat != eStat.UNDEFINED)
                    ChangeBaseStat(stat, 10);
            }

            for (int i = 6; i <= Level; i++)
            {
                if (stats[0] != eStat.UNDEFINED)
                    ChangeBaseStat(stats[0], 1);
                if (stats[1] != eStat.UNDEFINED && (i - 6) % 2 == 0)
                    ChangeBaseStat(stats[1], 1);
                if (stats[2] != eStat.UNDEFINED && (i - 6) % 3 == 0)
                    ChangeBaseStat(stats[2], 1);
            }
        }

        /// <summary>
        /// The weapon generator puts two-handers, polearms and flex weapons (one per damage type) in the
        /// backpack instead of equipping them. Fill each empty weapon slot with the best one this class
        /// can use, so e.g. armsmen actually have a two-hander to switch to.
        /// </summary>
        private void EquipBestWeapons()
        {
            eInventorySlot[] weaponSlots =
            {
                eInventorySlot.TwoHandWeapon, eInventorySlot.RightHandWeapon,
                eInventorySlot.LeftHandWeapon, eInventorySlot.DistanceWeapon
            };

            foreach (eInventorySlot slot in weaponSlots)
            {
                if (Inventory.GetItem(slot) != null)
                    continue;

                // Prefer what the class can use, but don't leave the slot empty over it: the use check also
                // rejects slow weapons (speed 6.2+) as "broken", which catches some generated two-handers.
                DbInventoryItem best = Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                    .Where(item => item.Item_Type == (int) slot)
                    .OrderByDescending(item => HasAbilityToUseItem(item.Template))
                    .ThenByDescending(item => item.DPS_AF)
                    .ThenByDescending(item => item.Level)
                    .FirstOrDefault();
                // Placed directly, as the generator does: the player inventory's move refuses weapons its use
                // check calls "broken" (speed 6.2+), which includes many generated two-handers.
                if (best != null && Inventory.RemoveItem(best))
                    Inventory.AddItem(slot, best);
            }
        }

        /// <summary>
        /// Bots have every line at their level by design, more than a player's spec points allow. The
        /// player check would respec them on every load (and log a warning per bot); they keep their lines.
        /// </summary>
        public override int VerifySpecPoints() => 0;

        /// <summary>Autonomous bots keep a real character row: level, money, specs, inventory.</summary>
        protected override bool PersistsToDatabase => IsAutonomous && AutoBot != null;

        /// <summary>
        /// Saves the game makes on its own (level-up and the like) go to the background writer: with
        /// thousands of bots levelling, saving on the game loop cost a second every 30 s.
        /// </summary>
        /// <summary>
        /// The bot's own list spells (worked out by its brain): the game reads these to start reuse timers
        /// after a cast, and the player list, built through shared spell line state, came out empty or
        /// wrong for bots - Boon from Eir (15 minute reuse) was cast back to back.
        /// </summary>
        public override List<(SpellLine, List<Skill>)> GetAllUsableListSpells(bool update = false)
        {
            List<(SpellLine, List<Skill>)> own = Brain?.UsableListSpells;
            return own is { Count: > 0 } ? own : base.GetAllUsableListSpells(update);
        }

        public override void SaveIntoDatabase()
        {
            if (PersistsToDatabase && BotWrites.InBackground && !BotWrites.OnWriterThread)
            {
                AutoBotManager.SaveCharacter(this);
                return;
            }
            base.SaveIntoDatabase();
        }

        /// <summary>A new body or corrected restore position must be saved once the bot enters the world.</summary>
        internal bool NeedsFirstSave { get; set; }

        /// <summary>
        /// A bot loaded from its saved character: it keeps its stats, specs, money and inventory. Specs
        /// follow the level as always; armour is only made if it has none (an older bot, or lost items).
        /// </summary>
        internal void RestoreBody()
        {
            RaiseSpecsToLevel();
            RefreshSpecDependantSkills(false);

            Health = MaxHealth;
            eInventorySlot[] armour = { eInventorySlot.HeadArmor, eInventorySlot.HandsArmor, eInventorySlot.FeetArmor,
                eInventorySlot.TorsoArmor, eInventorySlot.LegsArmor, eInventorySlot.ArmsArmor };
            if (armour.All(slot => Inventory.GetItem(slot) == null))
                GenerateGear();
            EquipBestWeapons();
            EnsureTravelInstrument();

            if (Inventory.GetItem(eInventorySlot.RightHandWeapon) != null)
                SwitchWeapon(eActiveWeaponSlot.Standard);
            else if (Inventory.GetItem(eInventorySlot.TwoHandWeapon) != null)
                SwitchWeapon(eActiveWeaponSlot.TwoHanded);

            Health = MaxHealth;
            Mana = MaxMana;
            Endurance = MaxEndurance;
        }

        /// <summary>Gives the bot the owner's level and a fresh set of gear and specs.</summary>
        internal void BuildBody(byte level)
        {
            Level = level;
            ChangeClass((eCharacterClass) Profile.ClassId);

            // ChangeClass maxes every line at 50; keep bots to what a player of this level could have.
            RaiseSpecsToLevel();

            ApplyCharacterStatGrowth();
            RefreshSpecDependantSkills(false);

            // The player inventory refuses every move while dead ("You can't change your inventory when
            // dead!"), and a fresh body has no health yet; give it some before equipping.
            Health = MaxHealth;
            EquipBestWeapons();
            EnsureTravelInstrument();

            if (Inventory.GetItem(eInventorySlot.RightHandWeapon) != null)
                SwitchWeapon(eActiveWeaponSlot.Standard);
            else if (Inventory.GetItem(eInventorySlot.TwoHandWeapon) != null)
                SwitchWeapon(eActiveWeaponSlot.TwoHanded);

            Health = MaxHealth;
            Mana = MaxMana;
            Endurance = MaxEndurance;
        }
    }

    public static class BotRoles
    {
        public static BotRole DefaultRole(eCharacterClass characterClass)
        {
            switch (characterClass)
            {
                case eCharacterClass.Armsman:
                case eCharacterClass.Paladin:
                case eCharacterClass.Warrior:
                case eCharacterClass.Hero:
                    return BotRole.Tank;

                case eCharacterClass.Cleric:
                case eCharacterClass.Friar:
                case eCharacterClass.Healer:
                case eCharacterClass.Shaman:
                case eCharacterClass.Druid:
                case eCharacterClass.Bard:
                    return BotRole.Healer;

                case eCharacterClass.Wizard:
                case eCharacterClass.Theurgist:
                case eCharacterClass.Cabalist:
                case eCharacterClass.Sorcerer:
                case eCharacterClass.Necromancer:
                case eCharacterClass.Runemaster:
                case eCharacterClass.Spiritmaster:
                case eCharacterClass.Bonedancer:
                case eCharacterClass.Eldritch:
                case eCharacterClass.Enchanter:
                case eCharacterClass.Mentalist:
                case eCharacterClass.Animist:
                    return BotRole.Caster;

                case eCharacterClass.Scout:
                case eCharacterClass.Hunter:
                case eCharacterClass.Ranger:
                    return BotRole.Archer;

                default:
                    return BotRole.Melee;
            }
        }

        /// <summary>The realm a class belongs to, or None for base/unknown classes.</summary>
        public static eRealm RealmOf(eCharacterClass characterClass)
        {
            ICharacterClass info = ScriptMgr.FindCharacterClass((int) characterClass);
            if (info == null || info.EligibleRaces == null || info.EligibleRaces.Count == 0)
                return eRealm.None;
            return info.EligibleRaces.First().Realm;
        }

        /// <summary>Advanced classes a bot can be, for one realm.</summary>
        public static eCharacterClass[] Playable(eRealm realm)
        {
            return Enum.GetValues<eCharacterClass>()
                .Where(c => !Excluded.Contains(c) && RealmOf(c) == realm)
                .OrderBy(c => c.ToString())
                .ToArray();
        }

        private static readonly eCharacterClass[] Excluded =
        {
            eCharacterClass.Unknown,
            eCharacterClass.Vampiir, eCharacterClass.Warlock, eCharacterClass.Heretic, eCharacterClass.Valkyrie,
            eCharacterClass.MaulerAlb, eCharacterClass.MaulerMid, eCharacterClass.MaulerHib, eCharacterClass.Bainshee,
            eCharacterClass.Mage, eCharacterClass.Disciple, eCharacterClass.Viking, eCharacterClass.Magician,
            eCharacterClass.Guardian, eCharacterClass.Forester, eCharacterClass.Mystic, eCharacterClass.Stalker,
            eCharacterClass.Elementalist, eCharacterClass.Fighter, eCharacterClass.AlbionRogue, eCharacterClass.Acolyte,
            eCharacterClass.MidgardRogue, eCharacterClass.Naturalist, eCharacterClass.Seer,
        };
    }
}
