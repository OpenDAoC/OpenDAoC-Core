using System;
using DOL.AI;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&npcbrains",
        ePrivLevel.Admin,
        "Overrides NPC brain activity in your current region.",
        "/npcbrains all on",
        "/npcbrains all off",
        "/npcbrains all default",
        "/npcbrains proximityaggro on",
        "/npcbrains proximityaggro off")]
    public class NpcBrainsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length != 3)
            {
                DisplaySyntax(client);
                return;
            }

            GamePlayer player = client.Player;
            Region region = player?.CurrentRegion;

            if (region == null)
            {
                DisplayMessage(client, "You are not in a region.");
                return;
            }

            if (args[1].Equals("proximityaggro", StringComparison.OrdinalIgnoreCase) ||
                args[1].Equals("proximity", StringComparison.OrdinalIgnoreCase) ||
                args[1].Equals("aggro", StringComparison.OrdinalIgnoreCase))
            {
                HandleProximityAggroOverride(client, region, args[2]);
                return;
            }

            if (!args[1].Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                DisplaySyntax(client);
                return;
            }

            NpcBrainRegionMode mode;
            string modeName;

            if (args[2].Equals("on", StringComparison.OrdinalIgnoreCase))
            {
                mode = NpcBrainRegionMode.ForcedOn;
                modeName = "forced on";
            }
            else if (args[2].Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                mode = NpcBrainRegionMode.ForcedOff;
                modeName = "forced off";
            }
            else if (args[2].Equals("default", StringComparison.OrdinalIgnoreCase))
            {
                mode = NpcBrainRegionMode.Default;
                modeName = "default";
            }
            else
            {
                DisplaySyntax(client);
                return;
            }

            BrainOverrideResult result = ApplyRegionMode(region, mode);

            DisplayMessage(
                client,
                $"NPC brains in region {region.ID} ({region.Name}) are now {modeName}. NPCs: {result.TotalNpcs}, brains: {result.TotalBrains}, started: {result.Started}, stopped: {result.Stopped}, skipped: {result.Skipped}.");
        }

        private void HandleProximityAggroOverride(GameClient client, Region region, string mode)
        {
            if (mode.Equals("on", StringComparison.OrdinalIgnoreCase) ||
                mode.Equals("default", StringComparison.OrdinalIgnoreCase))
            {
                NpcBrainRegionOverrides.SetProximityAggroDisabled(region.ID, false);
                DisplayMessage(client, $"CheckProximityAggro is enabled in region {region.ID} ({region.Name}).");
                return;
            }

            if (mode.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                NpcBrainRegionOverrides.SetProximityAggroDisabled(region.ID, true);
                DisplayMessage(client, $"CheckProximityAggro is disabled in region {region.ID} ({region.Name}).");
                return;
            }

            DisplaySyntax(client);
        }

        private static BrainOverrideResult ApplyRegionMode(Region region, NpcBrainRegionMode mode)
        {
            NpcBrainRegionOverrides.SetMode(region.ID, mode);

            BrainOverrideResult result = new();
            GameNPC[] npcs = WorldMgr.GetNPCsFromRegion(region.ID);

            foreach (GameNPC npc in npcs)
            {
                if (npc == null)
                    continue;

                result.TotalNpcs++;

                ABrain brain = npc.Brain;

                if (brain == null)
                {
                    result.Skipped++;
                    continue;
                }

                result.TotalBrains++;

                switch (mode)
                {
                    case NpcBrainRegionMode.ForcedOn:
                    {
                        if (!CanForceStart(npc))
                        {
                            result.Skipped++;
                            break;
                        }

                        if (brain.Start())
                            result.Started++;

                        brain.WakeNow();
                        break;
                    }
                    case NpcBrainRegionMode.ForcedOff:
                    {
                        if (brain.Stop())
                            result.Stopped++;

                        break;
                    }
                    default:
                    {
                        if (brain.IsActive)
                        {
                            if (brain.Start())
                                result.Started++;

                            brain.WakeNow();
                        }
                        else if (StopIfRegistered(brain))
                            result.Stopped++;

                        break;
                    }
                }
            }

            return result;
        }

        private static bool CanForceStart(GameNPC npc)
        {
            return npc.IsAlive && npc.ObjectState is GameObject.eObjectState.Active;
        }

        private static bool StopIfRegistered(ABrain brain)
        {
            if (brain.ServiceObjectId.IsRegistered ||
                brain.ServiceObjectId.PeekAction() is ServiceObjectId.PendingAction.Add or ServiceObjectId.PendingAction.Schedule)
                return brain.Stop();

            return false;
        }

        private struct BrainOverrideResult
        {
            public int TotalNpcs;
            public int TotalBrains;
            public int Started;
            public int Stopped;
            public int Skipped;
        }
    }
}
