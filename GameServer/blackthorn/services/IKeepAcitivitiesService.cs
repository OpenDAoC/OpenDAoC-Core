using DOL.Database;
using System;
using System.Collections.Generic;

namespace DOL.GS.Services
{
    public interface IKeepAcitivitiesService
    {
        abstract bool ScheduleJob(string keepName, string playerId, DbBrokenItemRecipe recipe);

        abstract IList<BrokenItemRepairStatus> GetJobsAtKeep(string keepName);

        abstract int KillJobs(string keepName);

        public class BrokenItemRepairStatus
        {
            public string Player { get; set; }
            public string Input { get; set; }
            public string Output { get; set; }
            public DateTimeOffset FinishTime { get; set; }
        }
    }
}