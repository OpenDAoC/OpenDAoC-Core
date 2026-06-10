using System;
using System.Reflection;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&inputmonitor",
        ePrivLevel.Admin,
        "Monitor burst input scripting detection.",
        "/inputmonitor - Show current parameter values",
        "/inputmonitor <property> <value> - Set a parameter",
        "/inputmonitor status <playername> - Show player's scripting score",
        "/inputmonitor reset <playername> - Clear player's detection data",
        "/inputmonitor debug - Toggle real-time debug output")]
    public class InputMonitorCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const BindingFlags BINDING_FLAGS = BindingFlags.Static | BindingFlags.Public | BindingFlags.IgnoreCase;

        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                DisplayCurrentValues(client);
                return;
            }

            string sub = args[1].ToLower();

            if (sub == "status" && args.Length >= 3)
            {
                HandleStatus(client, args[2]);
                return;
            }

            if (sub == "reset" && args.Length >= 3)
            {
                HandleReset(client, args[2]);
                return;
            }

            if (sub == "debug")
            {
                PlayerInputMonitor.DebugMode = !PlayerInputMonitor.DebugMode;
                DisplayMessage(client, $"Debug mode {(PlayerInputMonitor.DebugMode ? "ON" : "OFF")}");
                return;
            }

            if (args.Length < 3)
            {
                DisplaySyntax(client);
                DisplayCurrentValues(client);
                return;
            }

            PropertyInfo prop = typeof(PlayerInputMonitor).GetProperty(args[1], BINDING_FLAGS);

            if (prop == null)
            {
                DisplayMessage(client, $"\"{args[1]}\" is not a valid property.");
                DisplayCurrentValues(client);
                return;
            }

            try
            {
                SetPropertyFromString(prop, args[2]);
            }
            catch
            {
                DisplayMessage(client, $"\"{args[2]}\" is not a valid value for \"{args[1]}\".");
                return;
            }

            DisplayMessage(client, $"Set \"{args[1]}\" to \"{args[2]}\".");
        }

        private void HandleStatus(GameClient client, string playerName)
        {
            GamePlayer target = ClientService.Instance.GetPlayerByPartialName(playerName, out _);

            if (target == null)
            {
                DisplayMessage(client, $"Player \"{playerName}\" not found.");
                return;
            }

            if (target.InputMonitor == null)
            {
                DisplayMessage(client, $"\"{target.Name}\" has no input monitor.");
                return;
            }

            var status = target.InputMonitor.GetStatus();

            if (!status.IsEnabled) { DisplayMessage(client, "Monitoring DISABLED."); return; }
            if (status.IsPaused) { DisplayMessage(client, $"{target.Name}: PAUSED (grace period)"); return; }

            DisplayMessage(client, $"{target.Name}: Scripting Score = {status.ScriptingScore:0.00}");

            if (status.SequenceProfiles.Count > 0)
            {
                DisplayMessage(client, $"Sequences ({status.SequenceProfiles.Count} with {PlayerInputMonitor.MinSequenceOccurrences}+ occurrences):");
                int shown = 0;

                foreach (var p in status.SequenceProfiles)
                {
                    if (++shown > 5)
                        break;

                    DisplayMessage(client, $"  [{p.Actions}] x{p.Occurrences} (consistency: {p.Consistency:0.00})");
                    DisplayMessage(client, $"    Avg delays: {p.AvgDelays} | Last: {p.LastSeenMs / 1000}s ago");
                }
            }

            if (status.PairProfiles.Count > 0)
            {
                DisplayMessage(client, $"Pairs ({status.PairProfiles.Count} with {PlayerInputMonitor.MinPairOccurrences}+ occurrences):");
                int shown = 0;

                foreach (var p in status.PairProfiles)
                {
                    if (++shown > 5)
                        break;

                    DisplayMessage(client, $"  {p.From}>{p.To} x{p.Occurrences} (consistency: {p.Consistency:0.00}, avg: {p.AvgDelayMs:0.0}ms)");
                }
            }

            if (status.SequenceProfiles.Count == 0 && status.PairProfiles.Count == 0)
            {
                DisplayMessage(client, $"  {status.TotalSequenceProfiles} seq + {status.TotalPairProfiles} pair profiles tracked, none qualifying yet.");
            }
        }

        private void HandleReset(GameClient client, string playerName)
        {
            GamePlayer target = ClientService.Instance.GetPlayerByPartialName(playerName, out _);

            if (target == null)
            {
                DisplayMessage(client, $"Player \"{playerName}\" not found.");
                return;
            }

            target.InputMonitor?.Reset();
            DisplayMessage(client, $"Cleared detection data for {target.Name}.");
        }

        private void DisplayCurrentValues(GameClient client)
        {
            DisplayMessage(client, "Properties:");

            foreach (PropertyInfo p in typeof(PlayerInputMonitor).GetProperties(BINDING_FLAGS))
                DisplayMessage(client, $"  {p.Name} = {p.GetValue(null)}");
        }

        private static void SetPropertyFromString(PropertyInfo property, string value)
        {
            Type type = property.PropertyType;
            object converted;

            if (type == typeof(bool))
                converted = bool.Parse(value);
            else if (type == typeof(string))
                converted = value;
            else
                converted = Convert.ChangeType(value, type);

            property.SetValue(null, converted);
        }
    }
}
