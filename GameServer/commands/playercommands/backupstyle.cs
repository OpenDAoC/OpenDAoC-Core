using System.Linq;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Styles;

namespace DOL.GS.Commands
{
    [CmdAttribute("&backupstyle", ePrivLevel.Player, "Modify automatic backup styles.", "/backupstyle <set | clear | list | clear all>")]
    public class BackupStyleCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "backupstyle"))
                return;

            if (!Properties.ALLOW_AUTO_BACKUP_STYLES)
            {
                client.Out.SendMessage("This command is not enabled on this server.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                return;
            }

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLower())
            {
                case "set":
                {
                    client.Player.styleComponent.AwaitingBackupInput = true;

                    if (Properties.ALLOW_NON_ANYTIME_BACKUP_STYLES)
                        client.Out.SendMessage("The next style you use will be set as your automatic backup style.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);
                    else
                        client.Out.SendMessage("The next anytime style you use will be set as your automatic backup style.", eChatType.CT_SpellResisted, eChatLoc.CL_SystemWindow);

                    break;
                }
                case "clear":
                {
                    // clear all
                    if (args.Length == 3 && args[2].ToLower() == "all")
                    {
                        client.Player.styleComponent.AutomaticBackupStyleMap.Clear();
                        client.Out.SendMessage("All automatic backup styles cleared.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    if (!client.Player.styleComponent.AutomaticBackupStyleMap.Any())
                    {
                        client.Out.SendMessage($"You already don't have any automatic backup styles set.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    var success = client.Player.styleComponent.GetAutomaticBackupKey(out var styleKey, out string outputReason);
                    if (!success)
                    {
                        client.Out.SendMessage($"Could not clear an automatic backup style because {outputReason}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    if (!client.Player.styleComponent.AutomaticBackupStyleMap.Remove(styleKey, out Style unused))
                    {
                        client.Out.SendMessage($"You don't have an automatic backup style set for your active weapon configuration.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    client.Out.SendMessage($"You will no longer use an automatic backup style for your active weapon configuration.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    Print(client); // show remaining ones
                    break;
                }
                case "list":
                case "print":
                {
                    Print(client);
                    break;
                }
                default:
                {
                    DisplaySyntax(client);
                    return;
                }
            }
        }

        private void Print(GameClient client)
        {
            if (!client.Player.styleComponent.AutomaticBackupStyleMap.Any())
            {
                client.Out.SendMessage($"You don't have any automatic backup styles set.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            client.Out.SendMessage($"These are your current automatic backup styles:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            foreach (var kvp in client.Player.styleComponent.AutomaticBackupStyleMap)
            {
                string message = $"Style: {kvp.Value?.Name} - {kvp.Key.Item1} - {kvp.Key.Item2}";
                if (kvp.Key.Item3)
                    message += " - Dual-Wielding.";

                client.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
