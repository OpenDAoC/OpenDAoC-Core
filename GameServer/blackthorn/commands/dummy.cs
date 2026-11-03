using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.Commands
{
    [Cmd(
        "&dummy",
        ePrivLevel.GM,
        "Spawn player training dummies. Players can right-click to change armor or class.",
        "/dummy spawn <cloth|leather|studded|chain|plate|reinforced|scale|all> [level] - in a row in front of you, your level by default",
        "/dummy remove - your targeted dummy",
        "/dummy clear - every dummy within 2000 units",
        "/dummy info - the armour, AF, absorb and health of nearby dummies")]
    public class DummyCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const int ROW_DISTANCE = 300;
        private const int ROW_SPACING = 150;

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLowerInvariant())
            {
                case "spawn":
                {
                    if (args.Length < 3 || !TryParseArmor(args[2], out List<DummyArmor> armors))
                    {
                        DisplaySyntax(client, "spawn");
                        return;
                    }

                    int level = player.Level;
                    if (args.Length > 3 && (!int.TryParse(args[3], out level) || level is < 1 or > 50))
                    {
                        DisplayMessage(client, "Level must be between 1 and 50.");
                        return;
                    }

                    foreach (TrainingDummyPlayer dummy in SpawnRow(player, armors, level))
                        DisplayMessage(client, $"Spawned {dummy.Name}: {dummy.Describe()}");
                    break;
                }
                case "remove":
                {
                    if (player.TargetObject is not TrainingDummyPlayer dummy)
                    {
                        DisplayMessage(client, "Target a training dummy first.");
                        return;
                    }

                    dummy.Delete();
                    DisplayMessage(client, $"Removed {dummy.Name}.");
                    break;
                }
                case "clear":
                {
                    int removed = RemoveNear(player.CurrentRegionID, player.X, player.Y, 2000);
                    DisplayMessage(client, $"Removed {removed} training dummies.");
                    break;
                }
                case "info":
                {
                    foreach (TrainingDummyPlayer dummy in TrainingDummyPlayer.All.Where(d => d.ObjectState == GameObject.eObjectState.Active && player.IsWithinRadius(d, 2000)))
                        DisplayMessage(client, $"{dummy.Name}: {dummy.Describe()}");
                    break;
                }
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private static bool TryParseArmor(string text, out List<DummyArmor> armors)
        {
            if (text.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                armors = Enum.GetValues<DummyArmor>().ToList();
                return true;
            }

            armors = Enum.TryParse(text, true, out DummyArmor armor) && Enum.IsDefined(armor)
                ? new List<DummyArmor> { armor } : null;
            return armors != null;
        }

        /// <summary>Dummies side by side, ROW_DISTANCE in front of the player, all facing it.</summary>
        public static List<TrainingDummyPlayer> SpawnRow(GameLiving at, IList<DummyArmor> armors, int level)
        {
            double heading = at.Heading * Point2D.HEADING_TO_RADIAN;
            double forwardX = -Math.Sin(heading), forwardY = Math.Cos(heading);
            double sideX = forwardY, sideY = -forwardX;
            ushort facing = (ushort) ((at.Heading + 2048) % 4096);

            List<TrainingDummyPlayer> dummies = new();
            for (int i = 0; i < armors.Count; i++)
            {
                double side = (i - (armors.Count - 1) / 2.0) * ROW_SPACING;
                int x = (int) (at.X + forwardX * ROW_DISTANCE + sideX * side);
                int y = (int) (at.Y + forwardY * ROW_DISTANCE + sideY * side);
                dummies.Add(TrainingDummyPlayer.Spawn(armors[i], level, at.CurrentRegionID, x, y, at.Z, facing));
            }
            return dummies;
        }

        public static int RemoveNear(ushort region, int x, int y, int radius)
        {
            Point3D center = new(x, y, 0);
            List<TrainingDummyPlayer> near = TrainingDummyPlayer.All
                .Where(d => d.CurrentRegionID == region && d.IsWithinRadius(center, radius, true))
                .ToList();
            foreach (TrainingDummyPlayer dummy in near)
            {
                ClientService.Instance.FakeClientsToAddToWorld.Remove(dummy.Client);
                dummy.Delete();
            }
            return near.Count;
        }
    }
}
