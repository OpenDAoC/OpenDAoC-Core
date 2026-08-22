using System;
using System.Linq;
using DOL.GS.AntiCheat;

namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.CommandHandler, "Handles the players commands", eClientStatus.PlayerInGame)]
    public class PlayerCommandHandler : PacketHandler
    {
        private const string LAST_USED_COMMAND_KEY = "LAST_USED_COMMAND_KEY";

        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            packet.Skip(1);

            if (client.Version < GameClient.eClientVersion.Version1127)
                packet.Skip(7);

            string command = packet.ReadString(255);
            client.Player.TempProperties.SetProperty(LAST_USED_COMMAND_KEY, command);

            // Intercept commands during macro recording (client sends & prefix, normalize back to /)
            if (client.Player is BTPlayer recPlayer && recPlayer.IsRecording)
            {
                string normalized = command.Length > 0 && command[0] == '&' ? "/" + command[1..] : command;
                string cmdKey = normalized.Split(' ')[0];
                if (cmdKey.Length > 0 && cmdKey[0] == '/') cmdKey = "&" + cmdKey[1..];
                ScriptMgr.GameCommand guessedCmd = ScriptMgr.GuessCommand(cmdKey, (ePrivLevel)client.Account.PrivLevel);
                if (guessedCmd?.m_cmd.Equals("&sequence", System.StringComparison.OrdinalIgnoreCase) != true)
                {
                    // Block emote commands — look up the handler by original & prefix and check its type
                    ScriptMgr.GameCommand gameCmd = ScriptMgr.GetCommand(command);
                    if (gameCmd?.m_cmdHandler is DOL.GS.Commands.EmoteCommandHandler ||
                        gameCmd?.m_cmdHandler is DOL.GS.Commands.HorseEmoteCommandHandler)
                    {
                        RecordTiming(client, packet, command, ActionTimingOutcome.Rejected);
                        recPlayer.Out.SendMessage("[Sequence] Emote commands cannot be recorded.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return;
                    }
                    RecordTiming(client, packet, command, ActionTimingOutcome.Accepted);
                    recPlayer.RecordCommand(normalized);
                    return;
                }
            }

            bool handled = ScriptMgr.HandleCommand(client, command);
            RecordTiming(
                client,
                packet,
                command,
                handled ? ActionTimingOutcome.Accepted : ActionTimingOutcome.Rejected);

            if (!handled)
            {
                if (command.Length > 0 && command[0] == '&')
                    command = "/" + command[1..];

                client.Out.SendMessage($"No such command ({command})", eChatType.CT_System, eChatLoc.CL_SystemWindow);

                string cmdName = command.Replace("/", "");
                var cmdList = ScriptMgr.GetCommands(cmdName, client.Account.PrivLevel);

                foreach (var cmd in cmdList.OrderBy(a => a.m_cmd))
                    client.Out.SendMessage($"{ScriptMgr.GetCommandDisplayName(cmd, cmdName)} -  {cmd.m_desc}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        protected override string GetLogContext(GameClient client, GSPacketIn packet)
        {
            return client.Player.TempProperties.GetProperty<string>(LAST_USED_COMMAND_KEY);
        }

        private static string GetTimingCommandName(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
                return "<empty>";

            string commandName = command.TrimStart().Split(' ', 2)[0].TrimStart('/', '&');
            if (commandName.Length == 0)
                return "<empty>";

            return commandName[..Math.Min(commandName.Length, 64)].ToLowerInvariant();
        }

        private static void RecordTiming(
            GameClient client,
            GSPacketIn packet,
            string command,
            ActionTimingOutcome outcome)
        {
            ActionTimingMonitor.Record(
                client,
                packet,
                ActionTimingKind.Command,
                0,
                0,
                GetTimingCommandName(command),
                minimumBasePayloadSize: 2,
                outcome: outcome);
        }
    }
}
