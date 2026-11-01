
using Blackthorn.GS;
using Discord;
using DOL.AI;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.Effects;
using DOL.GS.Friends;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.Network;
using log4net;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

namespace DOL.GS.Commands
{
    [Cmd(
        "&fake",
        ePrivLevel.Admin,
        "fake.",
        "fake"
        )]
    public class FakePlayerCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer clientPlayer = client.Player;
            clientPlayer.Say($"args.Length {args.Length}");
            
            if (args.Length >= 2 && (args[1] == "remove" || args[1] == "delete"))
            {
                GamePlayer targetPlayer = client.Player.TargetObject as GamePlayer;
                if (targetPlayer is BotFakePlayer bot)
                {
                    GameClient botClient = bot.Client;
                    bot.Delete();

                    // OnConnect registers asynchronously, so finish the client cleanup after any
                    // pending registration has run, including when the bot never entered the world.
                    if (botClient != null)
                    {
                        ClientService.Instance.Post(clientToDisconnect =>
                        {
                            ClientService.Instance.OnClientDisconnect(clientToDisconnect);
                            clientToDisconnect.SessionId?.Dispose();
                        }, botClient);
                    }
                }
                else if (targetPlayer is FakePlayer fakep)
                {
                    FakePlayerService.FakePlayers.Remove(fakep);
                }
                return;
            }
            
            if (args.Length >= 2 && args[1] == "bot")
            {
                BotFakePlayer.CreateBot(client.Player);
                clientPlayer.Say("Created BotFakePlayer!");
                return;
            }
            
            FakePlayer.Create(client.Player);
        }
    }
    public class FakeClient : GameClient
    {
        public FakeClient() : base(null)
        {
        }
        public override eClientState ClientState { get => eClientState.Playing; }

        public override void Receive()
        {

        }
        public override long PingTime
        {
            get
            {
                return GameLoop.GameLoopTime;
            }
        }
        public override long UdpPingTime
        {
            get
            {
                return GameLoop.GameLoopTime;
            }
        }
         
    }

    public class FakePlayer : BTPlayer
    {
        public static Dictionary<eCharacterClass, eRealm> classXRealm = new Dictionary<eCharacterClass, eRealm>()
        {
            { eCharacterClass.Armsman, eRealm.Albion },
            { eCharacterClass.Infiltrator, eRealm.Albion },
            { eCharacterClass.Wizard, eRealm.Albion },
            { eCharacterClass.Cabalist, eRealm.Albion },
            { eCharacterClass.Sorcerer, eRealm.Albion },
            { eCharacterClass.Scout, eRealm.Albion },

            { eCharacterClass.Warrior, eRealm.Midgard },
            { eCharacterClass.Shadowblade, eRealm.Midgard },
            { eCharacterClass.Runemaster, eRealm.Midgard },
            { eCharacterClass.Spiritmaster, eRealm.Midgard },
            { eCharacterClass.Berserker, eRealm.Midgard },
            { eCharacterClass.Hunter, eRealm.Midgard },
            { eCharacterClass.Healer, eRealm.Midgard },
            { eCharacterClass.Shaman, eRealm.Midgard },


            { eCharacterClass.Hero, eRealm.Hibernia },
            { eCharacterClass.Nightshade, eRealm.Hibernia },
            { eCharacterClass.Enchanter, eRealm.Hibernia },
            { eCharacterClass.Druid, eRealm.Hibernia },
            { eCharacterClass.Warden, eRealm.Hibernia },
            { eCharacterClass.Ranger, eRealm.Hibernia },

        };
        public FakePlayer(GameClient client, DbCoreCharacter dbChar) : base(client, dbChar)
        {
        }

        private string m_fakeGuildName;

        /// <summary>
        /// A fake player belongs to no real guild, so it carries a pretend guild name instead of
        /// the base class's guild-backed value.
        /// </summary>
        public override string GuildName
        {
            get => string.IsNullOrEmpty(m_fakeGuildName) ? base.GuildName : m_fakeGuildName;
            set => m_fakeGuildName = value;
        }

        /// <summary>Whether this fake player reads stats from the max-stat table instead of its gear.</summary>
        public virtual bool UsesMaxStats => true;

        /// <summary>Fake players live in memory only, unless a subclass keeps a real character row (autonomous bots).</summary>
        protected virtual bool PersistsToDatabase => false;

        /// <summary>Autonomous bots drive their own spell selection and do not use the fake-player spell queue.</summary>
        protected virtual bool UsesFakePlayerSpellQueue => true;

        public override void SaveIntoDatabase()
        {
            if (PersistsToDatabase)
                base.SaveIntoDatabase();
        }
        public void OnRez(PerformanceMeasurer measure)
        {
            if (!UsesFakePlayerSpellQueue)
            {
                // BotPlayer inherits this fake-player hook, but its BotBrain owns spell casting.
                // Clear any entries left by an older world entry before returning so the inherited
                // queue cannot retain Spell/SpellLine objects across region changes.
                SpellQueue.Clear();
                SpellQueue.TrimExcess();
                return;
            }

            measure?.Start("GetAllUsableListSpells");
            foreach (var tuple in this.GetAllUsableListSpells(true))
            {
                foreach (var aa in tuple.Item2)
                {
                    if (aa is Spell spell)
                    {
                        if ((spell.Target == eSpellTarget.SELF || spell.Target == eSpellTarget.REALM) && spell.Duration > 300)
                        {
                            SpellQueue.Add(new Tuple<Spell, SpellLine>(spell, tuple.Item1));
                        }
                    }
                }
            }
            measure?.End("GetAllUsableListSpells");
            measure?.Start("GetAllUsableSkills");
            foreach (var tuple in this.GetAllUsableSkills(true))
            {
                if (tuple.Item1 is Spell spell)
                {
                    if ((spell.Target == eSpellTarget.SELF || spell.Target == eSpellTarget.REALM) && spell.Duration > 300)
                    {
                        SpellQueue.Add(new Tuple<Spell, SpellLine>(spell, tuple.Item2 as SpellLine));
                    }
                }

            }
            measure?.End("GetAllUsableSkills");
        }
        public override bool AddToWorld()
        {
            if  (base.AddToWorld())
            {
                OnRez(null);
                
                return true;
            }
            return false;
        }

        static Dictionary<eRealm, string> RANDOM_NAMES = new();
        public override void Die(GameObject killer)
        {
            this.TempProperties.SetProperty("DEAD_TIME", GameLoop.GameLoopTime);
            base.Die(killer);
            this.UpdateFake();
        }

        public List<Tuple<Spell, SpellLine>> SpellQueue = new List<Tuple<Spell, SpellLine>>();
        public void UpdateFake()
        {
            this.Mana = this.MaxMana;
            if (Health == 0)
            {
                StateFlags |= DOL.GS.PacketHandler.Client.v168.PlayerPositionUpdateHandler.StateFlags.DEAD;
            }
            else
            {
                StateFlags &= ~DOL.GS.PacketHandler.Client.v168.PlayerPositionUpdateHandler.StateFlags.DEAD;
            }

            if (SpellQueue.Count > 0)
            {
                var tuple = SpellQueue[0];
                this.castingComponent.RequestCastSpell(tuple.Item1, tuple.Item2, null, this);
                SpellQueue.RemoveAt(0);
            }

            LastPositionUpdatePacketReceivedTime = GameLoop.GameLoopTime;
            OnPositionUpdateFromPacket(new(X, Y, Z));
        }
         
        public static void Create(GameLiving living)
        {
            return;

            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>("geshi");
            // DbCoreCharacter character = GameServer.Database.FindObjectByKey<DbCoreCharacter>("bc551aef-5c8b-4cd1-8400-5d2a79724271");
            DbCoreCharacter character = new DbCoreCharacter()
            {
                
            };
            character.Name = living.Name;
            character.Xpos = living.X;
            character.Ypos = living.Y;
            character.Zpos = living.Z;
            character.Region = living.CurrentRegionID;
           // character.Realm = 1;
            character.GuildID = "";
            //character.Name = living.Name;
            character.Level = living.Level;

            FakeClient fakeClient = new FakeClient();
            SessionId sessionId = GameServer.Instance.GetNewSessionId();
            fakeClient.Version = GameClient.eClientVersion.Version1127;
            fakeClient.ClientType = GameClient.eClientType.LabyrinthOfTheMinotaur;
            fakeClient.Account = account;
            fakeClient.Out = new DummyPacketLib { Capture = false };
            fakeClient.OnConnect(sessionId);

            FakePlayer player = new FakePlayer(fakeClient, character);
            fakeClient.Player = player;
            if (living is FakePlayerGuardian guardian)
            {
                player.Guardian = guardian;
            }
            foreach (eProperty property in Enum.GetValues(typeof(eProperty)))
            {
                int value = 0;
                if (property >= eProperty.Stat_First && property <= eProperty.Stat_Last)
                {
                    value = 500;
                }
                if (property >= eProperty.Resist_First && property <= eProperty.Resist_Last)
                {
                    value = 50;
                }
                if (property >= eProperty.Skill_First && property <= eProperty.Skill_Last)
                {
                    value = 50;
                }

                if (property == eProperty.MaxHealth)
                {
                    value = 200;
                }
                player.ItemBonus[property] = value;
            }
            player.Health = player.MaxHealth;
            player.Mana = player.MaxMana;
            player.Endurance = player.MaxEndurance;

            player.LoadFromDatabase(character);
            //    ClientService.OnClientConnect(fakeClient);


            var options = classXRealm.Where(A => A.Value == living.Realm).ToList();
            options.Shuffle();
            var clss = options.FirstOrDefault();
            player.ChangeClass(clss.Key);

            ClientService.Instance.FakeClientsToAddToWorld.Add(fakeClient);

          
            /*
            if (!RANDOM_NAMES.ContainsKey(player.Realm))
            {
                var realmNames = WorldMgr.GetNPCsByType(typeof(GameNPC), player.Realm).Where(a => a.GetType().FullName == "DOL.GS.GameNPC").Select(a => a.Name).Take(200).ToList();
                RANDOM_NAMES = WorldMgr.GetNPCsByType(typeof(GameNPC), eRealm.Albion).Select(a => a.Name).Take(100).ToList();

            }
            player.Name = RANDOM_NAMES.OrderBy(A => System.Guid.NewGuid()).First();*/


        }
        public FakePlayerGuardian Guardian
        {
            get;
            set;
        }
        public void ChangeClass(eCharacterClass classs)
        {
            this.SetCharacterClass((int)classs);

            var randomRace = this.CharacterClass.EligibleRaces.OrderBy(a => System.Guid.NewGuid().ToString()).FirstOrDefault();

            this.Model = (ushort)randomRace.GetModel(Util.Chance(50) ? eGender.Male : eGender.Female);
            this.Race = (short)randomRace.ID;

            foreach (var kvp in GlobalConstants.STARTING_STATS_DICT[(eRace)this.Race])
            {
                this.ChangeBaseStat(kvp.Key, (short)kvp.Value);
            }
            this.LoadClassSpecializations(false);
            this.Realm = randomRace.Realm;
            
            // Set all specializations to max level
            foreach (var spec in this.GetSpecList())
            {
                if (spec != null)
                {
                    spec.Level = Math.Max((byte)50, this.Level);
                }
            }
            
            GenerateGear();
        }

        /// <summary>
        /// Replaces the fake player's gear with a fresh generated set for its class and level: armour,
        /// necklace and cloak are equipped, weapons go to the backpack. Old equipment moves to the backpack.
        /// </summary>
        public void GenerateGear()
        {
            List<eInventorySlot> bodySlots = new List<eInventorySlot>();
            bodySlots.Add(eInventorySlot.ArmsArmor);
            bodySlots.Add(eInventorySlot.FeetArmor);
            bodySlots.Add(eInventorySlot.HandsArmor);
            bodySlots.Add(eInventorySlot.HeadArmor);
            bodySlots.Add(eInventorySlot.LegsArmor);
            bodySlots.Add(eInventorySlot.TorsoArmor);

            foreach (var item in this.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {   

                this.Inventory.RemoveItem(item);
            }
            foreach (var item in this.Inventory.EquippedItems)
            {
                this.Inventory.MoveItem((eInventorySlot)item.SlotPosition, eInventorySlot.FirstEmptyBackpack, item.Count);
            }

            eRealm realm = this.Realm;
            eCharacterClass charclass = (eCharacterClass)this.CharacterClass.ID;
            eObjectType armorType = LootGeneratorUniqueItem.GetArmorType(realm, charclass, (byte)(this.Level));
            List<DbInventoryItem> newItems = new List<DbInventoryItem>();
            foreach (eInventorySlot islot in bodySlots)
            {
                GeneratedUniqueItem item = null;
                item = new GeneratedUniqueItem(realm, charclass, this.Level, armorType, islot);
                item.AllowAdd = true;
                item.IsTradable = false;
                item.Price = 1;
                item.Quality = 100;

                //item.CapUtility(81);
                GameServer.Database.AddObject(item);
                DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(item);
                newItems.Add(invitem);
                if (this.Inventory.GetItem(islot) == null)
                {
                    this.Inventory.AddItem(islot, invitem);
                }
                else
                {
                    this.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
                }
                //player.Out.SendMessage("Generated: " + item.Name, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            List<eInventorySlot> jewelSlots = new List<eInventorySlot>();
            jewelSlots.Add(eInventorySlot.Neck);
            jewelSlots.Add(eInventorySlot.Cloak);

            foreach (eInventorySlot islot in jewelSlots)
            {
                GeneratedUniqueItem item = null;
                item = new GeneratedUniqueItem(realm, charclass, this.Level, eObjectType.Magical, islot);
                item.AllowAdd = true;
                item.IsTradable = false;
                item.Price = 1;
                //item.CapUtility(81);
                GameServer.Database.AddObject(item);
                DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(item);
                newItems.Add(invitem);
                if (this.Inventory.GetItem(islot) == null)
                {
                    this.Inventory.AddItem(islot, invitem);
                }
                else
                {
                    this.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
                }
                //player.Out.SendMessage("Generated: " + item.Name, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            /*
            List<eObjectType> weaponTypes = new List<eObjectType>();
            switch (Realm)
            {
                case eRealm.Albion:
                    weaponTypes = GeneratedUniqueItem.GetAlbionWeaponTypes(classs);
                    break;
                case eRealm.Midgard:
                    weaponTypes = GeneratedUniqueItem.GetAlbionWeaponTypes(classs);
                    break;
                case eRealm.Hibernia:
                    weaponTypes = GeneratedUniqueItem.GetAlbionWeaponTypes(classs);
                    break;
            }
            */

            List<eObjectType> weapons = LootGeneratorUniqueItem.GenerateWeaponsForClass(charclass, this);
            this.effectListComponent.CancelAll();


            if (Guardian != null)
            {
                FakePlayerGuardianBrain brain = Guardian.Brain as FakePlayerGuardianBrain;
                foreach (var tuple in this.GetAllUsableListSpells(true))
                {
                    foreach (var aa in tuple.Item2)
                    {
                        if (aa is Spell spell)
                        {
                            if ((spell.Target == eSpellTarget.SELF || spell.Target == eSpellTarget.REALM) && spell.Duration > 300)
                            {
                                brain.SpellQueue.Add(new Tuple<Spell, SpellLine>(spell, tuple.Item1));
                            }
                        }
                    }
                }
            }
        }
    }

    public class FakePlayerGuardian : GameNPC
    {
        public FakePlayerGuardian() : base(new FakePlayerGuardianBrain()) { }

        public void ClearChat(GamePlayer player)
        {
            GameObject obj = player.TargetObject;
            player.Out.SendChangeTarget(player);
            player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_PopupWindow);
            player.Out.SendChangeTarget(obj);
        }

        public FakePlayer LinkedPlayer = null;
        public override bool Interact(GamePlayer player)
        {
            ClearChat(player);
            if (LinkedPlayer == null)
            {
                foreach (GamePlayer near in this.GetPlayersInRadius(300))
                {
                    if (near is FakePlayer np)
                    {
                        LinkedPlayer = near as FakePlayer;
                        this.Say($"I have successfully linked my soul to {LinkedPlayer.Name}'s!");
                        foreach (eProperty property in Enum.GetValues(typeof(eProperty)))
                        {
                            int value = 0;
                            if (property >= eProperty.Stat_First && property <= eProperty.Stat_Last)
                            {
                                value = 500;
                            }
                            if (property >= eProperty.Resist_First && property <= eProperty.Resist_Last)
                            {
                                value = 50;
                            }
                            if (property >= eProperty.Skill_First && property <= eProperty.Skill_Last)
                            {
                                value = 50;
                            }
                            LinkedPlayer.ItemBonus[property] = value;
                        }
                        np.Guardian = this;
                        break;
                    }
                }
               
            }
            if (LinkedPlayer != null)
            {
                string msg = $"Do you want to make {LinkedPlayer.Name}'s [level 50]? or how about [level 10] or maybe change their [class]?\n\n";
                msg += $"Or would you like {LinkedPlayer.Name} to [cast a spell] on you?\n\nStats:\n";
                msg += $"Health: {LinkedPlayer.Health}/{LinkedPlayer.MaxHealth}\n";
                msg += $"Strength: {LinkedPlayer.GetModified(eProperty.Strength)}\n";
                msg += $"Constitution: {LinkedPlayer.GetModified(eProperty.Constitution)}\n";
                msg += $"Dexterity: {LinkedPlayer.GetModified(eProperty.Dexterity)}\n";
                msg += $"Quickness: {LinkedPlayer.GetModified(eProperty.Quickness)}\n";
                msg += "\n";
                msg += $"Thrust: {LinkedPlayer.GetModified(eProperty.Resist_Thrust)}\n";
                msg += $"Crush: {LinkedPlayer.GetModified(eProperty.Resist_Crush)}\n";
                msg += $"Slash: {LinkedPlayer.GetModified(eProperty.Resist_Slash)}\n";
                msg += $"Heat: {LinkedPlayer.GetModified(eProperty.Resist_Heat)}\n";
                msg += $"Cold: {LinkedPlayer.GetModified(eProperty.Resist_Cold)}\n";
                msg += $"Matter: {LinkedPlayer.GetModified(eProperty.Resist_Matter)}\n";
                msg += $"Energy: {LinkedPlayer.GetModified(eProperty.Resist_Energy)}\n";
                msg += $"Spirit: {LinkedPlayer.GetModified(eProperty.Resist_Spirit)}\n";
                msg += $"Body: {LinkedPlayer.GetModified(eProperty.Resist_Body)}\n";
                msg += $"\n\n{LinkedPlayer.EffectList.Count} Effects:\n";
          
                foreach (var effect in LinkedPlayer.effectListComponent.GetEffects())
                {
                    msg += $"{effect.Name}\n";
                }

                SayTo(player, msg);
            }
            if (LinkedPlayer != null && LinkedPlayer.Health == 0)
            {
                LinkedPlayer.Health = player.MaxHealth;
                LinkedPlayer.Mana = player.MaxMana;
                LinkedPlayer.Endurance = player.MaxEndurance;
                LinkedPlayer.StopReleaseTimer();
                LinkedPlayer.Out.SendPlayerRevive(player);
                LinkedPlayer.Out.SendStatusUpdate();
                LinkedPlayer.Notify(GamePlayerEvent.Revive, player);
                Say($"Oh no, {LinkedPlayer.Name} is dead again... let's fix that");
            }
            return true;
        }

        
        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (LinkedPlayer == null)
            {
                this.Say($"Unfortunately I'm not linked to anyone yet!");
                return false;
            }
            GamePlayer player = source as GamePlayer;
            if (text.StartsWith("level "))
            {
                byte lvl = byte.Parse(text.Split(' ')[1]);
                LinkedPlayer.Level = lvl;
                LinkedPlayer.Health = LinkedPlayer.MaxHealth; 
                player.PlayerObjectCache.Clear();
                this.Say($"I have successfully updated {LinkedPlayer.Name}'s level to {lvl}!");
            }
            switch (text)
            {
                case "class":
                    string str = "";
                    List<eCharacterClass> invalidClasses = new List<eCharacterClass>() 
                    { 
                        eCharacterClass.Vampiir,
                        eCharacterClass.Warlock,
                        eCharacterClass.Heretic,
                        eCharacterClass.MaulerAlb,
                        eCharacterClass.MaulerMid,
                        eCharacterClass.MaulerHib,
                        eCharacterClass.Valkyrie,

                        eCharacterClass.Mage,
                        eCharacterClass.Disciple,
                        eCharacterClass.Viking,
                        eCharacterClass.Mage,
                        eCharacterClass.Magician,
                        eCharacterClass.Guardian,
                        eCharacterClass.Forester,
                        eCharacterClass.Mystic,
                        eCharacterClass.Stalker,
                        eCharacterClass.Elementalist,
                        eCharacterClass.Fighter,
                        eCharacterClass.AlbionRogue,
                        eCharacterClass.Acolyte,
                        eCharacterClass.MidgardRogue,
                        eCharacterClass.Bainshee,
                        eCharacterClass.Naturalist,
                    };
                    var classes = Enum.GetValues(typeof(eCharacterClass)).Cast<eCharacterClass>().ToList().OrderBy(a => a.ToString());
                    foreach (var cxr in FakePlayer.classXRealm)
                    {
                        if (invalidClasses.Contains(cxr.Key)) continue;
                        str += $"[{cxr.Key.ToString()}]\n";
                    } 
                    SayTo(player, str);
                    break;
                case "cast a spell":
                    string spellStr = "Available spell types:\n\n";
                    var spellLines = LinkedPlayer.GetAllUsableListSpells(true);
                    foreach (var tuple in spellLines)
                    {
                        var spellLine = tuple.Item1;
                        var abilities = tuple.Item2;
                        
                        bool hasSpells = false;
                        foreach (var ability in abilities)
                        {
                            if (ability is Spell spell)
                            {
                                hasSpells = true;
                                break;
                            }
                        }
                        
                        if (hasSpells)
                        {
                            spellStr += $"[{spellLine.Name}]\n";
                        }
                    }
                    SayTo(player, spellStr);
                    break;
                default:
                    // Check if it's a spell line name
                    var allSpellLines = LinkedPlayer.GetAllUsableListSpells(true);
                    var matchingSpellLine = allSpellLines.FirstOrDefault(tuple => tuple.Item1.Name.ToLower() == text.ToLower());
                    if (matchingSpellLine != default)
                    {
                        string spellLineStr = $"Spells from {matchingSpellLine.Item1.Name}:\n\n";
                        foreach (var ability in matchingSpellLine.Item2)
                        {
                            if (ability is Spell spell)
                            {
                                spellLineStr += $"[{spell.Name}] (Level {spell.Level})\n";
                            }
                        }
                        SayTo(player, spellLineStr);
                        break;
                    }

                    // Check if it's a class name
                    bool foundClass = false;
                    foreach (eCharacterClass clazz in Enum.GetValues(typeof(eCharacterClass)))
                    {
                        if (clazz.ToString().ToLower() == text.ToLower())
                        {
                            foundClass = true;

                            this.Say($"Changing {LinkedPlayer.Name}'s class to {clazz}!");
                            LinkedPlayer.ChangeClass(clazz);
                            break;
                        }

                    } 
                    if (foundClass)
                    {
                        break;
                    }
                    
                    // Check if it's a spell name
                    Spell targetSpell = null;
                    SpellLine targetSpellLine = null;
                    
                    foreach (var tuple in allSpellLines)
                    {
                        foreach (var ability in tuple.Item2)
                        {
                            if (ability is Spell spell && spell.Name.ToLower() == text.ToLower())
                            {
                                targetSpell = spell;
                                targetSpellLine = tuple.Item1;
                                break;
                            }
                        }
                        if (targetSpell != null) break;
                    }
                    
                    if (targetSpell != null)
                    {
                        this.Say($"{LinkedPlayer.Name} is casting {targetSpell.Name} on {player.Name}!");
                        LinkedPlayer.TargetObject = player;
                        LinkedPlayer.Mana = LinkedPlayer.MaxMana;
                        //  guardian2.LinkedPlayer.castingComponent.RequestStartCastSpell(tuple.Item1, tuple.Item2, null, guardian2.LinkedPlayer);
                        LinkedPlayer.castingComponent.RequestCastSpell(targetSpell, targetSpellLine, null, player);


                      //  FakePlayerGuardianBrain brain = this.Brain as FakePlayerGuardianBrain;
                      //  brain.SpellQueue.Add(new Tuple<Spell, SpellLine>(targetSpell, targetSpellLine));
                    }
                    else
                    {
                        SayTo(player, "I don't understand that command.");
                    }
                    break;
            }
            return true;
        }
    }

    public class FakePlayerSpawner: GameNPC
    {
        public override bool AddToWorld()
        {
            if (base.AddToWorld())
            {
                FakePlayer.Create(this);
                return true;
            }
            return false;
        }
        public override bool IsVisibleTo(GameObject checkObject)
        {
            if (checkObject is GamePlayer p && p.Client.Account.PrivLevel == (uint)ePrivLevel.Player)
            {
                return false;
            }
            return base.IsVisibleTo(checkObject);
        }
    }

    public class FakePlayerGuardianBrain : StandardMobBrain
    {
        public List<Tuple<Spell, SpellLine>> SpellQueue = new List<Tuple<Spell, SpellLine>>();
        public override int ThinkInterval
        {
            get
            {
                return 500;
            }
        }
        public override void Think()
        {
            foreach (GamePlayer player in this.Body.GetPlayersInRadius(500))
            { 
                if (player is FakePlayer fake && this.Body is FakePlayerGuardian guardian && guardian.LinkedPlayer?.Name == player.Name && guardian.LinkedPlayer?.Health < guardian.LinkedPlayer.MaxHealth)
                { 
                    this.Body.TargetObject = fake;

                   
                    Body.CastSpell(Heal, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), false);
                    //m_Heal = null;
                }
            }

            if (this.Body is FakePlayerGuardian guardian2 && SpellQueue.Count > 0 && guardian2.castingComponent != null && !guardian2.castingComponent.IsCasting)
            {
                var tuple = SpellQueue[0];
                guardian2.LinkedPlayer.castingComponent.RequestCastSpell(tuple.Item1, tuple.Item2, null, guardian2.LinkedPlayer);
                SpellQueue.RemoveAt(0);
            }
        }
        private Spell m_Heal;
        private Spell Heal
        {
            get
            {
                if (m_Heal == null)
                {
                    DbSpell spell = new DbSpell();
                    spell.AllowAdd = false;
                    spell.CastTime = 1;
                    spell.RecastDelay = 0;
                    spell.ClientEffect = 1357;
                    spell.Icon = 1357;
                    spell.TooltipId = 1357; 
                    spell.Value = 500;
                    
                    spell.Name = "Heal"; 
                    spell.Range = 2000;
                    spell.SpellID = 11767;
                    spell.Target = eSpellTarget.REALM.ToString();
                    spell.Type = eSpellType.Heal.ToString();
                    spell.Uninterruptible = true;
                    spell.MoveCast = true;
                    m_Heal = new Spell(spell, 70);
                    SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, m_Heal);
                }
                return m_Heal;
            }
        }
    }

    public class BotFakePlayer : FakePlayer
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private BotQuestManager questManager;

        public BotFakePlayer(GameClient client, DbCoreCharacter dbChar) : base(client, dbChar)
        {
            questManager = new BotQuestManager(this);
        }

        public override bool AddToWorld()
        {
            if (base.AddToWorld())
            {
                // Start the quest automation timer
                questManager.StartAutomation();
                return true;
            }
            return false;
        }

        public override void Delete()
        {
            questManager?.StopAutomation();
            // ClientService registers fake players when they successfully enter the world. Keep
            // deletion idempotent so this bot cannot remain rooted by the process-wide registry.
            ClientService.Instance.FakeClientsToAddToWorld.Remove(Client);
            FakePlayerService.FakePlayers.Remove(this);
            base.Delete();
        }

        public static void CreateBot(GameLiving living)
        {
            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>("geshi");
            if (account == null)
            {
                log.Error("Could not find account 'geshi' for BotFakePlayer");
                return;
            }

            DbCoreCharacter character = new DbCoreCharacter()
            {
                Name = $"QuestBot {System.Guid.NewGuid().ToString().Substring(0, 3)}",
                Xpos = living.X,
                Ypos = living.Y,
                Zpos = living.Z,
                Region = living.CurrentRegionID,
                Realm = 1,
                GuildID = "",
                Level = Math.Max(1, living.Level - 2) // Slightly lower level than the spawner
            };

            FakeClient fakeClient = new FakeClient();
            SessionId sessionId = GameServer.Instance.GetNewSessionId();
            fakeClient.ClientType = GameClient.eClientType.LabyrinthOfTheMinotaur;
            fakeClient.Account = account;
            fakeClient.Out = new DummyPacketLib { Capture = false };
            fakeClient.Version = GameClient.eClientVersion.Version1127;
            fakeClient.OnConnect(sessionId);

            BotFakePlayer bot = new BotFakePlayer(fakeClient, character);
            fakeClient.Player = bot;

            // Set up basic stats
            foreach (eProperty property in Enum.GetValues(typeof(eProperty)))
            {
                int value = 0;
                if (property >= eProperty.Stat_First && property <= eProperty.Stat_Last)
                {
                    value = 200;
                }
                if (property >= eProperty.Resist_First && property <= eProperty.Resist_Last)
                {
                    value = 25;
                }
                if (property >= eProperty.Skill_First && property <= eProperty.Skill_Last)
                {
                    value = 25;
                }
                if (property == eProperty.MaxHealth)
                {
                    value = 100;
                }
                bot.ItemBonus[property] = value;
            }

            bot.Health = bot.MaxHealth;
            bot.Mana = bot.MaxMana;
            bot.Endurance = bot.MaxEndurance;

            bot.LoadFromDatabase(character);
            ClientService.Instance.FakeClientsToAddToWorld.Add(fakeClient);

            // Set to a basic class
            var clss = classXRealm.Where(A => A.Value == living.Realm).FirstOrDefault();
            //bot.ChangeClass(clss.Key);
            bot.ChangeClass(eCharacterClass.Hero);
            bot.SwitchWeapon(eActiveWeaponSlot.Standard);

            log.Info($"BotFakePlayer {bot.Name} created at {bot.X}, {bot.Y}, {bot.Z}");
        }
    }

    public class BotQuestManager
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const int AUTOMATION_INTERVAL = 3000; // 3 seconds
        private const int QUEST_SEARCH_RADIUS = 10000; // 10k units

        private BotFakePlayer Bot;
        private System.Threading.Timer automationTimer;
        private DateTime lastAction = DateTime.Now;
        private BotState currentState = BotState.FindingQuest;
        private GameNPC currentTarget = null;
        private PlayerRewardQuestProgress currentQuest = null;

        public BotQuestManager(BotFakePlayer bot)
        {
            Bot = bot;
        }

        public void StartAutomation()
        {
            if (automationTimer == null)
            {
                automationTimer = new System.Threading.Timer(AutomationTick, null, AUTOMATION_INTERVAL, AUTOMATION_INTERVAL);
                log.Info($"Bot {Bot.Name} quest automation started");
            }
        }

        public void StopAutomation()
        {
            if (automationTimer != null)
            {
                automationTimer.Dispose();
                automationTimer = null;
                log.Info($"Bot {Bot.Name} quest automation stopped");
            }
        }

        private void AutomationTick(object state)
        {
            try
            {
                if (Bot == null || !Bot.IsAlive || Bot.ObjectState != GameObject.eObjectState.Active)
                    return;

                switch (currentState)
                {
                    case BotState.FindingQuest:
                        HandleFindingQuest();
                        break;
                    case BotState.GettingQuest:
                        HandleGettingQuest();
                        break;
                    case BotState.DoingQuest:
                        HandleDoingQuest();
                        break;
                    case BotState.CompletingQuest:
                        HandleCompletingQuest();
                        break;
                    case BotState.Idle:
                        HandleIdle();
                        break;
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error in BotQuestManager.AutomationTick(): {ex.Message}");
            }
        }

        private void HandleFindingQuest()
        {
            // Check if we already have a quest
            if (Bot.QuestList.Count > 0)
            {
                currentQuest = Bot.QuestList.Keys.FirstOrDefault(q => q is PlayerRewardQuestProgress) as PlayerRewardQuestProgress;
                if (currentQuest != null)
                {
                    currentState = BotState.DoingQuest;
                    log.Info($"Bot {Bot.Name} has quest: {currentQuest.Name}");
                    return;
                }
            }
             
            // Find available quests in the current region
            var availableQuests = FindAvailableQuests();
            log.Info("HandleFindingQuest");
            if (availableQuests.Count > 0)
            { 
                var quest = availableQuests.FirstOrDefault();
                if (quest != null)
                {
                    log.Info("HandleFindingQuest 1 not null");
                    // Find quest giver
                    var questGiver = FindQuestGiver(quest);
                    if (questGiver != null)
                    {
                        log.Info("HandleFindingQuest 3");
                        log.Info($"Bot {Bot.Name} found quest giver: {questGiver.Name}");
                        TeleportToNPC(questGiver);
                        currentTarget = questGiver;
                        currentState = BotState.GettingQuest;
                    }
                }
            }
            else
            {
                // No quests available, wait and try again
                currentState = BotState.Idle;
                log.Info($"Bot {Bot.Name} found no available quests");
            }
        }

        private void HandleGettingQuest()
        {
            if (currentTarget == null)
            {
                currentState = BotState.FindingQuest;
                return;
            }

            try
            {
                // Check if we're close enough to the quest giver
                if (Bot.IsWithinRadius(currentTarget, 200))
                {
                    // Try to interact with the NPC to get the quest
                    InteractWithNPC(currentTarget);
                    
                    // If we have a quest to get, use the proper API
                    var availableQuests = FindAvailableQuests();
                    log.Info("HandleGettingQuest");
                    if (availableQuests.Count > 0)
                    {
                        var questToGet = availableQuests.FirstOrDefault();
                        if (questToGet != null && Bot is BTPlayer btPlayer)
                        {
                            btPlayer.GiveQuest(questToGet.ID, true); // true = silent
                            log.Info($"Bot {Bot.Name} received quest: {questToGet.Name}");
                        }
                    }
                    
                    // Check if we got a quest
                    if (Bot.QuestList.Count > 0)
                    {
                        currentQuest = Bot.QuestList.Keys.FirstOrDefault(q => q is PlayerRewardQuestProgress) as PlayerRewardQuestProgress;
                        if (currentQuest != null)
                        {
                            currentState = BotState.DoingQuest;
                            log.Info($"Bot {Bot.Name} now doing quest: {currentQuest.Name}");
                        }
                        else
                        {
                            currentState = BotState.Idle;
                        }
                    }
                    else
                    {
                        // Failed to get quest, try again later
                        currentState = BotState.Idle;
                    }
                }
                else
                {
                    // Not close enough, teleport again
                    TeleportToNPC(currentTarget);
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error in HandleGettingQuest for bot {Bot.Name}: {ex.Message}");
                currentState = BotState.Idle;
            }
        }

        private void HandleDoingQuest()
        {
            if (currentQuest == null)
            {
                currentState = BotState.FindingQuest;
                return;
            }

            // Check if quest is complete
            if (IsQuestComplete())
            {
                currentState = BotState.CompletingQuest;
                return;
            } 

            // Find mobs to kill for the quest
            var questMobs = FindQuestMobs();
            if (questMobs.Count > 0)
            {
                var target = questMobs.FirstOrDefault();
                if (target != null && target.IsAlive)
                {
                    // Teleport to the mob and attack it
                    Bot.Health = Bot.MaxHealth;
                    // Bot.MoveTo(npc.CurrentRegionID, npc.X, npc.Y, npc.Z, npc.Heading);
                    if (Bot.GetDistanceTo(target) > 100)
                    {
                        TeleportToNPC(target);
                    }
                    AttackMob(target);
                    log.Info($"Bot {Bot.Name} attacking {target.Name} Progress: {currentQuest?.CurrentGoal?.Current}/{currentQuest?.CurrentGoal?.Target}");
                }
            }
            else
            {
                // No mobs found, might need to wait for respawn
                currentState = BotState.Idle;
            }
        }

        private void HandleCompletingQuest()
        {
            if (currentQuest == null)
            {
                currentState = BotState.FindingQuest;
                return;
            }

            // Find quest completion NPC
            var questFinisher = FindQuestFinisher();
            if (questFinisher != null)
            {
                TeleportToNPC(questFinisher);
                
                if (Bot.IsWithinRadius(questFinisher, 200))
                {
                    // Complete the quest
                    CompleteQuest(questFinisher);
                    currentQuest = null;
                    currentState = BotState.FindingQuest;
                    log.Info($"Bot {Bot.Name} completed quest");
                }
            }
            else
            {
                // Can't find quest finisher, might be auto-complete
                currentQuest.FinishQuest();
                currentQuest = null;
                currentState = BotState.FindingQuest;
            }
        }

        private void HandleIdle()
        {
            // Wait a bit before trying to find quests again
            if (DateTime.Now - lastAction > TimeSpan.FromSeconds(10))
            {
                currentState = BotState.FindingQuest;
                lastAction = DateTime.Now;
            }
        }

        private List<RewardQuestTemplate> FindAvailableQuests()
        {
            var availableQuests = new List<RewardQuestTemplate>();
            
            try
            {
                // Use GameObject.DataQuestCache to get all available quests
                var allQuests = GameObject.DataQuestCache;
                if (allQuests == null || allQuests.Count == 0)
                {
                    log.Info($"Bot {Bot.Name} - No quests in DataQuestCache");
                    return availableQuests;
                }

                // Filter quests that the bot can accept
                foreach (var quest in allQuests)
                {
                    if (quest != null && quest.Givers.Count > 0 && quest.CheckQuestQualification(null, Bot) && quest.Givers[0].CurrentRegionID == Bot.CurrentRegionID && quest.Goals.Count > 0)
                    {
                        // Additional checks for bot-specific criteria
                        
                        availableQuests.Add(quest);
                        log.Info($"Bot {Bot.Name} found available quest: {quest.Name} (Level {quest.Level})");
                        
                    }
                }

                log.Info($"Bot {Bot.Name} found {availableQuests.Count} availa fble quests out of {allQuests.Count} total");
            }
            catch (Exception ex)
            {
                log.Error($"Error in FindAvailableQuests for bot {Bot.Name}: {ex.Message}");
            }
            availableQuests.Shuffle();
            return availableQuests;
        }

        private GameNPC FindQuestGiver(RewardQuestBase quest)
        {
            try
            {
                // Use the quest's Givers property to find NPCs that can give this quest
                if (quest.Givers != null && quest.Givers.Count > 0)
                {
                    log.Info($"josh?");
                    foreach (var giver in quest.Givers)
                    {
                        if (giver is GameNPC npc && npc.IsAlive && npc.CurrentRegionID == Bot.CurrentRegionID)
                        {
                            log.Info($"Bot {Bot.Name} found quest giver: {npc.Name} for quest: {quest.Name}");
                            return npc;
                        } else if (giver is GameNPC npc2)
                        {
                            log.Info($"no.. {npc2.Name}");
                        }
                    }
                }

                log.Info($"josh nah?");
                // Fallback: look for NPCs in the current region that might give this quest
                var npcs = WorldMgr.GetNPCsFromRegion(Bot.CurrentRegionID);
                var potentialGiver = npcs.FirstOrDefault(npc => npc != null && npc.IsAlive && 
                                                               npc.Realm == Bot.Realm && 
                                                               npc.RewardQuestTemplates.Contains(quest.Template));
                
                if (potentialGiver != null)
                {
                    log.Info($"Bot {Bot.Name} found fallback quest giver: {potentialGiver.Name} for quest: {quest.Name}");
                }
                
                return potentialGiver;
            }
            catch (Exception ex)
            {
                log.Error($"Error finding quest giver for bot {Bot.Name}, quest {quest.Name}: {ex.Message}");
                return null;
            }
        }

        private GameNPC FindQuestFinisher()
        {
            try
            {
                if (currentQuest == null)
                    return null;

                // Use the quest's FinisherInternalIDs to find NPCs that can finish this quest
                if (currentQuest.FinisherInternalIDs != null && currentQuest.FinisherInternalIDs.Count > 0)
                {
                    var npcs = WorldMgr.GetNPCsFromRegion(Bot.CurrentRegionID);
                    foreach (var npc in npcs)
                    {
                        if (npc != null && npc.IsAlive && 
                            currentQuest.FinisherInternalIDs.Contains(npc.InternalID))
                        {
                            log.Info($"Bot {Bot.Name} found quest finisher: {npc.Name} for quest: {currentQuest.Name}");
                            return npc;
                        }
                    }
                }

                // Fallback: look for quest giver if no specific finisher is defined
                var questGiver = FindQuestGiver(currentQuest);
                if (questGiver != null)
                {
                    log.Info($"Bot {Bot.Name} using quest giver as finisher: {questGiver.Name} for quest: {currentQuest.Name}");
                    return questGiver;
                }

                // Last resort: find any NPC in the same realm
                var npcsInRegion = WorldMgr.GetNPCsFromRegion(Bot.CurrentRegionID);
                var fallbackFinisher = npcsInRegion.FirstOrDefault(npc => npc != null && npc.IsAlive && npc.Realm == Bot.Realm);
                
                if (fallbackFinisher != null)
                {
                    log.Info($"Bot {Bot.Name} using fallback finisher: {fallbackFinisher.Name} for quest: {currentQuest.Name}");
                }
                
                return fallbackFinisher;
            }
            catch (Exception ex)
            {
                log.Error($"Error finding quest finisher for bot {Bot.Name}, quest {currentQuest?.Name}: {ex.Message}");
                return null;
            }
        }

        private List<GameNPC> FindQuestMobs()
        {
            if (currentQuest.CurrentGoal != null)
            {
                log.Info($"Goal not null, lets go {currentQuest.CurrentGoal.MapMarkers.Count} markers");
                if (currentQuest.CurrentGoal.MapMarkers.Count == 0)
                {
                    currentQuest.LoadTriggers();
                    foreach (var goal in currentQuest.Goals)
                    {
                    }
                }
                foreach (var marker in currentQuest.CurrentGoal.MapMarkers)
                {
                    var npc = WorldMgr.GetNPCByInternalID(marker.objectId);
                    if (npc != null)
                    {
                        return new List<GameNPC>() { npc };
                    }
                }
            } else
            {
                log.Error($"CurrentQuest.currentgoal is null!");
            }
            var questMobs = new List<GameNPC>();
            return questMobs;
        }

        private bool IsQuestComplete()
        {
            if (currentQuest == null)
                return false;
                
            try
            {
                // Use the quest's CheckGoalsCompleted method
                bool isComplete = currentQuest.CheckGoalsCompleted();
                
                if (isComplete)
                {
                    log.Info($"Bot {Bot.Name} quest {currentQuest.Name} is complete!");
                }
                
                return isComplete;
            }
            catch (Exception ex)
            {
                log.Error($"Error checking quest completion for bot {Bot.Name}, quest {currentQuest.Name}: {ex.Message}");
                return false;
            }
        }

        private void TeleportToNPC(GameNPC npc)
        {
            if (npc != null)
            {
                Bot.MoveTo(npc.CurrentRegionID, npc.X, npc.Y, npc.Z, npc.Heading);
                log.Info($"Bot {Bot.Name} teleported to {npc.Name} at {npc.X}, {npc.Y}, {npc.Z}");
            }
        }

        private void AttackMob(GameNPC mob)
        {
            if (mob != null && mob.IsAlive)
            {
                Bot.Heading = Bot.GetHeading(new Point2D(mob.X, mob.Y));
                Bot.TargetObject = mob;
                Bot.attackComponent.RequestStartAttack(mob);
            }
        }

        private void InteractWithNPC(GameNPC npc)
        {
            if (npc != null)
            {
                Bot.TargetObject = npc;
                npc.Interact(Bot);
            }
        }

        private void CompleteQuest(GameNPC npc)
        {
            if (npc != null && currentQuest != null)
            {
                try
                {
                    // Interact with the NPC first
                    InteractWithNPC(npc);
                    
                    // Complete the quest using the proper API
                    currentQuest.FinishQuest();
                    
                    log.Info($"Bot {Bot.Name} completed quest: {currentQuest.Name}");
                    
                    // Clear the current quest reference
                    currentQuest = null;
                }
                catch (Exception ex)
                {
                    log.Error($"Error completing quest for bot {Bot.Name}: {ex.Message}");
                }
            }
        }

        private enum BotState
        {
            FindingQuest,
            GettingQuest,
            DoingQuest,
            CompletingQuest,
            Idle
        }
    }
}
