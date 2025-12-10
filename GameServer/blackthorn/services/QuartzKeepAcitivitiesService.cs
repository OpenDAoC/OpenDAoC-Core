using DOL.Database;
using DOL.GS.Keeps;
using DOL.Logging;
using Quartz;
using Quartz.Impl.Matchers;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Reflection;
using static DOL.GS.Services.IKeepAcitivitiesService;

namespace DOL.GS.Services
{
    public class QuartzKeepAcitivitiesService : IKeepAcitivitiesService
    {
        private static readonly Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private static IScheduler m_scheduler;

        public static IScheduler Scheduler { get { return m_scheduler; } }

        public QuartzKeepAcitivitiesService()
        {
            log.Info("Creating Keep Activities Service with Quartz scheduler");

            var properties = new NameValueCollection();

            m_scheduler = SchedulerBuilder.Create(properties)
                .UseDefaultThreadPool()
                .UseInMemoryStore()
                .BuildScheduler().Result;

            m_scheduler.Start().Wait();
        }

        public bool ScheduleJob(string keepName, string playerId, DbBrokenItemRecipe recipe)
        {
            IJobDetail job = JobBuilder.Create<RestoreBrokenItemJob>()
                    .WithIdentity($"{playerId}-{recipe.Input_id_nb}-{recipe.Output_id_nb}", keepName)
                    .UsingJobData("keep", keepName)
                    .UsingJobData("player", playerId)
                    .UsingJobData("input", recipe.Input_id_nb)
                    .UsingJobData("output", recipe.Output_id_nb)
                    .Build();

            ITrigger trigger = TriggerBuilder.Create()
                .StartAt(DateBuilder.FutureDate(recipe.CraftTime, IntervalUnit.Hour))
                .ForJob(job)
                .Build();

            Scheduler.ScheduleJob(job, trigger).Wait();

            return true;
        }

        public IList<BrokenItemRepairStatus> GetJobsAtKeep(string keepName)
        {
            var list = new List<BrokenItemRepairStatus>();

            var jobKeys = m_scheduler.GetJobKeys(GroupMatcher<JobKey>.GroupEquals(keepName)).Result;

            foreach (var jobKey in jobKeys)
            {
                var jobDetail = m_scheduler.GetJobDetail(jobKey).Result;
                var player = jobDetail.JobDataMap.Get("player");
                var input = jobDetail.JobDataMap.Get("input");
                var output = jobDetail.JobDataMap.Get("output");

                var triggers = m_scheduler.GetTriggersOfJob(jobKey).Result;

                var finishTime = triggers.First().GetNextFireTimeUtc().Value;

                list.Add(new BrokenItemRepairStatus()
                {
                    Player = (string)jobDetail.JobDataMap.Get("player"),
                    Input = (string)jobDetail.JobDataMap.Get("input"),
                    Output = (string)jobDetail.JobDataMap.Get("output"),
                    FinishTime = triggers.First().GetNextFireTimeUtc().Value
                });
            }

            return list;
        }

        public int KillJobs(string keepName)
        {
            int rewardComponents = 0;

            var jobKeys = m_scheduler.GetJobKeys(GroupMatcher<JobKey>.GroupEquals(keepName)).Result;

            foreach (var jobKey in jobKeys)
            {
                var jobDetail = m_scheduler.GetJobDetail(jobKey).Result;
                var inputId = (string)jobDetail.JobDataMap.Get("input");

                var brokenItemRecipe = GameServer.Database.SelectObject<DbBrokenItemRecipe>(DB.Column("Input_id_nb").IsEqualTo(inputId));

                rewardComponents += brokenItemRecipe.CraftTime;

                m_scheduler.DeleteJob(jobKey);
            }

            return rewardComponents;
        }
    }
}
