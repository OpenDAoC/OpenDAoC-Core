using System;
using System.Linq;
using System.Reflection;
using DOL.GS.Mentorship;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&mentorship",
        ePrivLevel.GM,
        "Downlevel mentorship rewards: inspect and test.",
        "/mentorship info [player] - activity, eligibility and pay of a player (default: target or you)",
        "/mentorship tick - run one mentorship minute now",
        "/mentorship set <setting> <value> - change a mentorship_ setting in memory only (until restart or /serverproperties refresh)",
        "/mentorship reset [player] - forget a player's mentorship activity and pending pay")]
    public class MentorshipCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLowerInvariant())
            {
                case "info":
                {
                    GamePlayer who = Resolve(client, args.Length > 2 ? args[2] : null);
                    if (who == null)
                    {
                        DisplayMessage(client, "No such player online.");
                        return;
                    }

                    foreach (string line in MentorshipService.Describe(who))
                        DisplayMessage(client, line);
                    return;
                }
                case "tick":
                    MentorshipService.RunMinute(MentorshipSettings.FromProperties(), GameLoop.GameLoopTime);
                    DisplayMessage(client, "[mentorship] ran one minute");
                    return;
                case "reset":
                {
                    GamePlayer who = Resolve(client, args.Length > 2 ? args[2] : null);
                    MentorshipService.Reset(who);
                    DisplayMessage(client, $"[mentorship] reset {who?.Name ?? "nobody"}");
                    return;
                }
                case "set" when args.Length >= 4:
                    DisplayMessage(client, Set(args[2], args[3]));
                    return;
                default:
                    DisplaySyntax(client);
                    return;
            }
        }

        private static GamePlayer Resolve(GameClient client, string name)
        {
            if (!string.IsNullOrWhiteSpace(name))
                return ClientService.Instance.GetPlayerByExactName(name);

            return client.Player?.TargetObject as GamePlayer ?? client.Player;
        }

        private static string Set(string setting, string value)
        {
            string name = setting.ToUpperInvariant();
            if (!name.StartsWith("MENTORSHIP_"))
                name = "MENTORSHIP_" + name;

            FieldInfo field = typeof(ServerProperties.Properties).GetField(name, BindingFlags.Public | BindingFlags.Static);
            if (field == null)
            {
                string known = string.Join(", ", typeof(ServerProperties.Properties).GetFields(BindingFlags.Public | BindingFlags.Static)
                    .Where(f => f.Name.StartsWith("MENTORSHIP_")).Select(f => f.Name["MENTORSHIP_".Length..].ToLowerInvariant()));
                return $"[mentorship] unknown setting '{setting}'. Known: {known}";
            }

            try
            {
                object parsed = Convert.ChangeType(value, field.FieldType, System.Globalization.CultureInfo.InvariantCulture);
                field.SetValue(null, parsed);
                return $"[mentorship] {name.ToLowerInvariant()} = {parsed} (in memory only)";
            }
            catch (Exception ex)
            {
                return $"[mentorship] could not set {name.ToLowerInvariant()}: {ex.Message}";
            }
        }
    }
}
