using System;
using System.Reflection;
using DOL.GS.PlayerClass;
using DOL.Logging;

namespace DOL.GS
{
    public static class GameServiceUtils
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public static bool ShouldTick(long tickTime)
        {
            // This method checks if the current game loop time is within the range of the tick time.
            // If this is a recurring tick, the tick time will need to be updated by the service that uses it. There are two ways to do this:
            // 1. Increment the tick time by the tick interval (prevents drifting).
            // 2. Set the tick time to the current game loop time then add the tick interval (prevents issues if tick time isn't initialized properly).
            // For most services, drifting is inconsequential, so the second option is preferred.
            return tickTime - GameLoop.GameLoopTime <= 0;
        }

        public static void HandleServiceException<T>(Exception exception, string serviceName, T serviceObject) where T : class, IServiceObject
        {
            if (log.IsErrorEnabled)
                log.Error($"Critical error encountered in {serviceName} (Service object: {serviceObject}): {exception}");

            if (serviceObject == null)
                return;

            try
            {
                serviceObject.HandleCriticalServiceException(exception, serviceName);
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Couldn't invoke {nameof(IServiceObject.HandleCriticalServiceException)} in {nameof(HandleServiceException)}.", e);
            }
        }

        public static void KickPlayerToCharScreen(GamePlayer player)
        {
            if (player.Client.ClientState is not GameClient.eClientState.Playing)
                return;

            player.Client.ClientState = GameClient.eClientState.CharScreen;

            if (player.CharacterClass is ClassDisciple && player.HasShadeModel)
                player.Shade(false);

            player.Out.SendPlayerQuit(false);
            player.Quit(true);
            CraftingProgressMgr.FlushAndSaveInstance(player);
            player.SaveIntoDatabase();
        }
    }
}
