using DOL.GS.Effects;
using System.Linq;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&release", new string[] { "&rel" },
        ePrivLevel.Player,
        "When you are dead you can '/release'. This will bring you back to your bindpoint!",
        "/release")]
    public class ReleaseCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;

            // Check if player has SputinsLegacyRezzEffect and can use self-resurrection
            if (player.effectListComponent != null)
            {
                var sputinsEffect = player.effectListComponent.GetEffects(eEffect.SputinsLegacyRezz).FirstOrDefault() as SputinsLegacyRezzEffect;
                if (sputinsEffect != null)
                {
                    sputinsEffect.attemptRez();
                    return;
                }
            }

            // Normal release logic
            if (player.CurrentRegion.IsRvR && !player.CurrentRegion.IsDungeon)
            {
                player.Release(eReleaseType.RvR, false);
                return;
            }

            if (args.Length > 1 && args[1].ToLower() == "city")
            {
                player.Release(eReleaseType.City, false);
                return;
            }

            if (args.Length > 1 && args[1].ToLower() == "house")
            {
                player.Release(eReleaseType.House, false);
                return;
            }

            player.Release(eReleaseType.Normal, false);
        }
    }
}
