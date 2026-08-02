using System;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Scripts
{
    public class OFAssistant : GameNPC
    {
        public override bool AddToWorld()
        {
            if (Brain is not AssistantTeleporterBrain)
                SetOwnBrain(new AssistantTeleporterBrain());

            if (!base.AddToWorld())
                return false;

            Level = 100;
            Flags |= eFlags.PEACE;

            if (Realm == eRealm.None)
                Realm = eRealm.Albion;

            switch (Realm)
            {
                case eRealm.Albion:
                    Name = "Master Elementalist";
                    Model = 61;
                    LoadEquipmentTemplateFromDatabase("MasterElementalist");
                    break;
                case eRealm.Hibernia:
                    Name = "Seoltoir";
                    Model = 304;
                    LoadEquipmentTemplateFromDatabase("seoltoir");
                    break;
                case eRealm.Midgard:
                    Name = "Gothi of Odin";
                    Model = 153;
                    LoadEquipmentTemplateFromDatabase("seoltoir");
                    break;
            }

            BroadcastLivingEquipmentUpdate();

            return true;
        }

        public void CastEffect()
        { 
            Spell spell = SkillBase.GetSpellByID(4310);
            // Send the casting animation to all players within visibility range
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                player.Out.SendSpellCastAnimation(this, 4310, 40);
                
                new ECSGameTimer(this, (timer) =>
                {
                    player.Out.SendSpellEffectAnimation(this, this, spell.ClientEffect, 0, false, 1);
                    return 0;
                }, 4000);
               
            }
        }
    }

    public class OFTeleporter : GameNPC
    {
        private long lastTeleportTime = 0;
        private int ReportInterval = ServerProperties.Properties.OF_REPORT_INTERVAL;

        private static readonly Dictionary<eRealm, string> RealmMessages = new Dictionary<eRealm, string>
        {
            { eRealm.Albion, "From sodden ground to the glow of the moon, let each vessel in this circle depart to lands now lost from the light of our fair Camelot!" },
            { eRealm.Midgard, "Huginn and Munnin guide you all and return with news of your journeys." },
            { eRealm.Hibernia, "Go forth and rid Hibernia of the threat of foreign barbarians and fools forever." }
        };

        private const string HadrianID = "hadrian_necklace";
        private const string EmainID = "emain_necklace";
        private const string OdinID = "odin_necklace";
        private const string VindsaulID = "vindsaul_necklace";
        private const string CainID = "druimcain_necklace";
        private const string SnowdoniaID = "snowdonia_necklace";
        private const string HomeID = "home_necklace";
        private const string HomeRealmID = "home_realm_necklace";
        private const string CityID = "city_necklace";
        private const string KeepID = "keep_necklace";
        private const string AlbionHousingEntID = "housing_entrance_necklace";
        private const string HiberniaHousingEntID = "housing_entrance_necklace";
        private const string MidgardHousingEntID = "housing_entrance_necklace";
        private const string GuildHouseID = "guild_house_necklace";
        private const string HearthBindID = "hearth_bind_necklace";
        private const string PersonalHouseID = "personal_house_necklace";
        private const string BattlegroundsID = "battlegrounds_necklace";
        private const string DarknessFallsID = "df_necklace";
        private const string DarknessSealsPortID = "darkness_seals_port";

        private IList<OFAssistant> _assistants;
        private IList<OFAssistant> Assistants
        {
            get
            {
                if (_assistants == null)
                {
                    _assistants = new List<OFAssistant>();
                    foreach (GameNPC assistant in GetNPCsInRadius(5000))
                    {
                        if (assistant is OFAssistant ofAssistant)
                        {
                            _assistants.Add(ofAssistant);
                        }
                    }
                }
                return _assistants;
            }
        }

        private static Spell PORT_SPELL;
        private static Spell SECOND_PORT_SPELL;
        private ECSGameTimer castTimer;
        private ECSGameTimer followupTimer;

        public void CastEffect()
        {
            Spell spell = SkillBase.GetSpellByID(4310);
            foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                player.Out.SendSpellCastAnimation(this, 4310, 40);
                
                new ECSGameTimer(this, (timer) =>
                {
                    player.Out.SendSpellEffectAnimation(this, this, spell.ClientEffect, 0, false, 1);
                    return 0;
                }, 4000);
            }
        }
        public void StartTeleporting()
        {
            // Use GameLoop.GameLoopTime for the current time in milliseconds
            long currentTime = GameLoop.GameLoopTime;
    
            if (currentTime - lastTeleportTime >= ReportInterval * 1000)
            {
                lastTeleportTime = currentTime;

                if (castTimer == null)
                    castTimer = new(this, CastTimerCallback);

                if (followupTimer == null)
                    followupTimer = new(this, CastTimerCallback);

                int delay = 20000; // 20 seconds delay so players can still grab the first port if they enter the area and start off the porting sequence
                
                // Start the synchronized effect for PORT_SPELL 20 seconds from interval start
                new ECSGameTimer(this, SynchronizedEffectCallback, + delay);

                // Start castTimer for PORT_SPELL 26 seconds from start of interval
                castTimer.Start(6000+ delay);

                // Start the synchronized effect for SECOND_PORT_SPELL from interval start
                new ECSGameTimer(this, SynchronizedEffectCallback, 40000+ delay);

                // Start followupTimer for SECOND_PORT_SPELL
                followupTimer.Start(46000 + delay); 
            }
        }

        private int CastTimerCallback(ECSGameTimer selfRegenerationTimer)
        {
            OFTeleporter ofTel = this as OFTeleporter;
            if (selfRegenerationTimer == castTimer)
            {
                // Cast PORT_SPELL 1 second after the synchronized effect would have occurred
                ofTel.CastSpell(PORT_SPELL, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), false);
                Spell spell = PORT_SPELL;

                foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    new ECSGameTimer(this, (timer) => 
                    {
                        player.Out.SendSpellEffectAnimation(this, this, spell.ClientEffect, 0, false, 1);
                        return 0;
                    }, 5000); 
                }

                // Schedule NecklaceTeleport to happen 5 seconds after PORT_SPELL starts casting
                new ECSGameTimer(this, (timer) => 
                {
                    NecklaceTeleport(); 
                    return 0;
                }, 5250); 

                // Reset the castTimer for the next loop cycle using ReportInterval
                castTimer.Start(ReportInterval * 1000);
                

            }
            else if (selfRegenerationTimer == followupTimer)
            {
                // Cast SECOND_PORT_SPELL 1 second after the synchronized effect would have occurred
                ofTel.CastSpell(SECOND_PORT_SPELL, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), false);
                Spell spell = SECOND_PORT_SPELL; // Corrected from PORT_SPELL
                
                foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    new ECSGameTimer(this, (timer) => 
                    {
                        player.Out.SendSpellEffectAnimation(this, this, spell.ClientEffect, 0, false, 1);
                        return 0;
                    }, 5000); 
                }

                // Schedule NecklaceTeleport
                new ECSGameTimer(this, (timer) => 
                {
                    NecklaceTeleport(); 
                    return 0;
                }, 5250); 

                // Reset for the next loop cycle. PORT_SPELL will start after ReportInterval, 
                // so we set followupTimer to start 20 seconds after that
                followupTimer.Start(ReportInterval * 1000);
            }
            return 0;
        }

         private int SynchronizedEffectCallback(ECSGameTimer timer)
        {
            // Both teleporter and assistants cast the synchronized effect
            foreach (OFAssistant assi in Assistants)
            {
                assi.CastEffect();
            }
            this.CastEffect(); // Assuming you add this method to OFTeleporter
            return 0; 
        }

        private void NecklaceTeleport()
        {
            foreach (GamePlayer player in GetPlayersInRadius(400)) // 400 = same size of platform, when npc in middle
            {
                GameLocation PortLocation = null;
                DbInventoryItem medallion = player.Inventory.GetItem(eInventorySlot.Mythical);


                switch (player.Realm)
                {
                    case eRealm.Albion:
                        if (medallion != null)
                        {
                            switch (medallion.Id_nb)
                            {
                                case OdinID:
                                    PortLocation = new GameLocation("Odin Alb", (int)ERegion.MidgardMainland, 596364, 631509, 5971);
                                    break;
                                case EmainID:
                                    PortLocation = new GameLocation("Emain Alb", (int)ERegion.HiberniaMainland, 475835, 343661, 4080);
                                    break;
                                case SnowdoniaID:
                                    DbTeleport snowdoniaPort = WorldMgr.GetTeleportLocation(eRealm.Albion, ":Snowdonia Fortress");
                                    PortLocation = snowdoniaPort != null
                                        ? new GameLocation("Snowdonia Alb", (ushort) snowdoniaPort.RegionID, snowdoniaPort.X, snowdoniaPort.Y, snowdoniaPort.Z, (ushort) snowdoniaPort.Heading)
                                        : new GameLocation("Snowdonia Alb", (int)ERegion.AlbionMainland, 527608, 358918, 8320);
                                    break;
                                case HomeRealmID:
                                    if (player.CurrentRegionID == (int)ERegion.AlbionMainland && (FrontierPortalService.AlbPrimaryActive || FrontierPortalService.AlbSecondaryActive))
                                        PortLocation = FrontierPortalService.AlbPrimaryActive ? FrontierPortalService.AlbPrimaryLocation : FrontierPortalService.AlbSecondaryLocation;
                                    else
                                        PortLocation = new GameLocation("Home Realm Alb", (int)ERegion.AlbionMainland, 604013, 353126, 5080, 2746);
                                    break;
                                case HomeID:
                                    PortLocation = new GameLocation("Home Alb", (int)ERegion.AlbionMainland, 584285, 477200, 2600);
                                    break;
                                case CityID:
                                    PortLocation = new GameLocation("City Alb", 10, 36226, 29820, 7971);
                                    break;
                                case KeepID:
                                    if (!IsAllowedToKeepJump(player))
                                    {
                                        break;
                                    }
                                    PortLocation = new GameLocation("Caer Berkstead", (int)ERegion.AlbionMainland, 584271, 390681, 5848, 2160);
                                    break;
                                case BattlegroundsID:
                                    // Get battleground info from database to check restrictions
                                    DbBattleground battleground = GameServer.KeepManager.GetBattleground(299); // Thidranki BT
                                    if (player.Client.Account.PrivLevel > 1)
                                    {
                                        // Staff members bypass all restrictions
                                        PortLocation = new GameLocation("Old Thidranki Alb", 238, 554222, 635086, 5466, 2069);
                                    }
                                    else if (battleground != null)
                                    {
                                        // Check level and realm rank restrictions from battleground table
                                        if (player.Level >= battleground.MinLevel && player.Level <= battleground.MaxLevel &&
                                            player.RealmLevel <= battleground.MaxRealmLevel)
                                        {
                                            PortLocation = new GameLocation("Old Thidranki Alb", 238, 554222, 635086, 5466, 2069);
                                        }
                                        else
                                        {
                                            player.Out.SendMessage("You don't meet the requirements to enter this battleground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                        }
                                    }
                                    else
                                    {
                                        // Battleground not found in database - send error message
                                        player.Out.SendMessage("BG NOT FOUND: You cannot port to battleground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    }
                                    break;
                                case DarknessFallsID:
                                case DarknessSealsPortID:
                                    PortLocation = new GameLocation("DF Alb", 249, 31670, 27908, 22893);
                                    break;
                                case AlbionHousingEntID:
                                    PortLocation = new GameLocation("Housing Entrance Alb", 2, 584736, 561341, 3576, 2268);
                                    break;
                                case PersonalHouseID:
                                    House house = HouseMgr.GetHouseByPlayer(player);
                                    if (house == null)
                                    {
                                        goto case AlbionHousingEntID; // Fall through, port to housing entrance.
                                    }
                                    PortLocation = house.OutdoorJumpPoint;
                                    break;
                                case GuildHouseID:
                                    House guildHouse = HouseMgr.GetGuildHouseByPlayer(player);
                                    if (guildHouse == null)
                                    {
                                        goto case AlbionHousingEntID; // Fall through, port to housing entrance.
                                    }
                                    PortLocation = guildHouse.OutdoorJumpPoint;
                                    break;
                                case HearthBindID:
                                    if (!(player.BindHouseRegion > 0))
                                    {
                                        SayTo(player, "Sorry, you haven't set any house bind point yet.");
                                        goto case AlbionHousingEntID;
                                    }

                                    // Check if the house at the player's house bind location still exists
                                    var houses = HouseMgr.GetHousesCloseToSpot(
                                        (ushort) player.BindHouseRegion,
                                        player.BindHouseXpos, player.BindHouseYpos, 700);
                                    if (houses.Count == 0)
                                    {
                                        SayTo(player, "I'm afraid I can't teleport you to your hearth since the house at your house bind location has been torn down.");
                                        goto case AlbionHousingEntID;
                                    }

                                    // Check if the house at the player's house bind location contains a bind stone
                                    House targetHouse = houses[0];
                                    var hookpointItems = targetHouse.HousePointItems;
                                    Boolean hasBindstone = false;

                                    foreach (KeyValuePair<uint, DbHouseHookPointItem> targetHouseItem in hookpointItems)
                                    {
                                        if (((GameObject)targetHouseItem.Value.GameObject).GetName(0, false).ToLower().EndsWith("bindstone"))
                                        {
                                            hasBindstone = true;
                                            break;
                                        }
                                    }

                                    if (!hasBindstone)
                                    {
                                        SayTo(player, "I'm sorry to tell that the bindstone of your current house bind location has been removed, so I'm not able to teleport you there.");
                                        goto case AlbionHousingEntID;
                                    }

                                    if (!targetHouse.CanBindInHouse(player))
                                    {
                                        SayTo(player, "You're no longer allowed to bind at the house bindstone you've previously chosen, hence I'm not allowed to teleport you there.");
                                        goto case AlbionHousingEntID;
                                    }

                                    PortLocation = targetHouse.OutdoorJumpPoint;
                                    break;
                            }
                        }
                        break;
                    case eRealm.Midgard:
                        if (medallion != null)
                        {
                            switch (medallion.Id_nb)
                            {
                                case HadrianID:
                                    PortLocation = new GameLocation("Hadrian Mid", (int)ERegion.AlbionMainland, 655200, 293217, 4879);
                                    break;
                                case EmainID:
                                    PortLocation = new GameLocation("Emain Mid", (int)ERegion.HiberniaMainland, 474107, 295199, 3871);
                                    break;
                                case VindsaulID:
                                    PortLocation = new GameLocation("Vindsaul Faste Mid", (int)ERegion.MidgardMainland, 704916, 738544, 5704);
                                    break;
                                case HomeRealmID:
                                    if (player.CurrentRegionID == (int)ERegion.MidgardMainland && (FrontierPortalService.MidPrimaryActive || FrontierPortalService.MidSecondaryActive))
                                        PortLocation = FrontierPortalService.MidPrimaryActive ? FrontierPortalService.MidPrimaryLocation : FrontierPortalService.MidSecondaryLocation;
                                    else
                                        PortLocation = new GameLocation("Home Realm Mid", (int)ERegion.MidgardMainland, 654627, 623113, 7759, 1386);
                                    break;
                                case HomeID:
                                    PortLocation = new GameLocation("Home Mid", (int)ERegion.MidgardMainland, 766811, 669605, 5736);
                                    break;
                                case CityID:
                                    PortLocation = new GameLocation("City Mid", 101, 31746, 27429, 8792);
                                    break;
                                case KeepID:
                                    if (!IsAllowedToKeepJump(player))
                                    {
                                        break;
                                    }
                                    PortLocation = new GameLocation("Glenlock Faste", (int)ERegion.MidgardMainland, 707024, 657565, 5184, 2050);
                                    break;
                                case BattlegroundsID:
                                    // Get battleground info from database to check restrictions
                                    DbBattleground battleground = GameServer.KeepManager.GetBattleground(299); // Thidranki BT
                                    if (player.Client.Account.PrivLevel > 1)
                                    {
                                        // Staff members bypass all restrictions
                                        PortLocation = new GameLocation("Old Thidranki Mid", 238, 570761, 605899, 5760, 649);
                                    }
                                    else if (battleground != null)
                                    {
                                        // Check level and realm rank restrictions from battleground table
                                        if (player.Level >= battleground.MinLevel && player.Level <= battleground.MaxLevel && player.RealmLevel <= battleground.MaxRealmLevel)
                                        {
                                            PortLocation = new GameLocation("Old Thidranki Mid", 238, 570761, 605899, 5760, 649);
                                        }
                                        else
                                        {
                                            player.Out.SendMessage("You don't meet the requirements to enter this battleground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                        }
                                    }
                                    else
                                    {
                                        // Battleground not found in database - send error message
                                        player.Out.SendMessage("BG NOT FOUND: You cannot port to battleground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    }
                                    break;
                                case DarknessFallsID:
                                case DarknessSealsPortID:
                                    PortLocation = new GameLocation("DF Mid", 249, 18584, 18887, 22892);
                                    break;
                                case MidgardHousingEntID:
                                    PortLocation = new GameLocation("Housing Entrance Mid", 102, 526776, 561737, 3634, 3971);
                                    break;
                                case PersonalHouseID:
                                    House house = HouseMgr.GetHouseByPlayer(player);
                                    if (house == null)
                                    {
                                        goto case MidgardHousingEntID; // Fall through, port to housing entrance.
                                    }
                                    PortLocation = house.OutdoorJumpPoint;
                                    break;
                                case GuildHouseID:
                                    House guildHouse = HouseMgr.GetGuildHouseByPlayer(player);
                                    if (guildHouse == null)
                                    {
                                        goto case MidgardHousingEntID; // Fall through, port to housing entrance.
                                    }
                                    PortLocation = guildHouse.OutdoorJumpPoint;
                                    break;
                                case HearthBindID:
                                    if (!(player.BindHouseRegion > 0))
                                    {
                                        SayTo(player, "Sorry, you haven't set any house bind point yet.");
                                        goto case MidgardHousingEntID;
                                    }

                                    // Check if the house at the player's house bind location still exists
                                    var houses = HouseMgr.GetHousesCloseToSpot(
                                        (ushort) player.BindHouseRegion,
                                        player.BindHouseXpos, player.BindHouseYpos, 700);
                                    if (houses.Count == 0)
                                    {
                                        SayTo(player, "I'm afraid I can't teleport you to your hearth since the house at your house bind location has been torn down.");
                                        goto case MidgardHousingEntID;
                                    }

                                    // Check if the house at the player's house bind location contains a bind stone
                                    House targetHouse = houses[0];
                                    var hookpointItems = targetHouse.HousePointItems;
                                    Boolean hasBindstone = false;

                                    foreach (KeyValuePair<uint, DbHouseHookPointItem> targetHouseItem in hookpointItems)
                                    {
                                        if (((GameObject)targetHouseItem.Value.GameObject).GetName(0, false).ToLower().EndsWith("bindstone"))
                                        {
                                            hasBindstone = true;
                                            break;
                                        }
                                    }

                                    if (!hasBindstone)
                                    {
                                        SayTo(player, "I'm sorry to tell that the bindstone of your current house bind location has been removed, so I'm not able to teleport you there.");
                                        goto case MidgardHousingEntID;
                                    }

                                    if (!targetHouse.CanBindInHouse(player))
                                    {
                                        SayTo(player, "You're no longer allowed to bind at the house bindstone you've previously chosen, hence I'm not allowed to teleport you there.");
                                        goto case MidgardHousingEntID;
                                    }

                                    PortLocation = targetHouse.OutdoorJumpPoint;
                                    break;
                            }
                        }
                        break;
                    case eRealm.Hibernia:
                        if (medallion != null)
                        {
                            switch (medallion.Id_nb)
                            {
                                case OdinID:
                                    PortLocation = new GameLocation("Odin Hib", (int)ERegion.MidgardMainland, 596055, 581400, 6031);
                                    break;
                                case HadrianID:
                                    PortLocation = new GameLocation("Hadrian Hib", (int)ERegion.AlbionMainland, 605743, 293676, 4839);
                                    break;
                                case CainID:
                                    PortLocation = new GameLocation("Druim Cain Hib", (int)ERegion.HiberniaMainland, 421788, 486493, 1824);
                                    break;
                                case HomeRealmID:
                                    if (player.CurrentRegionID == (int)ERegion.HiberniaMainland && (FrontierPortalService.HibPrimaryActive || FrontierPortalService.HibSecondaryActive))
                                        PortLocation = FrontierPortalService.HibPrimaryActive ? FrontierPortalService.HibPrimaryLocation : FrontierPortalService.HibSecondaryLocation;
                                    else
                                        PortLocation = new GameLocation("Home Realm Hib", (int)ERegion.HiberniaMainland, 426159, 341332, 2406, 2509);
                                    break;
                                case HomeID:
                                    PortLocation = new GameLocation("Home Hib", (int)ERegion.HiberniaMainland, 334386, 420071, 5184);
                                    break;
                                case CityID:
                                    PortLocation = new GameLocation("City Hib", 201, 34140, 32058, 8047);
                                    break;
                                case KeepID:
                                    if (!IsAllowedToKeepJump(player))
                                    {
                                        break;
                                    }
                                    PortLocation = new GameLocation("Dun nGed", (int)ERegion.HiberniaMainland, 397316, 399496, 4328, 3030);
                                    break;
                                case BattlegroundsID:
                                    // Get battleground info from database to check restrictions
                                    DbBattleground battleground = GameServer.KeepManager.GetBattleground(299); // Thidranki BT
                                    if (player.Client.Account.PrivLevel > 1)
                                    {
                                        // Staff members bypass all restrictions
                                        PortLocation = new GameLocation("Old Thidranki Hib", 238, 533604, 599349, 5808, 3530);
                                    }
                                    else if (battleground != null)
                                    {
                                        // Check level and realm rank restrictions from battleground table
                                        if (player.Level >= battleground.MinLevel && player.Level <= battleground.MaxLevel &&
                                            player.RealmLevel <= battleground.MaxRealmLevel)
                                        {
                                            PortLocation = new GameLocation("Old Thidranki Hib", 238, 533604, 599349, 5808, 3530);
                                        }
                                        else
                                        {
                                            player.Out.SendMessage("You don't meet the requirements to enter this battleground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                        }
                                    }
                                    else
                                    {
                                        // Battleground not found in database - send error message
                                        player.Out.SendMessage("BG NOT FOUND: You cannot port to battleground.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    }
                                    break;
                                case DarknessFallsID:
                                case DarknessSealsPortID:
                                    PortLocation = new GameLocation("DF Hib", 249, 46385, 40298, 21357);
                                    break;
                                case HiberniaHousingEntID:
                                    PortLocation = new GameLocation("Housing Entrance Hib", 202, 555117, 526463, 3012, 1045);
                                    break;
                                case PersonalHouseID:
                                    House house = HouseMgr.GetHouseByPlayer(player);
                                    if (house == null)
                                    {
                                        goto case HiberniaHousingEntID; // Fall through, port to housing entrance.
                                    }
                                    PortLocation = house.OutdoorJumpPoint;
                                    break;
                                case GuildHouseID:
                                    House guildHouse = HouseMgr.GetGuildHouseByPlayer(player);
                                    if (guildHouse == null)
                                    {
                                        goto case HiberniaHousingEntID; // Fall through, port to housing entrance.
                                    }
                                    PortLocation = guildHouse.OutdoorJumpPoint;
                                    break;
                                case HearthBindID:
                                    if (!(player.BindHouseRegion > 0))
                                    {
                                        SayTo(player, "Sorry, you haven't set any house bind point yet.");
                                        goto case HiberniaHousingEntID;
                                    }

                                    // Check if the house at the player's house bind location still exists
                                    var houses = HouseMgr.GetHousesCloseToSpot(
                                        (ushort) player.BindHouseRegion,
                                        player.BindHouseXpos, player.BindHouseYpos, 700);
                                    if (houses.Count == 0)
                                    {
                                        SayTo(player, "I'm afraid I can't teleport you to your hearth since the house at your house bind location has been torn down.");
                                        goto case HiberniaHousingEntID;
                                    }

                                    // Check if the house at the player's house bind location contains a bind stone
                                    House targetHouse = houses[0];
                                    var hookpointItems = targetHouse.HousePointItems;
                                    Boolean hasBindstone = false;

                                    foreach (KeyValuePair<uint, DbHouseHookPointItem> targetHouseItem in hookpointItems)
                                    {
                                        if (((GameObject)targetHouseItem.Value.GameObject).GetName(0, false).ToLower().EndsWith("bindstone"))
                                        {
                                            hasBindstone = true;
                                            break;
                                        }
                                    }

                                    if (!hasBindstone)
                                    {
                                        SayTo(player, "I'm sorry to tell that the bindstone of your current house bind location has been removed, so I'm not able to teleport you there.");
                                        goto case HiberniaHousingEntID;
                                    }

                                    if (!targetHouse.CanBindInHouse(player))
                                    {
                                        SayTo(player, "You're no longer allowed to bind at the house bindstone you've previously chosen, hence I'm not allowed to teleport you there.");
                                        goto case HiberniaHousingEntID;
                                    }

                                    PortLocation = targetHouse.OutdoorJumpPoint;
                                    break;
                            }
                        }
                        break;
                }

                if (PortLocation != null)
                {
                    if (Properties.REALM_SWITCHING_ENABLED)
                    {
                        // Get the target zone
                        Zone targetZone = WorldMgr.GetRegion(PortLocation.RegionID)?.GetZone(PortLocation.X, PortLocation.Y);

                        // Check if target is RvR zone and player cannot access it
                        if (targetZone != null && targetZone.IsRvR && !RealmSwitchingTimer.CanAccessRvR(player))
                        {
                            double timeLeft = RealmSwitchingTimer.GetTimeLeftOnTimer(player);
                            string message = string.Format(Properties.REALM_SWITCH_RVR_DENIED_MESSAGE, Math.Ceiling(timeLeft));

                            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            player.Out.SendMessage("You cannot enter this RvR zone due to realm switching restrictions.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);


                            if (Properties.LOG_REALM_SWITCHING)
                            {
                                log.Info($"Player {player.Name} denied access to RvR zone via zonepoint due to realm switching timer");
                            }

                            return; // Don't teleport the player
                        }
                    }

                    player.Inventory.RemoveItem(medallion);
                    player.MoveTo(PortLocation);
                }
            }
        }
        public override bool AddToWorld()
        {
            if (Brain is not MainTeleporterBrain)
                SetOwnBrain(new MainTeleporterBrain());

            if (!base.AddToWorld())
                return false;

            if (PORT_SPELL == null)
            {
                PORT_SPELL = new Spell(new DbSpell
                {
                    ClientEffect = 4369,
                    CastTime = 5,
                    Icon = 4369,
                    Duration = 0,
                    Target = eSpellTarget.SELF.ToString(),
                    Type = eSpellType.SpecArmorFactorBuff.ToString(),
                    Name = "TELEPORTER_EFFECT",
                    RecastDelay = 0 
                }, 0);
            }
            
            if (SECOND_PORT_SPELL == null)
            {
                SECOND_PORT_SPELL = new Spell(new DbSpell
                {
                    ClientEffect = 4369,
                    CastTime = 5,
                    Icon = 4369,
                    Duration = 0,
                    Target = eSpellTarget.SELF.ToString(),
                    Type = eSpellType.SpecArmorFactorBuff.ToString(),
                    Name = "TELEPORTER_EFFECT",
                    RecastDelay = 0
                }, 0);
            }

            if (Realm == eRealm.None)
                Realm = eRealm.Albion;

            Level = 100;

            switch (Realm)
            {
                case eRealm.Albion:
                    Name = "Master Visur";
                    Model = 63;
                    LoadEquipmentTemplateFromDatabase("visur");
                    break;
                case eRealm.Hibernia:
                    Name = "Glasny";
                    Model = 342;
                    SetEquipmentTemplateForHibernia();
                    break;
                case eRealm.Midgard:
                    Name = "Stor Gothi Annark";
                    Model = 153;
                    SetEquipmentTemplateForMidgard();
                    break;
            }

            BroadcastLivingEquipmentUpdate();

            return true;
        }

        private void SetEquipmentTemplateForAlbion()
        {
            GameNpcInventoryTemplate template = new GameNpcInventoryTemplate();
            template.AddNPCEquipment(eInventorySlot.Cloak, 57, 66);
            template.AddNPCEquipment(eInventorySlot.TorsoArmor, 1005, 86);
            template.AddNPCEquipment(eInventorySlot.LegsArmor, 140, 6);
            template.AddNPCEquipment(eInventorySlot.ArmsArmor, 141, 6);
            template.AddNPCEquipment(eInventorySlot.HandsArmor, 142, 6);
            template.AddNPCEquipment(eInventorySlot.FeetArmor, 143, 6);
            template.AddNPCEquipment(eInventorySlot.TwoHandWeapon, 1166);
            Inventory = template.CloseTemplate();
        }

        private void SetEquipmentTemplateForHibernia()
        {
            GameNpcInventoryTemplate template = new GameNpcInventoryTemplate();
            template.AddNPCEquipment(eInventorySlot.TorsoArmor, 66, 7);
            template.AddNPCEquipment(eInventorySlot.HandsArmor, 381);
            template.AddNPCEquipment(eInventorySlot.FeetArmor, 402);
            Inventory = template.CloseTemplate();
        }

        private void SetEquipmentTemplateForMidgard()
        {
            GameNpcInventoryTemplate template = new GameNpcInventoryTemplate();
            template.AddNPCEquipment(eInventorySlot.Cloak, 57, 26);
            template.AddNPCEquipment(eInventorySlot.TorsoArmor, 245, 26);
            template.AddNPCEquipment(eInventorySlot.LegsArmor, 246, 26);
            template.AddNPCEquipment(eInventorySlot.HandsArmor, 248, 26);
            template.AddNPCEquipment(eInventorySlot.FeetArmor, 249, 26);
            Inventory = template.CloseTemplate();
        }

        private bool IsAllowedToKeepJump(GamePlayer player)
        {
            var keeps = new List<int>();
            switch (player.Realm)
            {
                case eRealm.Albion:
                    keeps.AddRange(new[] { 55, 56, 51 }); break;
                case eRealm.Midgard:
                    keeps.AddRange(new[] { 81, 80, 79 }); break;
                case eRealm.Hibernia:
                    keeps.AddRange(new[] { 105, 106, 103 }); break;
            }

            return keeps.All(keepId => 
            {
                var keep = GameServer.KeepManager.GetKeepByID(keepId);
                return keep.Realm == player.Realm && !keep.InCombat;
            });
        }

       public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player) || GameRelic.IsPlayerCarryingRelic(player) || player == null || (player.Realm != this.Realm && player.Client.Account.PrivLevel == 1))
                return false;

            TurnTo(player, 600);

            // Ensure timers are initialized
            if (castTimer == null)
            {
                castTimer = new(this, CastTimerCallback);
                castTimer.Start(ReportInterval * 1000); // Start with the full interval if not already started
            }
            if (followupTimer == null)
            {
                followupTimer = new(this, CastTimerCallback);
                // Note: followupTimer might not need to be started here if it's only for SECOND_PORT_SPELL
            }

            long currentTime = GameLoop.GameLoopTime;
            long timeToPortSpell = castTimer.NextTick - currentTime;
            long timeToSecondPortSpell = followupTimer.NextTick - currentTime;
            
            // Adjust the window for PORT_SPELL
            const long beforeWindow = 12000; // 11 seconds before in milliseconds
            const long afterWindow = 9000;  // 9 seconds after in milliseconds

            // Check if we're within the window for PORT_SPELL
            if ((timeToPortSpell <= afterWindow && timeToPortSpell >= -beforeWindow))
            {
                // No interaction or message during this time
                return false;
            }

            // Now check for SECOND_PORT_SPELL, but only if we're not in the PORT_SPELL window
            if (timeToSecondPortSpell <= afterWindow && timeToSecondPortSpell >= -beforeWindow)
            {
                // No interaction or message during SECOND_PORT_SPELL window
                return false;
            }

            // Calculate time for PORT_SPELL if outside the safety window
            long minutesToPortSpell = (timeToPortSpell / 1000) / 60;
            long secondsToPortSpell = (timeToPortSpell / 1000) % 60;

            // Calculate time for SECOND_PORT_SPELL if outside the safety window
            long minutesToSecondPortSpell = (timeToSecondPortSpell / 1000) / 60;
            long secondsToSecondPortSpell = (timeToSecondPortSpell / 1000) % 60;

            // Determine which spell is next to cast based on which timer has the least time remaining
            string nextSpellMessage;
            if (timeToPortSpell <= timeToSecondPortSpell)
            {
                nextSpellMessage = $"Hello Adventurer, our next portal ceremony starts in {(minutesToPortSpell > 0 ? $"{minutesToPortSpell} minutes " : "")}{secondsToPortSpell} seconds.";
            }
            else
            {
                nextSpellMessage = $"Hello Adventurer, our secondary portal ceremony starts in {(minutesToSecondPortSpell > 0 ? $"{minutesToSecondPortSpell} minutes " : "")}{secondsToSecondPortSpell} seconds.";
            }
            
            string reinforcementText = "";
                
            switch (player.Realm)
            {
                case eRealm.Albion:
                    reinforcementText = FrontierPortalService.AlbPrimaryActive
                        ? "Hadrian's Wall (Primary)"
                        : FrontierPortalService.AlbSecondaryActive
                            ? "Pennine Mountains (Secondary)"
                            : "Unavailable";
                    break;
                case eRealm.Midgard:
                    reinforcementText = FrontierPortalService.MidPrimaryActive
                        ? "Odin's Gate (Primary)"
                        : FrontierPortalService.MidSecondaryActive
                            ? "Jamtland Mountains (Secondary)"
                            : "Unavailable";
                    break;
                case eRealm.Hibernia:
                    reinforcementText = FrontierPortalService.HibPrimaryActive
                        ? "Emain Macha (Primary)"
                        : FrontierPortalService.HibSecondaryActive
                            ? "Breifine (Secondary)"
                            : "Unavailable";
                    break;
            }
            
            // Display message in the player's combat log
            player.Out.SendMessage(nextSpellMessage, eChatType.CT_System, eChatLoc.CL_ChatWindow);
            player.Out.SendMessage($"Our current home reinforcement location is: {reinforcementText}", eChatType.CT_System, eChatLoc.CL_ChatWindow);
            return true;
        }
    }
    public class MainTeleporterBrain : StandardMobBrain
    {
        public override void Think()
        {
            OFTeleporter teleporter = Body as OFTeleporter;

            if (teleporter.EffectList.Any(e => e.Name == "TELEPORTER_EFFECT") || teleporter.IsCasting)
                return;

            teleporter.StartTeleporting();
        }
    }

    public class AssistantTeleporterBrain : StandardMobBrain
    {
        public override void Think()
        {
            //do nothing
        }
    }
}