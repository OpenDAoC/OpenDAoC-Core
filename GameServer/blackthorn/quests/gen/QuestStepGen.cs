using DOL.Database;
using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class DBTriggerXResults
    {
        public DBTrigger Trigger
        {
            get;
            set;
        }
        public List<DBTriggerResult> Results { get; set; }
    }
    public class QuestStepGen
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public EPlayerAction ActionType
        {
            get;
            set;
        }
        public string CustomPlayerPredicate
        {
            get;
            set;
        }

        public QuestGen QuestGen
        {
            get;
            set;
        }
        public DBRewardQuestStep DBStep
        {
            get;
            set;
        }
        public List<DBTriggerXResults> DBTriggerXResults
        {
            get;
            set;
        } = new List<DBTriggerXResults>();
        public double ExpMult
        {
            get;
            set;
        } = 1;
        public QuestStepGen(QuestGen questGen)
        {
            this.QuestGen = questGen;
        }


        public static void Debug(string msg)
        {
            if (QuestGen.ENABLE_DEBUG)
            {
                log.Info($"QuestGenDebug: {msg}");
            }
        }

        public static void Error(string msg)
        {
            log.Info($"QuestGenError: {msg}");
        }
        public virtual DBRewardQuestStep Generate(List<QuestStepGen> currentSteps, List<GameNPC> potentialStepEnemies, GameNPC questGiver,bool ignoreGlobalCheck = false)
        {
            return null;
        }

    }
}
