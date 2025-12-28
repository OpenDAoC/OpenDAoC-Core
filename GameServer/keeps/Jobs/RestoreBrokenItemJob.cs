using DOL.Logging;
using Quartz;
using System.Reflection;
using System.Threading.Tasks;

namespace DOL.GS.Keeps
{
    internal class RestoreBrokenItemJob : IJob
    {
        private static readonly Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public Task Execute(IJobExecutionContext context)
        {
            log.Info($"Job {context.JobDetail.Key.Name} completed");
            return Task.CompletedTask;
        }
    }
}
