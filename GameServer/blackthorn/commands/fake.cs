
using System;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Friends;
using DOL.GS.API;
using log4net;
using DOL.Network;
using System.Threading.Tasks;
using System.Linq;
using DOL.AI.Brain;
using System.Numerics;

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
                if (targetPlayer is FakePlayer fakep)
                {
                    FakePlayerService.FakePlayers.Remove(fakep);
                }
                return;
            }
            FakePlayer.Create(client.Player);

        }
    }
    public class FakeClient : GameClient
    {
        public FakeClient(BaseServer srvr) : base(srvr, null)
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

            { eCharacterClass.Warrior, eRealm.Midgard },
            { eCharacterClass.Shadowblade, eRealm.Midgard },
            { eCharacterClass.Runemaster, eRealm.Midgard },


            { eCharacterClass.Hero, eRealm.Hibernia },
            { eCharacterClass.Nightshade, eRealm.Hibernia },
            { eCharacterClass.Enchanter, eRealm.Hibernia },

        };
        public FakePlayer(GameClient client, DbCoreCharacter dbChar) : base(client, dbChar)
        {
        }

        public override void SaveIntoDatabase()
        { 
        }

        static Dictionary<eRealm, string> RANDOM_NAMES = new();
        public override void Die(GameObject killer)
        {
            this.TempProperties.SetProperty("DEAD_TIME", GameLoop.GameLoopTime);
            base.Die(killer);
        }


        public static void Create(GameLiving living)
        {
            
            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>("geshi");
            Console.WriteLine(account.Name);
            // DbCoreCharacter character = GameServer.Database.FindObjectByKey<DbCoreCharacter>("bc551aef-5c8b-4cd1-8400-5d2a79724271");
            DbCoreCharacter character = new DbCoreCharacter()
            {
                
            };
            character.Xpos = living.X;
            character.Ypos = living.Y;
            character.Zpos = living.Z;
            character.Region = living.CurrentRegionID;
            character.GuildID = "";
            character.Name = living.Name;
            character.Level = living.Level;

            Console.WriteLine(character.Name);
            FakeClient fakeClient = new FakeClient(null);
            fakeClient.ClientType = GameClient.eClientType.LabyrinthOfTheMinotaur;
            fakeClient.Account = account;
            fakeClient.Out = new DummyPacketLib();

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
                player.ItemBonus[(int)property] = value;
            }
            player.Health = player.MaxHealth;
            player.Mana = player.MaxMana;
            player.Endurance = player.MaxEndurance;
           

            ClientService.OnClientConnect(fakeClient);


            ClientService.FakeClientsToAddToWorld.Add(fakeClient);

            var clss = classXRealm.Where(A => A.Value == living.Realm).FirstOrDefault();
            player.ChangeClass(clss.Key);

          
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

            this.Realm = randomRace.Realm;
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
        public override bool AddToWorld()
        {
            if (base.AddToWorld())
            {
                SetOwnBrain(new FakePlayerGuardianBrain());
                return true;
            }
            return false;
        }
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
                            LinkedPlayer.ItemBonus[(int)property] = value;
                        }
                        np.Guardian = this;
                        break;
                    }
                }
               
            }
            if (LinkedPlayer != null)
            {
                string msg = $"Do you want to make {LinkedPlayer.Name}'s [level 50]? or how about [level 10] or maybe change their [class]?\n\nStats:\n";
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
          
                foreach (var effect in LinkedPlayer.effectListComponent.GetAllEffects())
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
                player.ClearUpdateCaches();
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
                default:
                    var kvp = FakePlayer.classXRealm.FirstOrDefault(a => a.Key.ToString().ToLower() == text.ToLower());
                    if (kvp.Key == null)
                    {
                        this.Say($"woo ao");
                        SayTo(player, "nooo");
                        break;
                    }
                    this.Say($"wooo");
                    LinkedPlayer.ChangeClass(kvp.Key);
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
                if (player is FakePlayer fake && this.Body is FakePlayerGuardian guardian && guardian.LinkedPlayer?.Name == player.Name && guardian.LinkedPlayer.Health < guardian.LinkedPlayer.MaxHealth)
                { 
                    this.Body.TargetObject = fake;

                   
                    Body.CastSpell(Heal, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), false);
                    //m_Heal = null;
                }
            }

            if (this.Body is FakePlayerGuardian guardian2 && SpellQueue.Count > 0 && guardian2.castingComponent != null && !guardian2.castingComponent.IsCasting)
            {
                var tuple = SpellQueue[0];
                guardian2.LinkedPlayer.castingComponent.RequestStartCastSpell(tuple.Item1, tuple.Item2, null, guardian2.LinkedPlayer);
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
}