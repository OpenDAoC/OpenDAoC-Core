using System;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&taskmaster",
        new string[] { "&tm" },
        ePrivLevel.Player,
        "Displays the current Taskmaster status.",
        "/taskmaster")]
    public class TaskmasterCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "taskmaster"))
                return;

            string[] taskmasterInfo = BuildTaskmasterInfo();
            client.Out.SendCustomTextWindow("Taskmaster", taskmasterInfo);
        }

        private static string[] BuildTaskmasterInfo()
        {
            string status;
            string additionalStatus = null;

            if (TaskmasterService.IsTaskmasterActive && TaskmasterService.ActiveTaskmasterBt != null)
            {
                Taskmaster_BT taskmaster = TaskmasterService.ActiveTaskmasterBt;
                string location = GetTaskmasterLocation(taskmaster.Realm);
                status = $"The Taskmaster is currently in {GlobalConstants.RealmToName(taskmaster.Realm)} seeking adventurers in {location}.";
                additionalStatus = "Speak with the Taskmaster to receive a task for bonus rewards!";
            }
            else if (!FrontierPortalService.AlbPrimaryActive ||
                     !FrontierPortalService.MidPrimaryActive ||
                     !FrontierPortalService.HibPrimaryActive)
            {
                status = "The Taskmaster will not appear while secondary frontier zones are open.";
            }
            else if (TaskmasterService.AllPrimariesActiveTimestamp > 0)
            {
                long timeRemaining = TaskmasterService.RespawnDelayMs -
                                     (GameLoop.GameLoopTime - TaskmasterService.AllPrimariesActiveTimestamp);
                if (timeRemaining > 0)
                {
                    TimeSpan remaining = TimeSpan.FromMilliseconds(timeRemaining);
                    status = $"The Taskmaster will arrive in approximately {remaining.Minutes}m {remaining.Seconds}s.";
                }
                else
                {
                    status = "The Taskmaster will arrive soon to serve the realm that controls the most keeps.";
                }
            }
            else
            {
                status = "The Taskmaster is not currently active.";
            }

            return additionalStatus == null
                ? new[]
                {
                    "Taskmaster Status:",
                    status
                }
                : new[]
                {
                    "Taskmaster Status:",
                    status,
                    additionalStatus
                };
        }

        private static string GetTaskmasterLocation(eRealm realm) => realm switch
        {
            eRealm.Albion => "Hadrian's Wall",
            eRealm.Midgard => "Odin's Gate",
            eRealm.Hibernia => "Emain Macha",
            _ => "the frontiers"
        };
    }
}
