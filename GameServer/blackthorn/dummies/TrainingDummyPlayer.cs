using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DOL.Database;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.Realm;
using BlackthornLauncher;

namespace DOL.GS
{
    public enum DummyArmor
    {
        Cloth,
        Leather,
        Studded,
        Chain,
        Plate,
        Reinforced,
        Scale
    }

    /// <summary>
    /// A training dummy that is a real player: a <see cref="FakePlayer"/> of a class that wears the chosen
    /// armour, with a generated suit, capped stats (the max-stat table every fake player reads) and the
    /// class's own specs and defensive abilities. So melee, styles, poisons and spells hit it exactly as
    /// they hit a player of that armour. It never moves, fights back or dies: a killing blow refills it and
    /// tells the attacker how long the kill took, and 10 seconds without damage resets it.
    /// Only players (and their pets) can attack it, whatever its realm.
    /// </summary>
    public class TrainingDummyPlayer : FakePlayer
    {
        private const int IDLE_RESET_MS = 10000;

        /// <summary>Default classes for the armor presets.</summary>
        public static readonly IReadOnlyDictionary<DummyArmor, (eCharacterClass characterClass, eObjectType armor)> Classes =
            new Dictionary<DummyArmor, (eCharacterClass, eObjectType)>
            {
                { DummyArmor.Cloth, (eCharacterClass.Wizard, eObjectType.Cloth) },
                { DummyArmor.Leather, (eCharacterClass.Infiltrator, eObjectType.Leather) },
                { DummyArmor.Studded, (eCharacterClass.Scout, eObjectType.Studded) },
                { DummyArmor.Chain, (eCharacterClass.Mercenary, eObjectType.Chain) },
                { DummyArmor.Plate, (eCharacterClass.Armsman, eObjectType.Plate) },
                { DummyArmor.Reinforced, (eCharacterClass.Ranger, eObjectType.Reinforced) },
                { DummyArmor.Scale, (eCharacterClass.Hero, eObjectType.Scale) },
            };

        private static readonly eInventorySlot[] ArmorSlots =
        {
            eInventorySlot.HeadArmor, eInventorySlot.TorsoArmor, eInventorySlot.ArmsArmor,
            eInventorySlot.HandsArmor, eInventorySlot.LegsArmor, eInventorySlot.FeetArmor
        };

        private ECSGameTimer _idleTimer;
        private GamePlayer _attacker;
        private long _fightStart;
        private long _lastHit;
        private long _damage;
        private int _hits;
        private int _kills;
        private bool _defeated;
        private bool _deleted;

        public TrainingDummyPlayer(GameClient client, DbCoreCharacter dbChar, DummyArmor armor) : base(client, dbChar)
        {
            Armor = armor;
        }

        public DummyArmor Armor { get; private set; }

        public override bool Interact(GamePlayer player)
        {
            if (!CanConfigure(player) || !base.Interact(player))
                return false;

            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (!string.IsNullOrEmpty(token) && BlackthornWebSocket.HasActiveLauncherConnection(token))
                BlackthornWebSocket.PushOpenWindow(token, new WebSocketMessageDto_OpenWindow { WindowName = "TrainingDummy", Scale = 100 },
                    new { dummyId = InternalID, forceShow = true });
            else
                ShowMenu(player);
            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (source is not GamePlayer player || !CanConfigure(player) || string.IsNullOrWhiteSpace(text))
                return false;

            text = text.Trim();
            if (text.Equals("armor", StringComparison.OrdinalIgnoreCase))
            {
                Reply(player, "Choose my armor (my class will stay the same):\n" +
                    "[armor cloth] [armor leather] [armor studded] [armor chain] [armor plate] [armor reinforced] [armor scale]");
                return true;
            }

            if (text.Equals("class", StringComparison.OrdinalIgnoreCase))
            {
                Reply(player, "Choose a realm for the class list: [Albion] [Midgard] [Hibernia]");
                return true;
            }

            if (Enum.TryParse(text, true, out eRealm realm) && realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia)
            {
                StringBuilder menu = new("Choose my class (I will equip its usual armor):\n");
                foreach (eCharacterClass id in Enum.GetValues<eCharacterClass>())
                {
                    if (id == eCharacterClass.Unknown)
                        continue;
                    ICharacterClass info = ScriptMgr.FindCharacterClass((int)id);
                    if (info?.HasAdvancedFromBaseClass() == true && info.EligibleRaces.Count > 0 && info.EligibleRaces[0].Realm == realm)
                        menu.Append("[class ").Append(id).Append("] ");
                }
                Reply(player, menu.ToString());
                return true;
            }

            if (!TryConfigure(player, text, out string error))
            {
                Reply(player, error);
                return false;
            }
            ShowMenu(player);
            return true;
        }

        public int ResetRemainingMs => _damage > 0 ? (int)Math.Max(0, IDLE_RESET_MS - (GameLoop.GameLoopTime - _lastHit)) : 0;
        public long PracticeDamage => _damage;
        public int PracticeHits => _hits;
        public int PracticeKills => _kills;
        public double PracticeDps => _damage / Math.Max(1, (_lastHit - _fightStart) / 1000.0);

        public bool TryConfigure(GamePlayer player, string text, out string error)
        {
            error = "Choose a valid armor, class, or reset action.";
            if (!CanConfigure(player))
            {
                error = "Move closer to this dummy to change its settings.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(text))
                return false;
            text = text.Trim();
            eCharacterClass selectedClass = (eCharacterClass)CharacterClass.ID;
            DummyArmor selectedArmor = Armor;
            if (text.StartsWith("armor ", StringComparison.OrdinalIgnoreCase))
            {
                if (!Enum.TryParse(text[6..], true, out selectedArmor) || !Enum.IsDefined(selectedArmor))
                    return false;
            }
            else if (text.StartsWith("class ", StringComparison.OrdinalIgnoreCase))
            {
                if (!Enum.TryParse(text[6..], true, out selectedClass) || !Enum.IsDefined(selectedClass) || selectedClass == eCharacterClass.Unknown)
                    return false;
                ICharacterClass info = ScriptMgr.FindCharacterClass((int)selectedClass);
                if (info?.HasAdvancedFromBaseClass() != true || info.EligibleRaces.Count == 0)
                    return false;
                eObjectType armorType = LootGeneratorUniqueItem.GetArmorType(info.EligibleRaces[0].Realm, selectedClass, Level);
                selectedArmor = ArmorForType(armorType);
            }
            else if (!text.Equals("reset", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (_damage > 0 && GameLoop.GameLoopTime - _lastHit <= IDLE_RESET_MS)
            {
                error = "A practice fight is in progress. Stop attacking for 10 seconds before changing or resetting me.";
                return false;
            }

            if (text.Equals("reset", StringComparison.OrdinalIgnoreCase))
            {
                ResetFight();
                _kills = 0;
            }
            else
                ConfigureProfile(selectedClass, selectedArmor);
            error = null;
            return true;
        }

        private bool CanConfigure(GamePlayer player) =>
            !_deleted && ObjectState == eObjectState.Active && player?.IsAlive == true && IsWithinRadius(player, InteractDistance);

        private void ShowMenu(GamePlayer player) => Reply(player,
            $"{Describe()}\n\nChange my [armor] or [class], or [reset] my practice results.\n" +
            "Changes apply to this dummy for everyone. Leave me idle for 10 seconds after a fight before making changes.");

        private static void Reply(GamePlayer player, string message) =>
            player.Out.SendMessage(message, eChatType.CT_Merchant, eChatLoc.CL_PopupWindow);

        private static DummyArmor ArmorForType(eObjectType type) => type switch
        {
            eObjectType.Leather => DummyArmor.Leather,
            eObjectType.Studded => DummyArmor.Studded,
            eObjectType.Chain => DummyArmor.Chain,
            eObjectType.Plate => DummyArmor.Plate,
            eObjectType.Reinforced => DummyArmor.Reinforced,
            eObjectType.Scale => DummyArmor.Scale,
            _ => DummyArmor.Cloth
        };

        private void ConfigureProfile(eCharacterClass characterClass, DummyArmor armor)
        {
            ResetFight();
            _kills = 0;
            SpellQueue.Clear();
            attackComponent.StopAttack();
            RemoveAllAbilities();
            RemoveAllSpecs();
            RemoveAllSpellLines();
            SetCharacterClass((int)characterClass);
            PlayerRace race = CharacterClass.EligibleRaces[0];
            Race = (short)race.ID;
            Realm = race.Realm;
            Client.Account.Realm = (int)race.Realm;
            Model = (ushort)race.GetModel(eGender.Male);
            DBCharacter.CreationModel = Model;
            SetGrownStats(DBCharacter, CharacterClass, race, Level);
            int[] stats = { DBCharacter.Strength, DBCharacter.Dexterity, DBCharacter.Constitution, DBCharacter.Quickness,
                DBCharacter.Intelligence, DBCharacter.Piety, DBCharacter.Empathy, DBCharacter.Charisma };
            for (int i = 0; i < stats.Length; i++)
            {
                eStat stat = (eStat)((int)eStat._First + i);
                ChangeBaseStat(stat, (short)(stats[i] - GetBaseStat(stat)));
            }
            LoadClassSpecializations(false);
            foreach (Specialization spec in GetSpecList())
                spec.Level = Level;
            RefreshSpecDependantSkills(false);
            foreach (eInventorySlot slot in ArmorSlots)
                Inventory.RemoveItemWithoutDbDeletion(Inventory.GetItem(slot));
            Inventory.RemoveItemWithoutDbDeletion(Inventory.GetItem(eInventorySlot.Neck));
            Inventory.RemoveItemWithoutDbDeletion(Inventory.GetItem(eInventorySlot.Cloak));
            Armor = armor;
            GuildName = $"Training Dummy ({CharacterClass.Name})";
            EquipArmor(Classes[armor].armor);
            ResetFight();
            foreach (GamePlayer observer in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (observer == this)
                    continue;
                observer.Out.SendObjectRemove(this);
                observer.Out.SendPlayerCreate(this);
                observer.Out.SendLivingEquipmentUpdate(this);
                if (observer.TargetObject == this)
                    observer.Out.SendChangeTarget(this);
            }
        }

        public static IEnumerable<TrainingDummyPlayer> All =>
            FakePlayerService.FakePlayers.OfType<TrainingDummyPlayer>()
                .Concat(ClientService.Instance.FakeClientsToAddToWorld.Select(c => c.Player).OfType<TrainingDummyPlayer>());

        /// <summary>Creates a dummy at a spot; it enters the world on the next client service tick.</summary>
        public static TrainingDummyPlayer Spawn(DummyArmor armor, int level, ushort region, int x, int y, int z, ushort heading)
        {
            level = Math.Clamp(level, 1, 50);
            (eCharacterClass characterClass, eObjectType armorType) = Classes[armor];
            ICharacterClass classInfo = ScriptMgr.FindCharacterClass((int) characterClass);
            PlayerRace race = classInfo.EligibleRaces[0];
            string accountName = $"dummy_{Guid.NewGuid():N}"[..20];

            DbAccount account = new()
            {
                Name = accountName,
                Password = "dummy",
                PrivLevel = 1,
                Realm = (int) race.Realm,
                Language = "EN",
                CreationDate = DateTime.UtcNow,
                LastLogin = DateTime.UtcNow
            };

            DbCoreCharacter character = new()
            {
                Name = UniqueName($"{armor}dummy"),
                AccountName = accountName,
                Xpos = x,
                Ypos = y,
                Zpos = z,
                Direction = heading,
                Region = region,
                Realm = (int) race.Realm,
                Race = (int) race.ID,
                Gender = 0, // the character table stores 0 for male
                CreationModel = (ushort) race.GetModel(eGender.Male),
                CurrentModel = (ushort) race.GetModel(eGender.Male),
                GuildID = string.Empty,
                Level = level,
                Class = (int) characterClass,
                MaxSpeed = 0,
                LastPlayed = DateTime.UtcNow,
                CreationDate = DateTime.UtcNow
            };
            SetGrownStats(character, classInfo, race, level);
            account.Characters = new[] { character };

            FakeClient fakeClient = new();
            fakeClient.Version = GameClient.eClientVersion.Version1127;
            fakeClient.ClientType = GameClient.eClientType.LabyrinthOfTheMinotaur;
            fakeClient.Account = account;
            fakeClient.Out = new DummyPacketLib { Capture = false };
            fakeClient.OnConnect(GameServer.Instance.GetNewSessionId());

            TrainingDummyPlayer dummy = new(fakeClient, character, armor);
            fakeClient.Player = dummy;
            dummy.LoadFromDatabase(character);
            dummy.SetCharacterClass((int) characterClass);
            dummy.Realm = race.Realm;
            dummy.Level = (byte) level;
            dummy.LoadClassSpecializations(false);
            foreach (Specialization spec in dummy.GetSpecList())
            {
                if (spec != null)
                    spec.Level = level;
            }
            dummy.RefreshSpecDependantSkills(false);
            dummy.GuildName = $"Training Dummy ({classInfo.Name})";
            dummy.EquipArmor(armorType);
            dummy.Health = dummy.MaxHealth;
            dummy.Mana = dummy.MaxMana;
            dummy.Endurance = dummy.MaxEndurance;

            ClientService.Instance.FakeClientsToAddToWorld.Add(fakeClient);
            return dummy;
        }

        /// <summary>
        /// The base stats a real character of this level has: 30 creation points (+10 to each of the class's
        /// three stats), then from level 6 +1 primary every level, +1 secondary every 2nd, +1 tertiary every 3rd.
        /// </summary>
        private static void SetGrownStats(DbCoreCharacter character, ICharacterClass classInfo, PlayerRace race, int level)
        {
            Dictionary<eStat, int> start = GlobalConstants.STARTING_STATS_DICT[race.ID];
            int levels = Math.Max(0, level - 5);

            int Stat(eStat stat)
            {
                int value = start.TryGetValue(stat, out int v) ? v : 60;
                if (stat == classInfo.PrimaryStat)
                    value += 10 + levels;
                else if (stat == classInfo.SecondaryStat)
                    value += 10 + (levels + 1) / 2;
                else if (stat == classInfo.TertiaryStat)
                    value += 10 + (levels + 2) / 3;
                return value;
            }

            character.Strength = Stat(eStat.STR);
            character.Dexterity = Stat(eStat.DEX);
            character.Constitution = Stat(eStat.CON);
            character.Quickness = Stat(eStat.QUI);
            character.Intelligence = Stat(eStat.INT);
            character.Piety = Stat(eStat.PIE);
            character.Empathy = Stat(eStat.EMP);
            character.Charisma = Stat(eStat.CHR);
            character.StoreBaseStats(character.Strength, character.Dexterity, character.Constitution, character.Quickness,
                character.Intelligence, character.Piety, character.Empathy, character.Charisma);
        }

        private static string UniqueName(string baseName)
        {
            HashSet<string> taken = All.Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string name = baseName;
            for (int i = 2; taken.Contains(name) || DOLDB<DbCoreCharacter>.SelectObject(DB.Column("Name").IsEqualTo(name)) != null; i++)
                name = $"{baseName}{i}";
            return char.ToUpperInvariant(name[0]) + name[1..];
        }

        /// <summary>A full generated suit of the armour type, plus necklace and cloak. No weapons, so no parry or block.</summary>
        private void EquipArmor(eObjectType armorType)
        {
            eCharacterClass characterClass = (eCharacterClass) CharacterClass.ID;
            foreach (eInventorySlot slot in ArmorSlots)
                Wear(new GeneratedUniqueItem(Realm, characterClass, Level, armorType, slot), slot);
            Wear(new GeneratedUniqueItem(Realm, characterClass, Level, eObjectType.Magical, eInventorySlot.Neck), eInventorySlot.Neck);
            Wear(new GeneratedUniqueItem(Realm, characterClass, Level, eObjectType.Magical, eInventorySlot.Cloak), eInventorySlot.Cloak);
        }

        private void Wear(GeneratedUniqueItem item, eInventorySlot slot)
        {
            // In memory only: the dummy is never saved, so its items need no database row.
            item.IsTradable = false;
            item.Quality = 100;
            Inventory.AddItemWithoutDbAddition(slot, GameInventoryItem.Create<DbItemUnique>(item));
        }

        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
                return false;

            // No self buffs: a dummy is measured bare, as its armour and stats make it.
            SpellQueue.Clear();
            _idleTimer ??= new ECSGameTimer(this, CheckIdle, 1000);
            return true;
        }

        public override void Delete()
        {
            if (_deleted)
                return;

            _deleted = true;
            _idleTimer?.Stop();
            _idleTimer = null;
            ClientService.Instance.FakeClientsToAddToWorld.Remove(Client);
            FakePlayerService.Remove(this);
            base.Delete();

            // OnConnect posts registration. Post cleanup after it, including when a queued
            // dummy is deleted before its first tick. Normal disconnect saves an account.
            ClientService.Instance.Post(client =>
            {
                ClientService.Instance.OnClientDisconnect(client);
                client.SessionId.Dispose();
            }, Client);
        }

        // Natural regeneration would change the health pool being measured mid-fight.
        public override void StartHealthRegeneration() { }

        public override void Die(GameObject killer)
        {
            // Let the normal damage path apply modifiers and publish damage events, but
            // never run player death rewards, release timers, or the fake-player revive.
            _defeated = true;
            Health = MaxHealth;
        }

        public override void TakeDamage(GameObject source, eDamageType damageType, int damageAmount, int criticalAmount)
        {
            GamePlayer attacker = source switch
            {
                GamePlayer p => p,
                GameNPC { Brain: AI.Brain.IControlledBrain brain } => brain.GetPlayerOwner(),
                _ => null
            };

            int healthBefore = Health;
            _defeated = false;
            base.TakeDamage(source, damageType, damageAmount, criticalAmount);
            int damageTaken = _defeated ? healthBefore : Math.Max(0, healthBefore - Health);
            if (attacker != null && damageTaken > 0)
            {
                if (_damage == 0)
                    _fightStart = GameLoop.GameLoopTime;
                _attacker = attacker;
                _lastHit = GameLoop.GameLoopTime;
                _hits++;
                _damage += damageTaken;
            }

            if (_defeated)
            {
                _kills++;
                Report("down");
                ResetFight();
            }
        }

        private int CheckIdle(ECSGameTimer timer)
        {
            if (_damage > 0 && GameLoop.GameLoopTime - _lastHit > IDLE_RESET_MS)
            {
                Report("left alone");
                ResetFight();
            }

            return 1000;
        }

        private void ResetFight()
        {
            _damage = 0;
            _hits = 0;
            _fightStart = 0;
            _lastHit = 0;
            _attacker = null;
            effectListComponent.CancelAll();
            Health = MaxHealth;
            Mana = MaxMana;
            Endurance = MaxEndurance;
        }

        /// <summary>One line to the attacker: time, damage and DPS of the fight so far.</summary>
        private void Report(string outcome)
        {
            if (_attacker?.Client == null || _hits == 0)
                return;

            double seconds = Math.Max(0.001, (_lastHit - _fightStart) / 1000.0);
            string time = _hits > 1 ? $" in {seconds:0.0}s, {_damage / seconds:0} DPS" : string.Empty;
            _attacker.Out.SendMessage(
                $"[Dummy] {Name} {outcome} after {_damage} damage from {_hits} hits{time}. {Describe()}" +
                (outcome == "down" ? $" Kill #{_kills}." : string.Empty),
                eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        /// <summary>The armour, AF and absorb of the torso, and health: what a hit has to get through.</summary>
        public string Describe()
        {
            return $"{Armor} {CharacterClass.Name} lvl {Level}: AF {GetArmorAF(eArmorSlot.TORSO):0}, ABS {GetArmorAbsorb(eArmorSlot.TORSO) * 100:0}%, {MaxHealth} HP.";
        }

        public override System.Collections.IList GetExamineMessages(GamePlayer player)
        {
            System.Collections.IList list = base.GetExamineMessages(player);
            list.Add($"Training dummy: {Describe()} Kills so far: {_kills}.");
            return list;
        }

        /// <summary>
        /// Attack rule for dummies, checked before realm rules: players and their pets may attack one,
        /// nothing else may (guards, mobs, autobots and autobot pets leave it alone), and a dummy never attacks.
        /// Returns null when neither side is a dummy.
        /// </summary>
        public static bool? IsAllowedToAttack(GameLiving attacker, GameLiving defender)
        {
            if (attacker is TrainingDummyPlayer)
                return false;
            if (defender is not TrainingDummyPlayer)
                return null;

            GamePlayer player = attacker as GamePlayer
                ?? (attacker is GameNPC npc && npc.Brain is AI.Brain.IControlledBrain brain ? brain.GetPlayerOwner() : null);
            return player != null && player is not Bots.BotPlayer { IsAutonomous: true };
        }
    }
}
