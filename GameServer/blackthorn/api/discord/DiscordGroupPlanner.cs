using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;
using DOL.Database;
using DOL.GS.ServerProperties;

namespace DOL.GS;

// Discord is a client of the same planner as /btgrp and the website. No second roster.
public static class DiscordGroupPlanner
{
    private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(DiscordGroupPlanner));
    private static readonly ConcurrentDictionary<string, Session> Sessions = new();
    private static readonly SemaphoreSlim RegistrationGate = new(1, 1);
    private sealed class Session
    {
        public ulong UserId;
        public string Account;
        public string PostingId;
        public string RoleId;
        public string RequestId;
        public string InvitationId;
        public int Page;
        public DateTime ExpiresAt = DateTime.UtcNow.AddMinutes(15);
    }

    public static string WebsiteUrl => (string.IsNullOrWhiteSpace(Properties.BLACKTHORN_HOMEPAGE_LINK)
        ? "https://blackthorn-daoc.com" : Properties.BLACKTHORN_HOMEPAGE_LINK).TrimEnd('/') + "/groups";

    public static async Task RegisterAsync(DiscordSocketClient client)
    {
        if (!Properties.DISCORD_GROUP_PLANNER_ENABLED || !ulong.TryParse(Properties.DISCORD_GUILD_ID, out var guildId)) return;
        var guild = client.GetGuild(guildId);
        if (guild == null) return;
        await RegistrationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            bool hasBtgrp = false;
            bool hasGrp = false;
            foreach (SocketApplicationCommand command in await guild.GetApplicationCommandsAsync().ConfigureAwait(false))
            {
                if (command.Name == "btgrp")
                    hasBtgrp = true;
                else if (command.Name == "grp")
                    hasGrp = true;
            }

            if (!hasBtgrp)
                await guild.CreateApplicationCommandAsync(new SlashCommandBuilder()
                    .WithName("btgrp").WithDescription("Plan a Blackthorn group, apply or manage your reservations").Build());
            if (!hasGrp)
                await guild.CreateApplicationCommandAsync(new SlashCommandBuilder()
                    .WithName("grp").WithDescription("Plan a Blackthorn group, apply or manage your reservations").Build());
        }
        catch (Exception exception) { Log.Error("Could not register Discord group planner commands", exception); }
        finally
        {
            RegistrationGate.Release();
        }
    }

    public static async Task HandleSlashAsync(SocketSlashCommand command)
    {
        if (command.Data.Name != "btgrp" && command.Data.Name != "grp") return;
        await command.DeferAsync(ephemeral: true);
        await OpenAsync(command);
    }

    public static async Task HandleHttpAsync(IDiscordInteraction interaction)
    {
        if (interaction is ISlashCommandInteraction slash && (slash.Data.Name == "btgrp" || slash.Data.Name == "grp"))
            await OpenAsync(interaction);
        else if (interaction is IComponentInteraction component)
            await HandleComponentAsync(component);
    }

    private static bool IsAllowed(IDiscordInteraction interaction) => Properties.DISCORD_GROUP_PLANNER_ENABLED &&
        ulong.TryParse(Properties.DISCORD_GUILD_ID, out var guildId) && interaction.GuildId == guildId;

    private static async Task OpenAsync(IDiscordInteraction interaction)
    {
        if (!IsAllowed(interaction)) { await Reply(interaction, "The group planner is unavailable in this server."); return; }
        foreach (var entry in Sessions) if (entry.Value.ExpiresAt <= DateTime.UtcNow) Sessions.TryRemove(entry.Key, out _);
        if (Sessions.Count >= 1000) { await Reply(interaction, "The planner is busy. Please use the website or try again shortly."); return; }
        var id = Guid.NewGuid().ToString("N");
        var session = new Session { UserId = interaction.User.Id };
        Sessions[id] = session;
        try
        {
            var accounts = await OnGameLoop(() => LinkedAccounts(interaction.User.Id));
            if (accounts.Count == 0)
            {
                await ShowBoard(interaction, id, session);
                return;
            }
            if (accounts.Count == 1) { session.Account = accounts[0]; await ShowBoard(interaction, id, session); return; }
            var menu = new SelectMenuBuilder().WithCustomId($"btplan:{id}:account").WithPlaceholder("Choose a linked game account");
            for (int i = 0; i < Math.Min(25, accounts.Count); i++) menu.AddOption(accounts[i], accounts[i]);
            await Reply(interaction, "Choose the account whose characters you want to use.", new ComponentBuilder().WithSelectMenu(menu).Build());
        }
        catch (Exception exception) { Log.Error("Discord planner failed", exception); await Reply(interaction, "The planner is unavailable. Please try again."); }
    }

    public static async Task HandleComponentAsync(IComponentInteraction interaction)
    {
        if (!interaction.Data.CustomId.StartsWith("btplan:", StringComparison.Ordinal)) return;
        if (!interaction.HasResponded) await interaction.DeferAsync(ephemeral: true);
        if (!IsAllowed(interaction)) { await Reply(interaction, "The group planner is unavailable in this server."); return; }
        var parts = interaction.Data.CustomId.Split(':');
        if (parts.Length != 3 || !Sessions.TryGetValue(parts[1], out var session) || session.UserId != interaction.User.Id || session.ExpiresAt <= DateTime.UtcNow)
        { await Reply(interaction, "This planner session expired. Use /btgrp to open a fresh one."); return; }
        // Each rendered message gets a single-use state. Old buttons must never
        // operate on the group/role selected later in a different message.
        if (!Sessions.TryRemove(parts[1], out _)) { await Reply(interaction, "This action was already handled. Use the latest planner message."); return; }
        string value = null;
        if (interaction.Data.Values != null)
            foreach (var selected in interaction.Data.Values) { value = selected; break; }
        try
        {
            if (parts[2] == "account") session.Account = value;
            // Revalidate the current link on every action, including after unlinking Discord.
            var accounts = await OnGameLoop(() => LinkedAccounts(interaction.User.Id));
            if (session.Account != null && !accounts.Contains(session.Account))
            { await Reply(interaction, "This game account is no longer linked. Use /btgrp again."); return; }
            if (parts[2] == "posting") { session.PostingId = value; session.RoleId = null; session.RequestId = null; }
            if (parts[2] == "back") { session.PostingId = null; session.RoleId = null; session.RequestId = null; session.InvitationId = null; }
            if (parts[2] == "invitation") { session.InvitationId = value; session.PostingId = null; }
            if (parts[2] == "next") session.Page++;
            if (parts[2] == "previous") session.Page = Math.Max(0, session.Page - 1);
            if (parts[2] == "role") { session.RoleId = value; session.RequestId = null; }
            if (parts[2] == "request") { session.RequestId = value; session.RoleId = null; }
            if (parts[2] is "apply" or "accept" or "reject" or "withdraw" or "invite" or "accept-offer" or "decline-offer")
            {
                var result = await OnGameLoop(() => GroupPlannerService.ExecuteForDiscord(interaction.User.Id, session.Account, new PlannerCommand
                {
                    action = parts[2], postingId = session.PostingId, roleId = session.RoleId,
                    characterId = value, requestId = session.RequestId, invitationId = session.InvitationId
                }, interaction.User.Username));
                await Reply(interaction, result.success ? result.message : result.error);
                session.RoleId = null;
                session.RequestId = null;
                session.InvitationId = null;
            }
            await ShowBoard(interaction, parts[1], session);
        }
        catch (Exception exception) { Log.Error("Discord planner action failed", exception); await Reply(interaction, "The planner is unavailable. Please try again."); }
    }

    private static async Task ShowBoard(IDiscordInteraction interaction, string id, Session session)
    {
        Sessions.TryRemove(id, out _);
        id = Guid.NewGuid().ToString("N");
        Sessions[id] = session;
        bool guest = session.Account == null;
        var board = await OnGameLoop(() => guest ? GroupPlannerService.BrowseForDiscord(interaction.User.Id) :
            GroupPlannerService.ExecuteForDiscord(interaction.User.Id, session.Account, new PlannerCommand()));
        if (!board.success) { await Reply(interaction, board.error); return; }
        var components = new ComponentBuilder().WithButton("Plan on website", style: ButtonStyle.Link, url: WebsiteUrl);
        if (session.InvitationId != null)
        {
            foreach (var invitation in board.invitations)
            {
                if (invitation.id != session.InvitationId || !invitation.isRecipient) continue;
                PlannerPosting plan = null;
                PlannerAvailability availability = null;
                foreach (var item in board.postings) if (item.id == invitation.postingId) plan = item;
                foreach (var item in board.availability) if (item.id == invitation.availabilityId) availability = item;
                if (plan == null || availability == null) break;
                var choices = new SelectMenuBuilder().WithCustomId($"btplan:{id}:accept-offer").WithPlaceholder("Accept invitation with a character");
                foreach (var character in board.characters)
                {
                    if (character.realm != plan.realm || character.level < plan.minLevel || (plan.maxLevel > 0 && character.level > plan.maxLevel)) continue;
                    bool listed = false;
                    foreach (var candidate in availability.characters) if (candidate.id == character.id) listed = true;
                    if (listed && choices.Options.Count < 25) choices.AddOption(Clip($"{character.name} · L{character.level} {character.className}", 100), character.id);
                }
                if (choices.Options.Count > 0) components.WithSelectMenu(choices, row: 1);
                components.WithButton("Decline invitation", $"btplan:{id}:decline-offer", ButtonStyle.Danger)
                    .WithButton("All groups", $"btplan:{id}:back");
                string requestedRole = invitation.role == "Any" ? "" : invitation.role + " · ";
                await Reply(interaction, $"**{Escape(plan.leader)} invited you to {Escape(plan.objective)}**\n{requestedRole}<t:{plan.startTime.ToUnixTimeSeconds()}:F>\nAccept to reserve a place. Availability and capacity are checked again when you accept.", components.Build());
                return;
            }
            session.InvitationId = null;
        }
        PlannerPosting posting = null;
        foreach (var item in board.postings) if (item.id == session.PostingId) { posting = item; break; }
        if (posting == null)
        {
            components.WithButton("Find players / post availability", style: ButtonStyle.Link, url: WebsiteUrl + "?view=players")
                .WithButton("My plans", style: ButtonStyle.Link, url: WebsiteUrl + "?view=mine");
            var invitations = new SelectMenuBuilder().WithCustomId($"btplan:{id}:invitation").WithPlaceholder("Review your invitations");
            foreach (var invitation in board.invitations)
            {
                if (!invitation.isRecipient || invitations.Options.Count >= 25) continue;
                foreach (var plan in board.postings)
                    if (plan.id == invitation.postingId) invitations.AddOption(Clip($"{plan.leader} · {plan.objective}", 100), invitation.id, invitation.role == "Any" ? null : invitation.role);
            }
            if (invitations.Options.Count > 0) components.WithSelectMenu(invitations, row: 2);
            if (board.postings.Count == 0) { await Reply(interaction, guest ? "No active groups yet. Check back soon." : "No active groups in your characters' realms yet. Be the first to plan one.", components.Build()); return; }
            session.Page = Math.Min(session.Page, (board.postings.Count - 1) / 25);
            var select = new SelectMenuBuilder().WithCustomId($"btplan:{id}:posting").WithPlaceholder("Choose a group to view or apply");
            int start = session.Page * 25;
            for (int i = start; i < Math.Min(start + 25, board.postings.Count); i++)
            {
                var item = board.postings[i];
                int spaces = 0;
                foreach (var role in item.roles) spaces += Math.Max(0, role.capacity - role.accepted);
                select.AddOption($"{(guest ? ((eRealm)item.realm).ToString() + " / " : "")}Levels {item.minLevel}–{item.maxLevel} · {item.activityCategory} · {spaces} spaces left", item.id);
            }
            components.WithSelectMenu(select, row: 1)
                .WithButton("Previous", $"btplan:{id}:previous", disabled: session.Page == 0)
                .WithButton("Next", $"btplan:{id}:next", disabled: start + 25 >= board.postings.Count);
            await Reply(interaction, $"**Group planner** · page {session.Page + 1}\nReservations are shared with the website and in-game /btgrp. You do not need to be logged into the game.", components.Build());
            return;
        }
        components.WithButton("All groups", $"btplan:{id}:back");
        var embed = new EmbedBuilder().WithTitle(Clip(posting.objective, 100)).WithUrl(WebsiteUrl + "?plan=" + Uri.EscapeDataString(posting.id))
            .WithColor(new Color(140, 151, 167))
            .WithDescription($"Led by **{Escape(posting.leader)}** · levels {posting.minLevel}–{posting.maxLevel}\nStarts <t:{posting.startTime.ToUnixTimeSeconds()}:F> (<t:{posting.startTime.ToUnixTimeSeconds()}:R>)\nIn game: `/btgrp` → **Planner**");
        bool openPlaces = posting.roles.Count == 1 && posting.roles[0].name == "Any";
        foreach (var role in posting.roles) embed.AddField(openPlaces ? "Places" : role.name, $"{role.capacity - role.accepted} left · {role.accepted}/{role.capacity} reserved", true);
        var roster = new System.Text.StringBuilder();
        foreach (var request in posting.requests)
            roster.AppendLine($"{Escape(request.characterName)} · {(request.discordOnly ? "Discord member" : $"L{request.level} {request.className}")} · {(request.accepted ? "Reserved" : "Pending")}");
        if (roster.Length > 0) embed.AddField("Roster & applications", Clip(roster.ToString(), 1024));

        bool hasApplication = false;
        foreach (var request in posting.requests) if (request.isMine) hasApplication = true;
        if (openPlaces && !posting.isOwner && !hasApplication && session.RequestId == null && posting.roles[0].accepted < posting.roles[0].capacity)
            session.RoleId = posting.roles[0].id;

        if (session.RoleId != null && guest)
        {
            components.WithButton("Apply with Discord", $"btplan:{id}:apply", ButtonStyle.Success);
            embed.AddField("Discord application", "Apply with your Discord identity. Arrange a suitable character with the leader; no account linking is needed.");
        }
        else if (session.RoleId != null)
        {
            var characters = new SelectMenuBuilder().WithCustomId($"btplan:{id}:apply").WithPlaceholder("Apply with a character");
            int count = 0;
            foreach (var character in board.characters)
            {
                if (character.realm != posting.realm || character.level < posting.minLevel || (posting.maxLevel > 0 && character.level > posting.maxLevel)) continue;
                if (count++ >= 25) break;
                characters.AddOption(Clip($"{character.name} · L{character.level} {character.className}", 100), character.id);
            }
            if (characters.Options.Count > 0) components.WithSelectMenu(characters, row: 1);
            else embed.AddField("No eligible character", "Choose a character in this realm and level range on the website.");
        }
        else if (session.RequestId != null)
        {
            foreach (var request in posting.requests)
            {
                if (request.id != session.RequestId) continue;
                if (posting.isOwner)
                {
                    if (!request.accepted) components.WithButton("Accept", $"btplan:{id}:accept", ButtonStyle.Success);
                    components.WithButton(request.accepted ? "Remove reservation" : "Decline", $"btplan:{id}:reject", ButtonStyle.Danger);
                    if (request.accepted && !request.discordOnly) components.WithButton("Invite in game", $"btplan:{id}:invite");
                }
                if (request.isMine) components.WithButton("Withdraw", $"btplan:{id}:withdraw", ButtonStyle.Danger);
            }
        }
        else
        {
            if (!posting.isOwner && !hasApplication)
            {
                var roles = new SelectMenuBuilder().WithCustomId($"btplan:{id}:role").WithPlaceholder("Choose a role to apply");
                foreach (var role in posting.roles) if (role.accepted < role.capacity && roles.Options.Count < 25) roles.AddOption(role.name, role.id);
                if (roles.Options.Count > 0) components.WithSelectMenu(roles, row: 1);
            }
            var requests = new SelectMenuBuilder().WithCustomId($"btplan:{id}:request").WithPlaceholder("Manage an application or reservation");
            foreach (var request in posting.requests)
                if ((posting.isOwner || request.isMine) && requests.Options.Count < 25)
                    requests.AddOption(Clip($"{request.characterName} · {(request.discordOnly ? "Discord member" : $"L{request.level} {request.className}")} · {(request.accepted ? "Reserved" : "Pending")}", 100), request.id);
            if (requests.Options.Count > 0) components.WithSelectMenu(requests, row: 2);
        }
        await interaction.FollowupAsync(embed: embed.Build(), components: components.Build(), ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    private static List<string> LinkedAccounts(ulong userId)
    {
        var result = new List<string>();
        foreach (var settings in GameServer.Database.SelectObjects<DBAccountSettings>(DB.Column("DiscordID").IsEqualTo(userId.ToString())))
            if (!string.IsNullOrEmpty(settings.AccountName)) result.Add(settings.AccountName);
        return result;
    }
    private static Task<T> OnGameLoop<T>(Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        GameLoopService.Instance.Post(static state =>
        {
            try { state.completion.SetResult(state.action()); }
            catch (Exception exception) { state.completion.SetException(exception); }
        }, (action, completion));
        return completion.Task;
    }
    private static MessageComponent WebsiteButton() => new ComponentBuilder().WithButton("Open website planner", style: ButtonStyle.Link, url: WebsiteUrl).Build();
    private static Task Reply(IDiscordInteraction interaction, string text, MessageComponent components = null) =>
        interaction.FollowupAsync(text: text, components: components, ephemeral: true, allowedMentions: AllowedMentions.None);
    private static string Clip(string text, int length) => string.IsNullOrWhiteSpace(text) ? "Group plan" : text.Length <= length ? text : text[..(length - 1)] + "…";
    private static string Escape(string text) => Format.Sanitize(text ?? "");
}
