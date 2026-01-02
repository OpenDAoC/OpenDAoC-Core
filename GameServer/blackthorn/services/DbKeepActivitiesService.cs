using DOL.Database;
using DOL.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace DOL.GS.Services
{
    public class DbKeepActivitiesService : IKeepActivitiesService
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public DbKeepActivitiesService()
        {
            log.Info("Creating Keep Activities Service backed by server database");
        }

        public async Task<bool> ScheduleJob(string keepName, string playerId, DbBrokenItemRecipe recipe)
        {
            return GameServer.Instance.IDatabase.AddObject(new DbBrokenItemCraft(recipe.ObjectId, playerId, keepName, DateTime.Now.AddHours(recipe.CraftTime)));
        }

        public IList<DbBrokenItemCraft> GetJobsAtKeep(string keepName)
        {
            return GameServer.Instance.IDatabase.SelectObjects<DbBrokenItemCraft>(DB.Column("keepName").IsEqualTo(keepName));
        }

        public IList<DbBrokenItemCraft> GetJobsAtKeepForPlayer(string keepName, string playerId)
        {
            return GameServer.Instance.IDatabase.SelectObjects<DbBrokenItemCraft>(DB.Column("keepName").IsEqualTo(keepName).And(DB.Column("owningPlayerId").IsEqualTo(playerId)));
        }

        public int KillJobs(string keepName)
        {
            int rewardComponents = 0;

            var jobs = GameServer.Instance.IDatabase.SelectObjects<DbBrokenItemCraft>(DB.Column("keepName").IsEqualTo(keepName));

            if(jobs.Any())
            {
                var recipes = GameServer.Instance.IDatabase.FindObjectsByKey<DbBrokenItemRecipe>(jobs.Select(x => x.ParentRecipeId));

                foreach (var recipe in recipes)
                {
                    rewardComponents += recipe.CraftTime;
                }

                if (GameServer.Instance.IDatabase.DeleteObject(jobs))
                {
                    return rewardComponents;
                }
                
                log.Error($"Failed deleting Broken Item Jobs in batch {string.Join(",", jobs.Select(x => x.ParentRecipeId))}");
            }
            
            return 0;
        }
    }
}
