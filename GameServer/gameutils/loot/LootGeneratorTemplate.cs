using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.PacketHandler;
using Microsoft.Extensions.Caching.Memory;

namespace DOL.GS
{
    public class StaticLootList
    {
        public string TemplateName
        {
            get;
            set;
        }
        public double Probabilities
        {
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
    public class LootGeneratorTemplate : LootGeneratorBase
    {

        private static readonly log4net.ILog log =
            log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// Map holding a list of DbItemTemplateIDs for each TemplateName
        /// 1:n mapping between loottemplateName and loottemplate entries
        /// </summary>
        protected static Dictionary<string, List<DbLootTemplate>> m_lootTemplates = null;


        private static IMemoryCache _cache;
        /// <summary>
        /// Construct a new templategenerate and load its values from database.
        /// </summary>
        public LootGeneratorTemplate()
        {
            PreloadLootTemplates();
            _cache = new MemoryCache(new MemoryCacheOptions());
        }

        public static List<DbLootTemplate> GetLootTemplatesForName(string name)
        {
            if (m_lootTemplates == null) return new();
            if (m_lootTemplates.ContainsKey(name.ToLower())) return m_lootTemplates[name.ToLower()];
            return new();
        }
        public static void ReloadLootTemplates()
        {
            m_lootTemplates = null;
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
                m_lootTemplates = new Dictionary<string, List<DbLootTemplate>>();
                Dictionary<string, DbItemTemplate> itemtemplates = new Dictionary<string, DbItemTemplate>();

                lock (m_lootTemplates)
                {
                    IList<DbLootTemplate> dbLootTemplates = null;

                    try
                    {
                        // TemplateName (typically the mob name), DbItemTemplateID, Chance
                        dbLootTemplates = GameServer.Database.SelectObjects<DbLootTemplate>(DB.Column("System").IsEqualTo("static")).ToList();
                        Console.WriteLine($"dbLootTemplates {dbLootTemplates.Count} static");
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

                        m_lootTemplates = dbLootTemplates.GroupBy(a => a.TemplateName.ToLower()).ToDictionary(a => a.Key, a => a.ToList());
                         
                    }
                }

                log.Info("LootTemplates pre-loaded.");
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

            bool isDefaultLootTemplateRefreshed = false;
             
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
                DOLDB<DbLootTemplate>.SelectObjects(DB.Column("TemplateName").IsEqualTo(templateName.ToLower()).And(DB.Column("System").IsEqualTo("static")));


            if (m_lootTemplates.ContainsKey(templateName.ToLower()))
            {
                m_lootTemplates[templateName.ToLower()] = lootTemplates.ToList();
            } else
            {
                m_lootTemplates.Add(templateName.ToLower(), lootTemplates.ToList());
            }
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
                lock (mob.XPGainers.SyncRoot)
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

                double lootChanceMult = 1;



                if (mob.LootListID == null)
                {
                    mob.LootListID = "";
                }
                loot.LootListID = mob.LootListID;
                if (player != null)
                {
                    if (true)
                    { 
                        List< DbLootTemplate> lootTemplatesToDrop = null;
                        if (m_lootTemplates.ContainsKey(mob.LootListID.ToLower()))
                        {
                            lootTemplatesToDrop = m_lootTemplates[mob.LootListID.ToLower()];
                        }
                        if (lootTemplatesToDrop != null)
                        {
                            loot.ItemListCount = lootTemplatesToDrop.Count;
                            List<DbLootTemplate> timedDrops = new List<DbLootTemplate>();

                   
                            long dropChan = 0;
                            long tmp = 0;
                            foreach (DbLootTemplate lootTemplate in lootTemplatesToDrop)
                            {
                                DbItemTemplate drop =
                                    GameServer.Database.FindObjectByKey<DbItemTemplate>(lootTemplate.ItemTemplateID);

                                if (drop != null && (drop.Realm == (int) player.Realm || drop.Realm == 0 ||
                                                        player.CanUseCrossRealmItems))
                                {
                                    int lootChance = lootTemplate.Chance;
                                    lootChance = (int)((double)lootChance * lootChanceMult);

                                    if (player is BTPlayer btp)
                                    {
                                        int rhTier = btp.GetRealmHonorSkillTier(ERealmHonorSkills.Huntsman_LootChance);
                                        if (rhTier > 0)
                                        {
                                            lootChance += rhTier;
                                        }
                                    }

                                    if (player.Group != null)
                                    {
                                        int grpCount = player.Group.MemberCount;
                                        double percentageBoost = (1 + (grpCount * 0.05));
                                        lootChance = (int)(lootChance * percentageBoost);
                                    }

                                    if (lootChance < 0)
                                    {
                                        timedDrops.Add(lootTemplate);
                                    }
                                    else if (lootChance == 100)
                                    {
                                        loot.AddFixed(drop, lootTemplate.Count);
                                    }
                                    else
                                    {
                                        loot.AddRandom(lootChance, drop, 1);
                                    }
                                }
                            }

                            if (timedDrops.Count > 0)
                            {
                                DbLootTemplate
                                    lootTemplate =
                                        timedDrops[
                                            Util.Random(timedDrops.Count - 1)]; //randomly pick one available drop

                                lock (player._xpGainersLock)
                                {
                                    DbItemTemplate drop =
                                        GameServer.Database.FindObjectByKey<DbItemTemplate>(lootTemplate
                                            .ItemTemplateID);
                                    int dropCooldown =
                                        lootTemplate.Chance * -1 * 60 * 1000; //chance time in minutes
                                    long tempProp =
                                        player.TempProperties.GetProperty<long>(XPItemKey); //check if our loot has dropped for player
                                    List<string> itemsDropped =
                                        player.TempProperties
                                            .GetProperty<List<string>>(
                                                XPItemDroppersKey); //check our list of dropped monsters
                                    if (itemsDropped == null) itemsDropped = new List<string>();
                                    GamePlayer GroupedTimerToUse = null;

                                    if (player.Group != null)
                                        GroupedTimerToUse =
                                            CheckGroupForValidXpTimer(XPItemKey, dropCooldown, player);

                                    //if we've never dropped an item, or our cooldown is up, drop an item
                                    if (tempProp == 0 ||
                                        tempProp + dropCooldown < GameLoop.GameLoopTime)
                                    {
                                        long nextDropTime = GameLoop.GameLoopTime;

                                        /*
                                        AccountXRealmLoyalty realmLoyalty =
                                            DOLDB<AccountXRealmLoyalty>.SelectObject(DB.Column("AccountID")
                                                .IsEqualTo(player.Client.Account.ObjectId)
                                                .And(DB.Column("Realm").IsEqualTo(player.Realm)));*/
                                        var realmLoyalty = LoyaltyManager.GetPlayerRealmLoyalty(player);
                                        if (realmLoyalty != null && realmLoyalty.Days > 0)
                                        {
                                            int tmpLoyal = realmLoyalty.Days > 30
                                                ? 30
                                                : realmLoyalty.Days;
                                            nextDropTime -=
                                                tmpLoyal *
                                                1000; //reduce cooldown by 1s per loyalty day up to 30s cap
                                        }

                                        var numRelics = RelicMgr.GetRelicCount(player.Realm);
                                        if (numRelics > 0) nextDropTime -= 10000 * numRelics;

                                        loot.AddFixed(drop, lootTemplate.Count);
                                        player.TempProperties.SetProperty(XPItemKey, nextDropTime);

                                        itemsDropped.Clear();
                                        player.TempProperties.SetProperty(XPItemDroppersKey, itemsDropped);
                                    }
                                    else if (GroupedTimerToUse != null)
                                    {
                                        long nextDropTime = GameLoop.GameLoopTime;
                                        /*
                                        AccountXRealmLoyalty realmLoyalty =
                                            DOLDB<AccountXRealmLoyalty>.SelectObject(DB.Column("AccountID")
                                                .IsEqualTo(GroupedTimerToUse.Client.Account.ObjectId)
                                                .And(DB.Column("Realm").IsEqualTo(player.Realm)));*/
                                        var realmLoyalty = LoyaltyManager.GetPlayerRealmLoyalty(GroupedTimerToUse);
                                        if (realmLoyalty != null && realmLoyalty.Days > 0)
                                        {
                                            int tmpLoyal = realmLoyalty.Days > 30
                                                ? 30
                                                : realmLoyalty.Days;
                                            nextDropTime -=
                                                tmpLoyal *
                                                1000; //reduce cooldown by 1s per loyalty day up to 30s cap
                                        }

                                        loot.AddFixed(drop, lootTemplate.Count);
                                        GroupedTimerToUse.TempProperties.SetProperty(XPItemKey, nextDropTime);

                                        itemsDropped.Clear();
                                        GroupedTimerToUse.TempProperties.SetProperty(XPItemDroppersKey,
                                            itemsDropped);
                                    }
                                    //else if this drop cycle has not seen this item, reduce global cooldown
                                    else if (!itemsDropped.Contains(drop.Name))
                                    {
                                        itemsDropped.Add(drop.Name);
                                        tempProp -= 20 * 1000; //take 20 seconds off cooldown
                                        player.TempProperties.SetProperty(XPItemKey, tempProp);
                                        player.TempProperties.SetProperty(XPItemDroppersKey, itemsDropped);
                                        tmp = tempProp;
                                        dropChan = dropCooldown;
                                    }
                                }
                            }

                            if (tmp > 0 && dropChan > 0)
                            {
                                long timeDifference = GameLoop.GameLoopTime - (tmp + dropChan);
                                timeDifference *= -1;
                                //"PvE Time Remaining: " + TimeSpan.FromMilliseconds(pve).Hours + "h " + TimeSpan.FromMilliseconds(pve).Minutes + "m " + TimeSpan.FromMilliseconds(pve).Seconds + "s");
                                if (timeDifference > 0)
                                    player.Out.SendMessage(
                                        TimeSpan.FromMilliseconds(timeDifference).Hours + "h " +
                                        TimeSpan.FromMilliseconds(timeDifference).Minutes + "m " +
                                        TimeSpan.FromMilliseconds(timeDifference).Seconds + "s until next XP item",
                                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                else
                                    player.Out.SendMessage("XP item will drop after your next kill!",
                                        eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

        private GamePlayer CheckGroupForValidXpTimer(String xpItemKey, int dropCooldown, GamePlayer player)
        {
            //check if any group member has a valid timer to use
            foreach (GamePlayer groupMember in player.Group.GetNearbyPlayersInTheGroup(player))
            {
                if ((player.CurrentZone != groupMember.CurrentZone) ||
                    player.CurrentRegion != groupMember.CurrentRegion) continue;
                if (player.GetDistance(groupMember) > WorldMgr.MAX_EXPFORKILL_DISTANCE) continue;
                long tempProp = groupMember.TempProperties.GetProperty<long>(xpItemKey);
                if (tempProp == 0 || tempProp + dropCooldown < GameLoop.GameLoopTime)
                    return groupMember;
            }

            return null;
        }
         
    }
}
