using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&baf",
        ePrivLevel.Player,
        "Show the nearby mobs a targeted creature could bring as BaF adds.",
        "/baf")]
    public class BafCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            if (player?.TargetObject is not GameNPC target)
            {
                player?.Out.SendMessage("Target a mob to inspect its BaF targets.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (target.Brain is not StandardMobBrain brain)
            {
                player.Out.SendMessage($"{target.Name} does not use the standard mob brain and cannot use standard BaF.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            List<string> info = new();
            info.Add($"[{target.Name} BaF]");

            if (target.Faction == null)
            {
                info.Add("This mob has no faction, so it cannot bring friends.");
                player.Out.SendCustomTextWindow("BaF targets", info);
                return;
            }

            if (!brain.CanBaf)
            {
                info.Add("This mob cannot currently initiate BaF (it may already be in combat or recently charmed).");
                player.Out.SendCustomTextWindow("BaF targets", info);
                return;
            }
            /*
            int radius = brain.GetBafSearchRadius(player);
            int addChancePercent = brain.GetBafAddChancePercent(player);
            List<GameNPC> candidates = brain.GetPotentialBafTargetsInRadiusOrderedByDistance(radius);
            info.Add($"Search radius: {radius} units{(target.CurrentZone.IsDungeon ? " (dungeon)" : string.Empty)}");
            info.Add($"Add chance: {addChancePercent}% ({addChancePercent / 100} guaranteed, {addChancePercent % 100}% chance of one more)");
            info.Add($"Eligible adds: {candidates.Count}");

            if (candidates.Count == 0)
                info.Add("No nearby mobs currently meet BaF's faction, aggression, brain, and availability checks.");
            else
            {
                info.Add(string.Empty);
                foreach (GameNPC candidate in candidates)
                    info.Add($"{target.GetDistanceTo(candidate),4}  {candidate.Name} (level {candidate.Level}, {candidate.PackageID ?? "no package"})");
            }*/

            player.Out.SendCustomTextWindow("BaF targets", info);
        }
    }
}
