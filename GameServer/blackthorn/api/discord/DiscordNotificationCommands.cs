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
        private const string EnabledEmoji = "✅";
        private const string DisabledEmoji = "❌";
        private const string ServerEmoji = "<:logo:1567891373879722004>";
        private const string RvrEmoji = "<:icon_rvr:1567922051887665162>";
        private const string PveEmoji = "<:icon_pve:1567922050272723014>";
        private const string AlbionEmoji = "<:albioncup:1567830388758286437>";
        private const string HiberniaEmoji = "<:hiberniatree:1567830390712832000>";
        private const string MidgardEmoji = "<:midgardhammer:1567830392084369599>";

        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(
            typeof(DiscordNotificationCommands));
        private static readonly System.Threading.SemaphoreSlim RegistrationGate = new(1, 1);

        public static async Task RegisterAsync(DiscordSocketClient client)
        {
            await RegistrationGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!await RegisterGlobalCoreAsync(client).ConfigureAwait(false))
                    return;

                foreach (SocketGuild guild in client.Guilds)
                    await RemoveGuildNotificationCommandsAsync(guild).ConfigureAwait(false);
            }
            finally
            {
                RegistrationGate.Release();
            }
        }

        private static async Task<bool> RegisterGlobalCoreAsync(DiscordSocketClient client)
        {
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
                    await client.GetGlobalApplicationCommandsAsync();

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
                Log.Error("Could not inspect global Discord notification commands.", exception);
                return false;
            }

            foreach (SlashCommandBuilder command in commands)
            {
                var commandProperties = command.Build();
                string commandName = commandProperties.Name.Value;
                if (registeredNames.Contains(commandName))
                    continue;

                try
                {
                    await client.CreateGlobalApplicationCommandAsync(commandProperties);
                    registeredNames.Add(commandName);
                }
                catch (Exception exception)
                {
                    Log.Error($"Could not register global Discord notification command /{commandName}.", exception);
                    return false;
                }
            }

            return true;
        }

        private static async Task RemoveGuildNotificationCommandsAsync(SocketGuild guild)
        {
            if (guild == null)
                return;

            try
            {
                IReadOnlyCollection<SocketApplicationCommand> registeredCommands =
                    await guild.GetApplicationCommandsAsync();

                foreach (SocketApplicationCommand registeredCommand in registeredCommands)
                {
                    if (!IsNotificationCommand(registeredCommand.Name))
                        continue;

                    await registeredCommand.DeleteAsync().ConfigureAwait(false);
                }
            }
            catch (Exception exception)
            {
                Log.Error($"Could not remove guild-scoped Discord notification commands from guild {guild.Id}.", exception);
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

            try
            {
                // Reply before any route loading or database work. Discord requires
                // an interaction response within three seconds.
                await command.RespondAsync("Processing notification settings...", ephemeral: true)
                    .ConfigureAwait(false);

            if (command.GuildId == null || command.Channel is not SocketTextChannel textChannel)
            {
                await UpdateResponseAsync(command, "This command must be used in a server text channel.");
                return;
            }

            IGuildUser guildUser = command.User as IGuildUser ??
                await ((IGuild)textChannel.Guild).GetUserAsync(command.User.Id, CacheMode.AllowDownload)
                    .ConfigureAwait(false);
            if (guildUser == null ||
                (!guildUser.GuildPermissions.Administrator &&
                 !guildUser.GuildPermissions.ManageGuild &&
                 !guildUser.GuildPermissions.ManageChannels))
            {
                await UpdateResponseAsync(command, "You need Administrator, Manage Server, or Manage Channels permission.");
                return;
            }

            if (string.Equals(commandName, "status", StringComparison.OrdinalIgnoreCase))
            {
                await UpdateResponseAsync(command, BuildStatus(textChannel));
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
                await UpdateResponseAsync(command, $"{DisabledEmoji} Could not toggle the route: {error}");
                return;
            }

            string label = group == DiscordNotificationRoutingService.ServerGroup
                ? "Server"
                : group == DiscordNotificationRoutingService.RvrGroup
                    ? "RvR"
                    : "PvE";
            string action = enabled ? "enabled" : "disabled";
            string actionEmoji = enabled ? EnabledEmoji : DisabledEmoji;
            if (group == DiscordNotificationRoutingService.PveGroup && enabled)
            {
                string activeRealmFilter = DiscordNotificationRoutingService.GetChannelRealmFilter(
                    textChannel.Guild.Id.ToString(),
                    group,
                    textChannel.Id.ToString());
                await UpdateResponseAsync(
                    command,
                    $"{actionEmoji} {label} notifications are now **{action}** for {FormatRealmDescription(activeRealmFilter)} in this channel.");
                return;
            }

                await UpdateResponseAsync(
                    command,
                $"{actionEmoji} {label} notifications are now **{action}** in this channel.");
            }
            catch (Exception exception)
            {
                Log.Error($"Discord notification command /{commandName} failed.", exception);
                try
                {
                    if (command.HasResponded)
                        await UpdateResponseAsync(command, "The notification command failed. Check the server log.");
                    else
                        await command.RespondAsync("The notification command failed. Check the server log.", ephemeral: true);
                }
                catch (Exception responseException)
                {
                    Log.Error($"Could not send the error response for Discord notification command /{commandName}.", responseException);
                }
            }
        }

        private static async Task UpdateResponseAsync(SocketSlashCommand command, string message)
        {
            await command.ModifyOriginalResponseAsync(properties => properties.Content = message)
                .ConfigureAwait(false);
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

            status.AppendLine("This channel has the following notification settings:");
            status.AppendLine(
                $"{ServerEmoji} **Server** notifications are **{GetStatusLabel(serverEnabled)}**.");
            status.AppendLine(
                $"{RvrEmoji} **RvR** notifications are **{GetStatusLabel(rvrEnabled)}**.");
            status.AppendLine(
                pveEnabled
                    ? $"{PveEmoji} **PvE** notifications are **Enabled** for {FormatRealmDescription(pveRealmFilter)}."
                    : $"{PveEmoji} **PvE** notifications are **Disabled**.");

            string permissionWarning = BuildBotPermissionWarning(textChannel);
            if (!string.IsNullOrEmpty(permissionWarning))
            {
                status.AppendLine();
                status.AppendLine(permissionWarning);
            }

            return status.ToString();
        }

        private static string BuildBotPermissionWarning(SocketTextChannel textChannel)
        {
            IGuildUser botUser = textChannel.Guild.CurrentUser;
            ChannelPermissions? permissions = botUser?.GetPermissions(textChannel);
            List<string> missingPermissions = new();

            if (permissions?.ViewChannel != true)
                missingPermissions.Add("View Channel");
            if (permissions?.SendMessages != true)
                missingPermissions.Add("Send Messages");
            if (permissions?.EmbedLinks != true)
                missingPermissions.Add("Embed Links");
            if (permissions?.UseExternalEmojis != true)
                missingPermissions.Add("Use External Emojis");

            if (missingPermissions.Count == 0)
                return null;

            return $"{DisabledEmoji} The bot cannot fully use this channel. " +
                $"Missing permissions: **{string.Join(", ", missingPermissions)}**.";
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
