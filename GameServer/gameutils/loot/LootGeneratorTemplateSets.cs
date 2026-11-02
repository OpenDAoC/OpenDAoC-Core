using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Mvc.Rendering;
using NLog.Targets;

namespace DOL.GS
{
    public class LootListSet
    {
        /*
        public string LootListID
        {
            get;
            set;
        }*/
        public List<LootListSetItem> Items
        {
            get;
            set;
        } = new List<LootListSetItem>();
        public int LastItemIndex { get; internal set; }
    }
    public class LootListSetItem
    {
        public DbItemTemplate Item
        {
            get;
            set;
        }
        public long LastDropTime
        {
            get;
            set;
        }
        public long TotalDrops
        {
            get;
            set;
        }
        public byte Realm {
            get;
            set;
        }
    }
    /// <summary>
    /// TemplateLootGenerator
    /// This implementation uses LootTemplates to relate loots to a specific mob type.
    /// Used DB Tables:
    ///				MobxLootTemplate  (Relation between Mob and loottemplate
    ///				LootTemplate	(loottemplate containing possible loot items)
    /// </summary>
    public class LootGeneratorTemplateSets : LootGeneratorBase
    {
        private const string SpecialLootItemsProperty = "SPECIAL_LOOT_ITEMS";

        private static bool ContainsItemId(List<DbItemTemplate> items, string itemId)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Id_nb == itemId)
                    return true;
            }

            return false;
        }

        static ConcurrentDictionary<string, StaticLootList> StaticLootLists = new();

        static Dictionary<string, LootListSet> LootListSets = new();
        static Dictionary<string, List<string>> ItemXLootListIDs = new();

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// Map holding a list of DbItemTemplateIDs for each TemplateName
        /// 1:n mapping between loottemplateName and loottemplate entries
        /// </summary>
        protected static Dictionary<string, Dictionary<string, DbLootTemplate>> m_lootTemplates = null;

        /// <summary>
        /// Map holding the corresponding LootTemplateName for each MobName
        /// 1:n Mapping between Mob and LootTemplate
        /// </summary>
        protected static Dictionary<string, List<DbMobXLootTemplate>> m_mobXLootTemplates = null;

        /// <summary>
        /// Construct a new templategenerate and load its values from database.
        /// </summary>
        public LootGeneratorTemplateSets()
        {
            PreloadLootTemplates();
        }

        public static List<string> GetLootListIDsForItem(string itemIdnb)
        {
            if (!ItemXLootListIDs.ContainsKey(itemIdnb)) return new List<string>();
            return ItemXLootListIDs[itemIdnb];
        }
      
        public static Dictionary<string, DbLootTemplate> GetLootTemplatesForName(string name)
        {
            if (m_lootTemplates == null) return null;
            if (m_lootTemplates.ContainsKey(name.ToLower())) return m_lootTemplates[name.ToLower()];
            return null;
        }
        public static LootListSet GetSetForName(string name)
        {
            if (LootListSets == null) return null;
            if (LootListSets.ContainsKey(name.ToLower())) return LootListSets[name.ToLower()];
            return null;
        }
        public static List<DbItemTemplate> GetAllItems()
        {
            return LootListSets.Values.SelectMany(A => A.Items).Select(a => a.Item).Distinct().ToList();
        }
        public static Dictionary<string, LootListSet> GetAllSets()
        {
            return LootListSets;
        }
        public static void ReloadLootTemplates()
        {
            m_lootTemplates = null;
            m_mobXLootTemplates = null;
            LootListSets.Clear();
            PreloadLootTemplates();
        }


        /// <summary>
        /// Loads the loottemplates
        /// </summary>
        /// <returns></returns>
        protected static bool PreloadLootTemplates()
        {
            if (m_lootTemplates == null)
            {
                m_lootTemplates = new Dictionary<string, Dictionary<string, DbLootTemplate>>();
                Dictionary<string, DbItemTemplate> itemtemplates = new Dictionary<string, DbItemTemplate>();

                lock (m_lootTemplates)
                {
                    IList<DbLootTemplate> dbLootTemplates = null;

                    try
                    {
                        // TemplateName (typically the mob name), DbItemTemplateID, Chance

                        //Chance -999 = disabled
                        dbLootTemplates = GameServer.Database.SelectObjects<DbLootTemplate>(DB.Column("System").IsEqualTo("sets").Or(DB.Column("System").IsEqualTo(""))).ToList().Where(a => a.Chance != -999).ToList();
                        itemtemplates = GameServer.Database.SelectAllObjects<DbItemTemplate>()
                            .ToDictionary(k => k.Id_nb.ToLower());
                    }
                    catch (Exception e)
                    {
                        if (log.IsErrorEnabled)
                        {
                            log.Error("LootGeneratorTemplate: LootTemplates could not be loaded:", e);
                        }

                        return false;
                    }

                    if (dbLootTemplates != null)
                    {
                        Dictionary<string, DbLootTemplate> loot = null;

                        foreach (DbLootTemplate dbTemplate in dbLootTemplates)
                        {
                            if (!m_lootTemplates.TryGetValue(dbTemplate.TemplateName.ToLower(), out loot))
                            {
                                loot = new Dictionary<string, DbLootTemplate>();
                                m_lootTemplates[dbTemplate.TemplateName.ToLower()] = loot;
                            }

                            DbItemTemplate drop = null;

                            if (itemtemplates.ContainsKey(dbTemplate.ItemTemplateID.ToLower()))
                                drop = itemtemplates[dbTemplate.ItemTemplateID.ToLower()];

                            if (drop == null)
                            {
                                if (log.IsErrorEnabled)
                                    log.Error("ItemTemplate: " + dbTemplate.ItemTemplateID +
                                              " is not found, it is referenced from loottemplate: " +
                                              dbTemplate.TemplateName);
                            }
                            else
                            {
                                if (!loot.ContainsKey(dbTemplate.ItemTemplateID.ToLower()))
                                    loot.Add(dbTemplate.ItemTemplateID.ToLower(), dbTemplate);
                            }
                        }

                        
                        foreach (var kvp in m_lootTemplates)
                        {
                            //  m_lootTemplates[mob.LootListID.ToLower()];

                           // List<DbItemTemplate> items = new List<DbItemTemplate>();
                            List<LootListSetItem> listItems = new List<LootListSetItem>();
                            foreach (var lootTemplate in kvp.Value.Values)
                            {
                                DbItemTemplate drop =
                                    GameServer.Database.FindObjectByKey<DbItemTemplate>(lootTemplate.ItemTemplateID);
                                if (drop == null) continue;

                                //items.Add(drop);
                                listItems.Add(new LootListSetItem()
                                {
                                    Item = drop,
                                    Realm = (byte)drop.Realm,
                                    LastDropTime = GameLoop.GameLoopTime
                                });

                                if (!ItemXLootListIDs.ContainsKey(drop.Id_nb.ToLower()))
                                {

                                    ItemXLootListIDs[drop.Id_nb.ToLower()] = new List<string>()
                                    {
                                        lootTemplate.TemplateName.ToLower()
                                    };
                                } else
                                {
                                    ItemXLootListIDs[drop.Id_nb.ToLower()].Add(lootTemplate.TemplateName.ToLower());
                                }

                            }
                            listItems.Shuffle();
                            LootListSets[kvp.Key.ToLower()] = new LootListSet()
                            {

                                Items = listItems
                            };
                        }
                    }
                }

                log.Info("LootTemplates pre-loaded. " + LootListSets.Count + " LootListSets");
            }

            
            return true;
        }

        /// <summary>
        /// Reload the loot templates for this mob
        /// </summary>
        /// <param name="mob"></param>
        public override void Refresh(GameNPC mob)
        {
            if (mob == null)
                return;

            return;
            bool isDefaultLootTemplateRefreshed = false;

            // First see if there are any MobXLootTemplates associated with this mob

            var mxlts = DOLDB<DbMobXLootTemplate>.SelectObjects(DB.Column("MobName").IsEqualTo(mob.Name.ToLower()));

            if (mxlts != null)
            {
                lock (m_mobXLootTemplates)
                {
                    foreach (DbMobXLootTemplate mxlt in mxlts)
                    {
                        List<DbMobXLootTemplate> mobxLootTemplates;
                        if (!m_mobXLootTemplates.TryGetValue(mxlt.MobName.ToLower(), out mobxLootTemplates))
                        {
                            mobxLootTemplates = new List<DbMobXLootTemplate>();
                            m_mobXLootTemplates[mxlt.MobName.ToLower()] = mobxLootTemplates;
                        }

                        mobxLootTemplates.Add(mxlt);

                        RefreshLootTemplate(mxlt.LootTemplateName);


                        if (mxlt.LootTemplateName.ToLower() == mob.Name.ToLower())
                            isDefaultLootTemplateRefreshed = true;
                    }
                }
            }

            // now force a refresh of the mobs default loot template

            if (isDefaultLootTemplateRefreshed == false)
                RefreshLootTemplate(mob.Name);
        }

        protected void RefreshLootTemplate(string templateName)
        {
            lock (m_lootTemplates)
            {
                if (m_lootTemplates.ContainsKey(templateName.ToLower()))
                {
                    m_lootTemplates.Remove(templateName.ToLower());
                }
            }

            var lootTemplates =
                DOLDB<DbLootTemplate>.SelectObjects(DB.Column("TemplateName").IsEqualTo(templateName.ToLower()));

            if (lootTemplates != null)
            {
                lock (m_lootTemplates)
                {
                    if (m_lootTemplates.ContainsKey(templateName.ToLower()))
                    {
                        m_lootTemplates.Remove(templateName.ToLower());
                    }

                    Dictionary<string, DbLootTemplate> lootList = new Dictionary<string, DbLootTemplate>();

                    foreach (DbLootTemplate lt in lootTemplates)
                    {
                        if (lootList.ContainsKey(lt.ItemTemplateID.ToLower()) == false)
                        {
                            lootList.Add(lt.ItemTemplateID.ToLower(), lt);
                        }
                    }

                    m_lootTemplates.Add(templateName.ToLower(), lootList);
                }
            }
        }

        public static double GetLootChanceMult(GamePlayer player, GameNPC mob)
        {
            if (player == null) return 0;
            int con = player.GetConLevel(mob);
            double chanceMult = 1.0;
           
            switch (con)
            {
                case -3: //gray
                    chanceMult = 0;
                    break;
                case 0: //yellow
                    chanceMult = 1.0;
                    break;
                case 1: //org
                    chanceMult = 1.25;
                    break;
                case 2: //red
                    chanceMult = 1.50;
                    break;
                case 3: //purple
                    chanceMult = 2.0;
                    break;
            }
            if (player.Level <= 5 && chanceMult < 1)
            {
                chanceMult = 1;
            }
            if (con > 2.0)
            {
                chanceMult = 2.5;
            }
            /*
             * if (con <= -3) //gray
            {
                chanceMult = 0;
            } 
            else if (con <= -2) //green
            {
                chanceMult = 0.25;
            }
            else if (con <= -1) //blue
            {
                chanceMult = 0.75;
            }
            else if (con < 0.5) //yellow
            {
                chanceMult = 1.0;
            }
            else if (con <= 2.9) //orange
            {
                chanceMult = 1.25;
            }
            else if (con <= 2) //red
            {
                chanceMult = 1.50;
            }
            else if (con > 2) //purple
            {
                chanceMult = 2.0;
            }
            */
            return chanceMult;
        }


        public override int GetItemDropChance(DbLootTemplate lootTemplate, GameNPC mob, GameObject killer)
        {
            double lootChance = 5;
            if (killer is GamePlayer player)
            {
                if (mob.Level >= 0 && mob.Level <= 5)
                {
                    lootChance = 40;
                }
                else if (mob.Level >= 6 && mob.Level <= 15)
                {
                    lootChance = 30;
                }
                else if (mob.Level >= 16 && mob.Level <= 30)
                {
                    lootChance = 20;
                }
                else
                {
                    lootChance = 10;
                }

                // This roll is what decides whether a mob drops from its set at all, and sets are
                // almost entirely equippable gear, so raising it here is the gear half of the drop
                // chance realm standing bonus. It is taken against the level band rather than the
                // final number so the boost is not swallowed by the con and group multipliers
                // below. Monsters of level 5 and below are left alone: their drops are already
                // generous and worth nothing.
                if (mob.Level > 5)
                    lootChance *= RealmStandingBonusMgr.GetHighestForKill(mob, EStandingBonus.DropChance);

                if (mob.IsNamed)
                {
                    lootChance = lootChance * 5;
                    if (lootChance > 100) lootChance = 100;
                }

                double mult = GetLootChanceMult(player, mob);
                lootChance = (int)((double)lootChance * mult);
                if (player.Group != null)
                {
                    int grpCount = player.Group.MemberCount;
                    double percentageBoost = (1 + (grpCount * 0.05));
                    lootChance = (int)(lootChance * percentageBoost);
                }
            }
            if (mob?.AoEDoTDamageReceivedPercent > 0.8)
            {
                lootChance *= 0.5;
            }
            return (int)lootChance;
        }
        public override List<DbItemTemplate> GetLoot(LootList lootList, GameObject killer)
        {
            List<DbItemTemplate> loot = new List<DbItemTemplate>();

            // A bonus item has already won a roll of its own and drops on top of the set result, so
            // it is added before every early return and it does not consume one of the drop slots.
            loot.AddRange(lootList.BonusItems);

            if (lootList.DropCount == 0) return loot;

            if (lootList.m_setItems != null && lootList.m_setItems.Count > 0)
            {
                string normalizedLootListId = lootList.LootListID.ToLower();
                if (!LootListSets.ContainsKey(normalizedLootListId))
                {
                    return loot;
                }

                // Seeded with the bonus items so the normal pass cannot hand out a second copy of
                // one. The slots taken are counted separately, since a bonus item takes none.
                HashSet<string> addedItems = new(StringComparer.Ordinal);
                int normalDropsTaken = 0;

                foreach (DbItemTemplate bonusItem in lootList.BonusItems)
                    addedItems.Add(bonusItem.Id_nb);

                LootListSet set = LootListSets[normalizedLootListId];

                BTPlayer playerKiller = null;
                if (killer is BTPlayer)
                {
                    playerKiller = (BTPlayer)killer;
                }
                if (killer is GameNPC killerNpc && killerNpc.Brain != null && killerNpc.Brain is ControlledMobBrain killerBrain && killerBrain.Owner is BTPlayer)
                {
                    playerKiller = killerBrain.Owner as BTPlayer;
                }
                HashSet<string> specialLootItems = null;
                if (playerKiller == null)
                {
                    log.Error($"GetLoot in sets, killer is not gameplayer, might need a pet check?");

                }
                //30% chance to prioritise an item a player actually needs
                if (playerKiller != null && LootChanceSmoother.Chance(playerKiller, lootList.LootListID, "special-needs", 30) && lootList.m_setItems.Count >= 1)
                {
                    //this list might have to be shuffled?
                    List<BTPlayer> playersToCheck = new List<BTPlayer>();
                    if (playerKiller.Group == null)
                    {
                        playersToCheck.Add(playerKiller);
                    } else
                    {
                        playersToCheck.AddRange(playerKiller.Group.GetPlayersInTheGroup().Select(a => a as BTPlayer));
                    }
                    //playerKiller.Out.SendMessage($"playersToCheck {playersToCheck.Count}", eChatType.CT_Loot, eChatLoc.CL_ChatWindow);
                    foreach (BTPlayer player in playersToCheck)
                    {
                        if (normalDropsTaken >= lootList.DropCount) break;
                        foreach (var item in set.Items.OrderBy(a => System.Guid.NewGuid().ToString()))
                        {
                            if (!GlobalConstants.IsArmor(item.Item.Object_Type) && !GlobalConstants.IsWeapon(item.Item.Object_Type))
                            {
                                continue;
                            }
                            if (addedItems.Contains(item.Item.Id_nb)) continue;

                            if (!ContainsItemId(lootList.m_setItems, item.Item.Id_nb)) continue;

                            specialLootItems ??= playerKiller.TempProperties.GetProperty<HashSet<string>>(SpecialLootItemsProperty);
                            if (specialLootItems != null && specialLootItems.Contains(item.Item.Id_nb))
                            {
                                //playerKiller.Out.SendMessage($"Already had special loot", eChatType.CT_Loot, eChatLoc.CL_ChatWindow);

                                continue;
                            }
                            //playerKiller.Out.SendMessage($"ahhh", eChatType.CT_Loot, eChatLoc.CL_ChatWindow);

                            bool isItemSpecialEnough = false;

                            if (!BTUtils.IsItemGoodForPlayer(playerKiller, item.Item))
                                continue;

                            item.TotalDrops += 1;
                            loot.Add(item.Item);
                            addedItems.Add(item.Item.Id_nb);
                            normalDropsTaken++;
                            //playerKiller.Out.SendMessage($"Pushed {item.Item.Name} to the front of the queue due to special 30% chance", eChatType.CT_Loot, eChatLoc.CL_ChatWindow);
                            specialLootItems ??= new HashSet<string>(StringComparer.Ordinal);
                            specialLootItems.Add(item.Item.Id_nb);
                            playerKiller.TempProperties.SetProperty(SpecialLootItemsProperty, specialLootItems);
                            break; //only add 1 of these items
                        }
                    }
                }
                for (int i = normalDropsTaken; i < lootList.DropCount && i < lootList.m_setItems.Count; i++)
                {

                    var item = set.Items.Where(a => !addedItems.Contains(a.Item.Id_nb) && lootList.m_setItems.Select(i => i.Id_nb).Contains(a.Item.Id_nb)).OrderBy(a => a.TotalDrops).Take(2).OrderBy(a => System.Guid.NewGuid()).FirstOrDefault();
                    if (item == null) continue;

                    item.TotalDrops += 1;
                    loot.Add(item.Item);
                    addedItems.Add(item.Item.Id_nb);
                }
                return loot;
            }
            return loot;
        }
        public override LootList GenerateLoot(GameNPC mob, GameObject killer)
        {
            LootList loot = base.GenerateLoot(mob, killer);

            string XPItemKey = "XP_Item";
            string XPItemDroppersKey = "XP_Item_Droppers";

            try
            {
                GamePlayer player = null;

                if (killer is GamePlayer)
                {
                    player = killer as GamePlayer; 
                }
                else if (killer is GameNPC && (killer as GameNPC).Brain is IControlledBrain)
                {
                    player = ((killer as GameNPC).Brain as ControlledMobBrain).GetPlayerOwner();
                }

                // allow the leader to decide the loot realm
                if (player != null && player.Group != null)
                {
                    player = player.Group.Leader;
                }

                GamePlayer highestLevelKiller = null;
                lock (mob.XpGainersLock)
                {
                    foreach (GameObject gainer in mob.XPGainers.Keys)
                    {
                        GamePlayer pp = null;

                        if (gainer is GamePlayer)
                        {
                            pp = gainer as GamePlayer;
                        }
                        else if (gainer is GameNPC)
                        {
                            IControlledBrain brain = ((GameNPC)gainer).Brain as IControlledBrain;
                            if (brain != null)
                            {
                                pp = brain.GetPlayerOwner();
                            }
                        }
                        if (highestLevelKiller == null || (pp != null && pp.Level > highestLevelKiller.Level))
                            highestLevelKiller = pp;
                    }
                }

                double lootChanceMult = GetLootChanceMult(highestLevelKiller, mob);



                if (string.IsNullOrEmpty(mob.LootListID))
                {
                    mob.LootListID = mob.Name.ToLower();
                }
                loot.LootListID = mob.LootListID;
                if (player != null)
                {
                    List<DbMobXLootTemplate> killedMobXLootTemplates = null;

                    string normalizedLootListId = mob.LootListID.ToLower();
                    if (LootListSets.ContainsKey(normalizedLootListId))
                    {
                        LootListSet set = LootListSets[normalizedLootListId];
                        if (set == null)
                        {
                            return loot;
                        }

                        //loot.DropCount = Math.Max(1, (int)((double)set.Items.Count / 5));
                        loot.DropCount = 1;
                        if (mob.Level <= 4)
                        {
                            loot.DropCount = Util.Random(1, 2);
                        } else
                        {
                            int threeChance = mob.IsNamed ? 30 : 5;
                            int twoChance = mob.IsNamed ? 60 : 5;
                            if (LootChanceSmoother.Chance(player, mob.LootListID, "drop-count-3", threeChance))
                            {
                                loot.DropCount = 3;
                            }
                            else if (LootChanceSmoother.Chance(player, mob.LootListID, "drop-count-2", twoChance))
                            {
                                loot.DropCount = 2;
                            } else
                            {
                                loot.DropCount = 1;
                            }
                        }
                        if (mob.Level > 60 && mob.IsNamed)
                        {
                            loot.DropCount = 1;
                            lock (mob.XpGainersLock)
                            {
                                loot.DropCount = Math.Max(1, mob.XPGainers.Count / 2);
                               // loot.DropCount = Math.Max(1, 50 / 3);
                            }
                        }
                        int chance = GetItemDropChance(null, mob, killer);

                        // A remains trophy has no chance of its own here: this generator gates the
                        // whole set on one roll and then picks from it, so the realm standing bonus
                        // cannot scale a per item number the way it does for static loot. It gets
                        // its own roll instead, worth the share of the trophy's real chance that
                        // the bonus adds, and it is taken before the set gate so that a bonus
                        // trophy can still drop on a kill that produced no set loot at all.
                        TryAddStandingBonusRemains(loot, set, mob, player, killer, chance);

                        if (!LootChanceSmoother.Chance(player, mob.LootListID, "set-drop", chance))
                        {
                            return loot;
                        }
                        foreach (var item in set.Items)
                        {
                            if (item.Realm == 0 || item.Realm == (byte)killer.Realm)
                            {
                                DbItemTemplate drop = item.Item;

                                if (drop != null && (drop.Realm == (int)player.Realm || drop.Realm == 0 ||
                                                        player.CanUseCrossRealmItems))
                                {

                                    loot.AddToSet(drop, 1);
                                }
                                else
                                {
                                    if (drop == null)
                                    {

                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                log.ErrorFormat("Error in LootGeneratorTemplate for mob {0}.  Exception: {1} {2}", mob.Name, ex.Message,
                    ex.StackTrace);
            }

            return loot;
        }

        /// <summary>
        /// Gives a remains trophy in this mob's set an extra roll when somebody the kill rewards
        /// holds <see cref="EStandingBonus.DropChance"/>. The trophy's real chance is the set
        /// gate times its share of the drop slots, and the roll is worth the fraction of that the
        /// bonus adds, so the lift stays proportional however large the set is. One pass over the
        /// set counts the eligible items and picks uniformly among the trophies in it, so nothing
        /// is allocated for the overwhelming majority of kills where nobody holds the bonus.
        /// </summary>
        private static void TryAddStandingBonusRemains(LootList loot, LootListSet set, GameNPC mob, GamePlayer player, GameObject killer, int setGateChance)
        {
            double multiplier = DropChancePolicy.GetHighestMultiplier(mob);

            if (multiplier <= RealmStandingBonusMgr.NoBonus || set?.Items == null)
                return;

            int eligibleCount = 0;
            int trophiesSeen = 0;
            DbItemTemplate chosenTrophy = null;

            foreach (LootListSetItem item in set.Items)
            {
                if (!IsEligibleSetItem(item, player, killer))
                    continue;

                eligibleCount++;

                if (!DropChancePolicy.IsRemainsTrophy(item.Item.Id_nb))
                    continue;

                // Reservoir sample so a set holding several trophies picks one of them evenly
                // without building a candidate list.
                trophiesSeen++;

                if (Util.Random(1, trophiesSeen) == 1)
                    chosenTrophy = item.Item;
            }

            if (chosenTrophy == null)
                return;

            double rollChance = DropChancePolicy.GetSetBonusRollChance(setGateChance, loot.DropCount, eligibleCount, multiplier);

            if (Util.RandomDouble() < rollChance)
                loot.AddBonus(chosenTrophy);
        }

        /// <summary>
        /// The realm test the set population pass applies, taken on its own so the bonus roll counts
        /// exactly the items that pass could have dropped.
        /// </summary>
        private static bool IsEligibleSetItem(LootListSetItem item, GamePlayer player, GameObject killer)
        {
            if (item?.Item == null || (item.Realm != 0 && item.Realm != (byte) killer.Realm))
                return false;

            return item.Item.Realm == (int) player.Realm || item.Item.Realm == 0 || player.CanUseCrossRealmItems;
        }

        private GamePlayer CheckGroupForValidXpTimer(String xpItemKey, int dropCooldown, GamePlayer player)
        {
            //check if any group member has a valid timer to use
            foreach (GamePlayer groupMember in player.Group.GetPlayersInTheGroup())
            {
                if ((player.CurrentZone != groupMember.CurrentZone) ||
                    player.CurrentRegion != groupMember.CurrentRegion) continue;
                if (player.GetDistance(groupMember) > WorldMgr.MAX_EXPFORKILL_DISTANCE) continue;
                long tempProp = groupMember.TempProperties.GetProperty<long>(xpItemKey, 0);
                if (tempProp == 0 || tempProp + dropCooldown < GameLoop.GameLoopTime)
                    return groupMember;
            }

            return null;
        }

        /// <summary>
        /// Add all loot templates specified in MobXLootTemplate for an entry in LootTemplates
        /// If the item has a 100% drop chance add it as a fixed drop to the loot list.
        /// </summary>
        /// <param name="mobXLootTemplate">Entry in MobXLootTemplate.</param>
        /// <param name="lootTemplates">List of all DbItemTemplates this mob can drop and the chance to drop</param>
        /// <param name="lootList">List to hold loot.</param>
        /// <param name="player">Player used to determine realm</param>
        /// <returns>lootList (for readability)</returns>
        private LootList GenerateLootFromMobXLootTemplates(DbMobXLootTemplate mobXLootTemplates,
            List<DbLootTemplate> lootTemplates, LootList lootList, GamePlayer player)
        {
            if (mobXLootTemplates == null || lootTemplates == null || player == null)
                return lootList;

            // Using Name + Realm (if ALLOW_CROSS_REALM_ITEMS) for the key to try and prevent duplicate drops

            Dictionary<string, DbLootTemplate> templateList = null;

            if (m_lootTemplates.ContainsKey(mobXLootTemplates.MobName.ToLower()))
            {
                templateList = m_lootTemplates[mobXLootTemplates.MobName.ToLower()];
            }

            if (templateList != null)
            {
                foreach (DbLootTemplate lootTemplate in templateList.Values)
                {
                    DbItemTemplate drop = GameServer.Database.FindObjectByKey<DbItemTemplate>(lootTemplate.ItemTemplateID);

                    if (drop != null && (drop.Realm == (int) player.Realm || drop.Realm == 0 ||
                                         player.CanUseCrossRealmItems))
                    {
                        if (lootTemplate.Chance == 100)
                        {
                            // Added support for specifying drop count in LootTemplate rather than relying on MobXLootTemplate DropCount
                            if (lootTemplate.Count > 0)
                                lootList.AddFixed(drop, lootTemplate.Count);
                            else
                                lootList.AddFixed(drop, mobXLootTemplates.DropCount);
                        }
                        else
                        {
                            lootTemplates.Add(lootTemplate);
                            lootList.DropCount = Math.Max(lootList.DropCount, mobXLootTemplates.DropCount);
                        }
                    }
                }
            }

            return lootList;
        }
    }
}
