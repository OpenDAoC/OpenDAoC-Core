
using Blackthorn.GS;
using DOL.Database;
using DOL.Events;
using DOL.GS.SalvageCalc;
using DOL.GS.Scripts;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.GameEvents
{
    class Tempdemp
    {
        public string Type
        {
            get;
            set;
        } 
    }
    public static class CreateMobTypeQuests
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static bool ran = false;
        public static void Create()
        {
            return;

            if (ran) return;

            ran = true;

            // Dictionary to track which body types exist in which realms
            // Key: body type, Value: HashSet of realm IDs


            var existingQuest = GameServer.Database.SelectObject<DBRewardQuest>(DB.Column("ClassType").IsEqualTo("Blackthorn.GS.MobTypeQuest"));
            
            Dictionary<string, HashSet<int>> typesByRealm = new Dictionary<string, HashSet<int>>();

            foreach (GameNPC npc in NpcMgr.GetNPCs())
            {
                if (npc.BTBodyTypes.Count == 0) continue;
                if (npc.Level > 55) continue;
                if (npc.CurrentRegionID == 238 || npc.CurrentRegionID == 252) continue; //ignor e thid
                if (npc.ClassType != "DOL.GS.GameNPC") continue;
                if (npc is Changeling) continue;

                //  if (!npc.BTBodyTypes.Contains("tomte")) continue;

                int realmRegionId = npc.CurrentRegionID;

                // If not in a main realm region, check if it has zone points to a main realm
                if (realmRegionId != 239 && realmRegionId != 240 && realmRegionId != 241)
                {
                    var targetRegionIds = NPCArea_ZonePoint.AllZonePoints
                        .Where(a => a.CurrentRegionID == (int)npc.CurrentRegionID && a.jumpToNPCs != null)
                        .SelectMany(a => a.jumpToNPCs)
                        .Select(a => a.CurrentRegionID)
                        .Distinct()
                        .ToList();

                    if (targetRegionIds.Contains(239) || targetRegionIds.Contains(240) || targetRegionIds.Contains(241))
                    {
                        realmRegionId = targetRegionIds.FirstOrDefault(id => id == 239 || id == 240 || id == 241);
                    }
                }

                Console.WriteLine($"{npc.Name} in {realmRegionId} (was {npc.CurrentRegion.Description} {npc.CurrentRegionID}), {string.Join(',', npc.BTBodyTypes)}");
                // Only process if we have a valid realm region
                if (realmRegionId == 239 || realmRegionId == 240 || realmRegionId == 241)
                {
                    foreach (var type in npc.BTBodyTypes)
                    {
                        if (!typesByRealm.ContainsKey(type))
                        {
                            typesByRealm[type] = new HashSet<int>();
                        }
                        typesByRealm[type].Add(realmRegionId);
                    }
                }
            }
            if (existingQuest == null)
            {
                // Create a quest for each body type per realm
                foreach (var kvp in typesByRealm)
                {
                    string bodyType = kvp.Key;
                    HashSet<int> realms = kvp.Value;

                    List<GameNPC> npcs = NpcMgr.GetNPCs().Where(a => a.BTBodyTypes.Contains(bodyType) && a.Realm == 0 && QuestGenBase.IsQuestStepOk(a)).ToList();


                    foreach (int realmRegionId in realms)
                    {
                        string realmName = GetRealmName(realmRegionId);

                        GameNPC minlvlNpc = npcs.Where(a => a.Level == Math.Max((byte)0, npcs.Min(a => a.Level))).FirstOrDefault();
                        GameNPC maxlvlNpc = npcs.Where(a => a.Level == npcs.Max(a => a.Level)).FirstOrDefault();

                        var dbQuest = new DBRewardQuest
                        {
                            Name = $"Slay {bodyType.ToLower()}s",
                            StartObject = "{}",
                            Summary = $"Slay {bodyType.ToLower()}s in {realmName}",
                            StoryText = $"Slay {bodyType.ToLower()}s in {realmName}, min: {minlvlNpc.Name}, {minlvlNpc.CurrentRegion.Description}, {minlvlNpc.X}...... min: {maxlvlNpc.Name}, {maxlvlNpc.CurrentRegion}, {maxlvlNpc.X}",
                            AcceptText = $"Slay {bodyType.ToLower()}s in {realmName}",
                            MaxCount = 1,
                            MinLevel = Math.Max((byte)0, npcs.Min(a => a.Level)),
                            MaxLevel = npcs.Max(a => a.Level),
                            RewardMoney = 0,
                            Category = $"Mob Tasks",
                            RewardXP = 0, // XP will be calculated dynamically
                            RewardRP = 0, // RP will be calculated dynamically
                            FinishType = 1,
                            Type = 0,
                            StartTime = DateTime.UtcNow,
                            Creator = "MobType",
                            NumberOfOptionalRewards = 0,
                            Metadata = new
                            {
                                MobType = bodyType,
                                Realm = (int)GetRealm(realmRegionId),
                                realmRegionId = realmRegionId
                            },

                            ClassType = typeof(MobTypeQuest).FullName
                        };
                        QuestGenBase.SaveQuestIntoDB(dbQuest, new List<DBRewardQuestStep>(), new List<DbItemTemplate>());
                    }
                }
            }
        }
        private static eRealm GetRealm(int regionId)
        {
            switch (regionId)
            {
                case 239:
                    return eRealm.Albion;
                case 240:
                    return eRealm.Midgard;
                case 241:
                    return eRealm.Hibernia;
                default:
                    return eRealm.None;
            }
        }

        private static string GetRealmName(int regionId)
        {
            switch (regionId)
            {
                case 239:
                    return "Albion";
                case 240:
                    return "Midgard";
                case 241:
                    return "Hibernia";
                default:
                    return "Unknown";
            }
        }
    }
}