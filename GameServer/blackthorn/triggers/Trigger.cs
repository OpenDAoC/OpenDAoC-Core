using DOL.Database;
using DOL.Database.Attributes;
using DOL.GS;
using DOL.GS.Scripts.discord;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public  class Trigger
    {
        public DBTrigger DBTrigger { get; set; }
        public Trigger(DBTrigger dbtrigger)
        {
            this.DBTrigger = dbtrigger;
        }

        public Func<BTPlayer, bool> PlayerPredicate = null;
        public Func<EventArgs, bool> ActionPredicate = null;
        public ETriggerResult ResultType
        {
            get;
            set;
        }
        public void Load()
        {
            if (DBTrigger == null) return;
            if (string.IsNullOrEmpty(DBTrigger.PlayerPredicate))
            {
                WebhookMessage.LogDebug($"Dbtrigger PlayerPredicate is empty {DBTrigger.ObjectId}");
                return;
            }

            ResultType = BTUtils.TriggerResultFromString(DBTrigger.ResultType);

            try
            {
                PlayerPredicate = CSharpScript.EvaluateAsync<Func<BTPlayer, bool>>(DBTrigger.PlayerPredicate, ScriptOptions.Default.WithReferences(typeof(BTPlayer).Assembly)).Result;
            }
            catch (Exception ex)
            {
                WebhookMessage.LogError($"Failed to load PlayerPredicate for dbtrigger {DBTrigger.ObjectId}");
            }


            try
            {
                ActionPredicate = CSharpScript.EvaluateAsync<Func<EventArgs, bool>>(DBTrigger.ActionPredicate, ScriptOptions.Default.WithReferences(typeof(BTPlayer).Assembly)).Result;
            }
            catch (Exception ex)
            {
                WebhookMessage.LogError($"Failed to load ActionPredicate for dbtrigger {DBTrigger.ObjectId}");
            }
        }
    }

    public enum ETriggerResult : int
    {
        [StringValue("None")]
        None = 0,

        [StringValue("GiveItem")]
        GiveItem = 1,

        [StringValue("GiveQuest")]
        GiveQuest = 2,

    }
}
