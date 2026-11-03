using DOL.Database;
using DOL.GS;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class QuestGenGenerationAttempt
    {
        public string Error
        {
            get;
            set;
        }
        public DBRewardQuest DBQuest
        {
            get;
            set;
        }
    }
    /// <summary>
    /// Lightweight wrapper class for compatibility with existing QuestStepGen classes.
    /// The actual quest generation is now handled by QuestManager and specialized QuestGen_* classes.
    /// </summary>
    public class QuestGen
    {
        // Instance properties needed by QuestStepGen classes
        public Region Region = null;
        public int MaxRange = 1000;
        public byte MinLevel = 1;
        public byte MaxLevel = 50;
        public LevelRange LevelRange = null;
        public List<DBRewardQuestStep> AllDbSteps = null;
        public GameNPC FirstStepTarget = null;
        public GameNPC QuestGiver { get; set; }

        public QuestGen(LevelRange levelRange, List<DBRewardQuestStep> allDbSteps)
        {
            this.LevelRange = levelRange;
            this.AllDbSteps = allDbSteps;
        }

        /// <summary>
        /// Main quest generation method - delegates to QuestManager
        /// </summary>
        public virtual async Task<QuestGenGenerationAttempt> Generate(List<GameNPC> potentialStepEnemies, GameNPC questGiver)
        {
            return await QuestManager.GenerateQuest(Region, LevelRange, potentialStepEnemies, questGiver);
        }

        /// <summary>
        /// Initialize the quest generation system
        /// </summary>
        public static void Initialize()
        {
            QuestManager.Initialize();
        }

        // Static methods for backwards compatibility with QuestStepGen classes
        public static bool ENABLE_DEBUG
        {
            get { return QuestGenBase.ENABLE_DEBUG; }
            set { QuestGenBase.ENABLE_DEBUG = value; }
        }

        public static void Debug(string msg) => QuestGenBase.Debug(msg);
        public static void Error(string msg) => QuestGenBase.Error(msg);
        public static DbZone GetZone(int regionId, int x, int y) => QuestGenBase.GetZone(regionId, x, y);
        public static bool IsMobNameUsed(string mobName) => QuestGenBase.IsMobNameUsed(mobName);
        public static void AddUsedMobName(string mobName) => QuestGenBase.AddUsedMobName(mobName);
        public static bool IsQuestStepOk(GameNPC npc) => QuestGenBase.IsQuestStepOk(npc);
        public static bool IsQuestGiverOk(GameNPC npc) => QuestGenBase.IsQuestGiverOk(npc);
        public static bool RangesOverlap(int x1, int y1, int x2, int y2) => QuestGenBase.RangesOverlap(x1, y1, x2, y2);
        public static GameNPC FindNormalQuestGiver(int maxDistance, int minLevel, int maxLevel, List<DbZonePoint> allZonePoints, GameNPC killTarget, List<GameNPC> potentialGivers, List<DBRewardQuest> allDbQuests) => QuestGenBase.FindNormalQuestGiver(maxDistance, minLevel, maxLevel, allZonePoints, killTarget, potentialGivers, allDbQuests);
        public static GameNPC FindDungeonQuestGiver(int maxDistance, int minLevel, int maxLevel, List<DbZonePoint> allZonePoints, GameNPC killTarget, List<DBRewardQuest> allDbQuests) => QuestGenBase.FindDungeonQuestGiver(maxDistance, minLevel, maxLevel, allZonePoints, killTarget, allDbQuests);
        public static List<DbItemTemplate> GetQuestRewards(GameNPC killTarget, List<GameNPC> potentialStepEnemies, List<DbItemTemplate> alchemyIngredients) => QuestGenBase.GetQuestRewards(killTarget, potentialStepEnemies, alchemyIngredients);
        public static void InitializeGlobalUsedMobs() => QuestGenBase.InitializeGlobalUsedMobs();
        public static void ClearGlobalUsedMobs() => QuestGenBase.ClearGlobalUsedMobs();
        public static int GetGlobalUsedMobCount() => QuestGenBase.GetGlobalUsedMobCount();
        public static List<string> GetGlobalUsedMobNames() => QuestGenBase.GetGlobalUsedMobNames();
        public static bool RemoveUsedMobName(string mobName) => QuestGenBase.RemoveUsedMobName(mobName);
    }
} 