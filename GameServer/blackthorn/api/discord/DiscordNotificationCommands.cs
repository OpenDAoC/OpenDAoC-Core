using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using DOL.GS.Services;

namespace DOL.GS
{
    /// <summary>
    /// Administrative slash commands for Discord notification routing.
    /// </summary>
    public static class DiscordNotificationCommands
    {
        private const string ServerEmoji = "<:server:1053545649431379999>";
        private const string RvrEmoji = "<:rvr:1055333446693683230>";
        private const string PveEmoji = "<:pve:1055333444571373688>";
        private const string AlbionEmoji = "<:alb:1008927912709345400>";
        private const string HiberniaEmoji = "<:hib:1008927938051325982>";
        private const string MidgardEmoji = "<:mid:1008927954392334456>";

        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(
            typeof(DiscordNotificationCommands));
        private static readonly System.Threading.SemaphoreSlim RegistrationGate = new(1, 1);

        public static async Task RegisterAsync(DiscordSocketClient client)
        {
            await RegistrationGate.WaitAsync().ConfigureAwait(false);
            try
            {
                foreach (SocketGuild guild in client.Guilds)
                    await RegisterGuildCoreAsync(guild).ConfigureAwait(false);
            }
            finally
            {
                RegistrationGate.Release();
            }
        }

        public static async Task RegisterGuildAsync(SocketGuild guild)
        {
            await RegistrationGate.WaitAsync().ConfigureAwait(false);
            try
            {
                await RegisterGuildCoreAsync(guild).ConfigureAwait(false);
            }
            finally
            {
                RegistrationGate.Release();
            }
        }

        private static async Task RegisterGuildCoreAsync(SocketGuild guild)
        {
            if (guild == null)
                return;

            SlashCommandBuilder[] commands =
            {
                new SlashCommandBuilder()
                    .WithName("status")
                    .WithDescription("Show the current Discord notification routing"),
                new SlashCommandBuilder()
                    .WithName("rvr")
                    .WithDescription("Toggle all RvR notifications in this channel"),
                new SlashCommandBuilder()
                    .WithName("server")
                    .WithDescription("Toggle all server notifications in this channel"),
                new SlashCommandBuilder()
                    .WithName("pve")
                    .WithDescription("Toggle PvE notifications in this channel")
                    .AddOption(new SlashCommandOptionBuilder()
                        .WithName("realm")
                        .WithDescription("Select all realms or one realm")
                        .WithType(ApplicationCommandOptionType.String)
                        .WithRequired(false)
                        .AddChoice("All", DiscordNotificationRoutingService.AllRealmFilter)
                        .AddChoice("Albion", "albion")
                        .AddChoice("Hibernia", "hibernia")
                        .AddChoice("Midgard", "midgard"))
            };

            HashSet<string> registeredNames = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                IReadOnlyCollection<SocketApplicationCommand> registeredCommands =
                    await guild.GetApplicationCommandsAsync();

                foreach (SocketApplicationCommand registeredCommand in registeredCommands)
                {
                    string registeredCommandName = registeredCommand.Name;
                    if (!IsNotificationCommand(registeredCommandName))
                        continue;

                    bool needsPveOptionMigration =
                        string.Equals(registeredCommandName, "pve", StringComparison.OrdinalIgnoreCase) &&
                        !HasRealmOption(registeredCommand);
                    if (IsRemovedCommand(registeredCommandName) ||
                        needsPveOptionMigration ||
                        registeredNames.Contains(registeredCommandName))
                    {
                        await registeredCommand.DeleteAsync();
                        continue;
                    }

                    registeredNames.Add(registeredCommandName);
                }
            }
            catch (Exception exception)
            {
                Log.Error($"Could not inspect Discord notification commands in guild {guild.Id}", exception);
            }

            foreach (SlashCommandBuilder command in commands)
            {
                var commandProperties = command.Build();
                string commandName = commandProperties.Name.Value;
                if (registeredNames.Contains(commandName))
                    continue;

                try
                {
                    await guild.CreateApplicationCommandAsync(commandProperties);
                    registeredNames.Add(commandName);
                }
                catch (Exception exception)
                {
                    Log.Error($"Could not register Discord notification command in guild {guild.Id}", exception);
                }
            }
        }

        private static bool IsNotificationCommand(string commandName) =>
            string.Equals(commandName, "status", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(commandName, "rvr", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(commandName, "server", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(commandName, "pve", StringComparison.OrdinalIgnoreCase) ||
            IsRemovedCommand(commandName);

        private static bool IsRemovedCommand(string commandName) =>
            string.Equals(commandName, "rvr-off", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(commandName, "server-off", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(commandName, "pve-off", StringComparison.OrdinalIgnoreCase);

        private static bool HasRealmOption(SocketApplicationCommand command)
        {
            foreach (SocketApplicationCommandOption option in command.Options)
            {
                if (string.Equals(option.Name, "realm", StringComparison.OrdinalIgnoreCase) &&
                    option.Type == ApplicationCommandOptionType.String)
                    return true;
            }

            return false;
        }

        public static async Task HandleSlashAsync(SocketSlashCommand command)
        {
            string commandName = command.Data.Name;
            if (!string.Equals(commandName, "status", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(commandName, "rvr", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(commandName, "server", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(commandName, "pve", StringComparison.OrdinalIgnoreCase))
                return;

            if (command.GuildId == null || command.Channel is not SocketTextChannel textChannel)
            {
                await command.RespondAsync("This command must be used in a server text channel.", ephemeral: true);
                return;
            }

            SocketGuildUser guildUser = textChannel.Guild.GetUser(command.User.Id);
            if (guildUser == null ||
                (!guildUser.GuildPermissions.Administrator &&
                 !guildUser.GuildPermissions.ManageGuild &&
                 !guildUser.GuildPermissions.ManageChannels))
            {
                await command.RespondAsync("You need Administrator, Manage Server, or Manage Channels permission.", ephemeral: true);
                return;
            }

            if (string.Equals(commandName, "status", StringComparison.OrdinalIgnoreCase))
            {
                await command.RespondAsync(BuildStatus(textChannel), ephemeral: true);
                return;
            }

            string group = commandName.StartsWith("rvr", StringComparison.OrdinalIgnoreCase)
                ? DiscordNotificationRoutingService.RvrGroup
                : commandName.StartsWith("server", StringComparison.OrdinalIgnoreCase)
                    ? DiscordNotificationRoutingService.ServerGroup
                    : DiscordNotificationRoutingService.PveGroup;

            string realmFilter = DiscordNotificationRoutingService.AllRealmFilter;
            if (group == DiscordNotificationRoutingService.PveGroup)
            {
                foreach (SocketSlashCommandDataOption option in command.Data.Options)
                {
                    if (string.Equals(option.Name, "realm", StringComparison.OrdinalIgnoreCase))
                    {
                        realmFilter = option.Value?.ToString();
                        break;
                    }
                }
            }

            bool toggled = group == DiscordNotificationRoutingService.PveGroup
                ? DiscordNotificationRoutingService.ToggleChannel(
                    textChannel.Guild.Id.ToString(),
                    group,
                    textChannel.Id.ToString(),
                    realmFilter,
                    command.User.Username,
                    out bool enabled,
                    out string error)
                : DiscordNotificationRoutingService.ToggleChannel(
                    textChannel.Guild.Id.ToString(),
                    group,
                    textChannel.Id.ToString(),
                    command.User.Username,
                    out enabled,
                    out error);

            if (!toggled)
            {
                await command.RespondAsync($"Could not toggle the route: {error}", ephemeral: true);
                return;
            }

            string label = group == DiscordNotificationRoutingService.ServerGroup
                ? "Server"
                : group == DiscordNotificationRoutingService.RvrGroup
                    ? "RvR"
                    : "PvE";
            string action = enabled ? "enabled" : "disabled";
            if (group == DiscordNotificationRoutingService.PveGroup && enabled)
            {
                string activeRealmFilter = DiscordNotificationRoutingService.GetChannelRealmFilter(
                    textChannel.Guild.Id.ToString(),
                    group,
                    textChannel.Id.ToString());
                await command.RespondAsync(
                    $"{label} notifications are now **{action}** for {FormatRealmDescription(activeRealmFilter)} in this channel. Existing channels remain configured.",
                    ephemeral: true);
                return;
            }

            await command.RespondAsync(
                $"{label} notifications are now **{action}** in this channel. Existing channels remain configured.",
                ephemeral: true);
        }

        private static string BuildStatus(SocketTextChannel textChannel)
        {
            var status = new System.Text.StringBuilder();
            string guildId = textChannel.Guild.Id.ToString();
            string channelId = textChannel.Id.ToString();
            bool serverEnabled = IsChannelEnabled(guildId, channelId, DiscordNotificationRoutingService.ServerGroup);
            bool rvrEnabled = IsChannelEnabled(guildId, channelId, DiscordNotificationRoutingService.RvrGroup);
            string pveRealmFilter = DiscordNotificationRoutingService.GetChannelRealmFilter(
                guildId,
                DiscordNotificationRoutingService.PveGroup,
                channelId);
            bool pveEnabled = pveRealmFilter != null;

            status.AppendLine($"### {textChannel.Guild.Name}");
            status.AppendLine();
            status.AppendLine("✅ This channel has the following notification settings:");
            status.AppendLine(
                $"{ServerEmoji} **Server** notifications are **{GetStatusLabel(serverEnabled)}**.");
            status.AppendLine(
                $"{RvrEmoji} **RvR** notifications are **{GetStatusLabel(rvrEnabled)}**.");
            status.AppendLine(
                pveEnabled
                    ? $"{PveEmoji} **PvE** notifications are **Enabled** for {FormatRealmDescription(pveRealmFilter)}."
                    : $"{PveEmoji} **PvE** notifications are **Disabled**.");

            return status.ToString();
        }

        private static string GetStatusLabel(bool enabled) => enabled ? "Enabled" : "Disabled";

        private static string FormatRealmDescription(string realmFilter)
        {
            return realmFilter?.ToLowerInvariant() switch
            {
                "albion" => $"realm {AlbionEmoji} **Albion**",
                "hibernia" => $"realm {HiberniaEmoji} **Hibernia**",
                "midgard" => $"realm {MidgardEmoji} **Midgard**",
                _ => $"realms {AlbionEmoji} **Albion**, {HiberniaEmoji} **Hibernia**, {MidgardEmoji} **Midgard**"
            };
        }

        private static bool IsChannelEnabled(
            string guildId,
            string channelId,
            string group)
        {
            IReadOnlyList<string> channelIds = DiscordNotificationRoutingService.GetChannelIds(guildId, group);
            foreach (string configuredChannelId in channelIds)
            {
                if (string.Equals(configuredChannelId, channelId, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }
    }
}
