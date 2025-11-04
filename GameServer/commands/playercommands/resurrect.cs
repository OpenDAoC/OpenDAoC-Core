using System.Linq;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&resurrect", ["&rez"],
        ePrivLevel.Player,
        "Use while dead with Sputin's Legacy active to resurrect yourself!",
        "/resurrect or /rez")]
    public class ResurrectCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            // Check if player has SputinsLegacyRezzEffect and can use self-resurrection
            if (client.Player.effectListComponent != null)
            {
                var sputinsEffect = client.Player.effectListComponent.GetEffects(eEffect.SputinsLegacyRezz).FirstOrDefault() as SputinsLegacyRezzEffect;
                if (sputinsEffect != null)
                {
                    sputinsEffect.attemptRez();
                    return;
                }
            }

            // If no Sputin's Legacy effect, inform the player
            client.Out.SendMessage("You do not have the power to resurrect yourself. You must have Sputin's Legacy active when you die.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}