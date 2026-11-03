using DOL.Database;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace DOL.GS.Services
{
    public interface IKeepActivitiesService
    {
        Task<bool> ScheduleJob(string keepName, string playerId, DbBrokenItemRecipe recipe);

        IList<DbBrokenItemCraft> GetJobsAtKeep(string keepName);

        int KillJobs(string keepName);
        IList<DbBrokenItemCraft> GetJobsAtKeepForPlayer(string keepName, string playerId);
    }
}