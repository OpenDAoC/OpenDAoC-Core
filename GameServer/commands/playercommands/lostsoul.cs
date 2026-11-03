using DOL.GS.Commands;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&lostsouls",
        ePrivLevel.Player,
        "Toggle Lost Souls broadcast messages on or off",
        "/lostsoul - Toggle Lost Soul broadcast messages on/off")]
    public class LostSoulsToggleCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const string LOST_SOULS_DISABLED_KEY = "LostSoulsBroadcastDisabled";

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            if (player == null)
                return;

            // Get current state (default is enabled, so we check if disabled flag exists)
            bool currentlyDisabled = player.TempProperties.GetProperty<bool>(LOST_SOULS_DISABLED_KEY, false);

            // Toggle the state
            bool newDisabledState = !currentlyDisabled;
            player.TempProperties.SetProperty(LOST_SOULS_DISABLED_KEY, newDisabledState);

            // Send feedback to player
            if (newDisabledState)
            {
                DisplayMessage(client, "Lost Soul broadcast messages are now OFF. You will no longer receive notifications about nearby camps.");
            }
            else
            {
                DisplayMessage(client, "Lost Soul broadcast messages are now ON. You will receive notifications about nearby camps.");
            }
        }
    }
}