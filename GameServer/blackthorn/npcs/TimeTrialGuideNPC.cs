using System;
using System.Collections.Generic;
using BlackthornLauncher;
using DOL.Events;
using DOL.GS.PacketHandler;

namespace DOL.GS;

/// <summary>Explains the realm's current trials and admits an eligible leader's group.</summary>
public class TimeTrialGuideNPC : GameNPC
{
    // Time trials are paused for now: no guides or portals are placed in the world.
    // Set to true to bring them back.
    public const bool SpawnInWorld = false;

    [GameServerStartedEvent]
    public static void SpawnGuides(DOLEvent e, object sender, EventArgs args)
    {
        if (!SpawnInWorld || !TimeTrialService.Instance.HasEnabledDefinitions())
            return;

        // Just outside each capital, 150 units east of where its city exit lands
        // players, facing them. Not inside the cities: game1127 crashes when moved
        // from a city world straight into a dungeon, which is what entering a trial does.
        SpawnGuide(239, eRealm.Albion, 552148, 511923, 2911, 40);     // Camelot Hills, "CAMELOT > CH EXIT"
        SpawnGuide(240, eRealm.Midgard, 805711, 730996, 5029, 177);   // Vale of Mularn, "jordheim exit 1"
        SpawnGuide(241, eRealm.Hibernia, 332883, 485215, 5215, 169);  // Lough Derg, "TNN > LOUGH DERG"
    }

    private static void SpawnGuide(ushort regionId, eRealm realm, int x, int y, int z, ushort model)
    {
        Region region = WorldMgr.GetRegion(regionId);
        if (region == null) return;

        TimeTrialGuideNPC guide = new()
        {
            Name = "Time Trial Guide",
            GuildName = "Time Trials",
            CurrentRegion = region,
            X = x,
            Y = y,
            Z = z,
            Heading = 1024,
            Model = model,
            Level = 50,
            Realm = realm,
            Flags = eFlags.PEACE,
            MaxSpeedBase = 0
        };
        guide.AddToWorld();
    }

    public override bool Interact(GamePlayer player)
    {
        if (!base.Interact(player)) return false;
        TurnTo(player, 500);

        // Launcher users get the Time Trials window; everyone else keeps the
        // whisper dialogue below.
        if (!string.IsNullOrEmpty(BlackthornWebSocket.GetPlayerToken(player)))
        {
            BlackthornWebSocket.PushOpenWindow(BlackthornWebSocket.GetPlayerToken(player),
                new WebSocketMessageDto_OpenWindow { WindowName = "TimeTrials" });
            return true;
        }

        if (TimeTrialService.Instance.TryGetReturnableRun(player, out _, out _))
            SayTo(player, "Your Time Trial is still running. Whisper [return] to go back in.");

        List<TimeTrialDefinition> trials = TimeTrialService.Instance.GetCurrentTrials(player.Realm);
        if (trials.Count == 0)
        {
            SayTo(player, "No Time Trials are open to your realm this week. Return when the challenge changes.");
            return true;
        }

        SayTo(player, "A Time Trial takes your whole nearby group into a private dungeon. Your leader begins the run; everyone must be alive, connected, nearby, out of combat, and meet its minimum level. A clear ends when every target falls, or the leader may finish early with a time penalty for each missed target. Whisper [trials] to hear what is open.");
        ShowTrials(player, trials);
        return true;
    }

    public override bool WhisperReceive(GameLiving source, string text)
    {
        if (source is not GamePlayer player || !base.WhisperReceive(source, text)) return false;
        if (!IsWithinRadius(player, WorldMgr.INTERACT_DISTANCE)) return false;

        List<TimeTrialDefinition> trials = TimeTrialService.Instance.GetCurrentTrials(player.Realm);
        string request = text?.Trim() ?? string.Empty;
        if (request.Equals("trials", StringComparison.OrdinalIgnoreCase))
        {
            ShowTrials(player, trials);
            return true;
        }

        if (request.Equals("return", StringComparison.OrdinalIgnoreCase))
        {
            TimeTrialService.Instance.TryReturnToTrial(player, out string returnMessage);
            SayTo(player, returnMessage);
            return true;
        }

        if (request.StartsWith("rules ", StringComparison.OrdinalIgnoreCase))
        {
            TimeTrialDefinition definition = FindTrial(trials, request[6..].Trim());
            if (definition == null) SayTo(player, "That trial is not available this week.");
            else ExplainTrial(player, definition);
            return true;
        }

        if (request.StartsWith("enter ", StringComparison.OrdinalIgnoreCase))
        {
            TimeTrialDefinition definition = FindTrial(trials, request[6..].Trim());
            if (definition == null)
            {
                SayTo(player, "That trial is not available this week.");
                return true;
            }

            if (player.Group != null && player.Group.Leader != player)
            {
                SayTo(player, "Only your group leader may take the party into a Time Trial.");
                return true;
            }

            // The service rechecks the entire group and all eligibility rules at entry.
            TimeTrialService.Instance.TryStartTrial(player, definition, out string message);
            SayTo(player, message);
            return true;
        }

        return false;
    }

    private void ShowTrials(GamePlayer player, List<TimeTrialDefinition> trials)
    {
        if (trials.Count == 0)
        {
            SayTo(player, "No Time Trials are open to your realm this week.");
            return;
        }

        foreach (TimeTrialDefinition definition in trials)
        {
            bool groupSizeReady = CanOfferEntry(player, definition.Rules);
            SayTo(player, $"{definition.DisplayName}: {definition.Rules.MinPlayers}-{definition.Rules.MaxPlayers} players, level {definition.Rules.MinLevel}+. Whisper [rules {definition.DefinitionId}] for details."
                + (groupSizeReady
                    ? $" As leader, choose [enter {definition.DefinitionId}] to take your group inside."
                    : " Gather the required group and ask its leader to speak to me for entry."));
        }
    }

    private void ExplainTrial(GamePlayer player, TimeTrialDefinition definition)
    {
        TimeTrialRules rules = definition.Rules;
        SayTo(player, $"{definition.DisplayName}: {rules.Describe(definition.ObjectiveType)} Bring {rules.MinPlayers}-{rules.MaxPlayers} players at level {rules.MinLevel} or higher. Only your group leader can start it.");
        if (rules.MobLevelBonus > 0)
            SayTo(player, $"Every monster in the instance gains {rules.MobLevelBonus} levels, up to level 65. Your level stays the same.");
        if (rules.MobLevel > 0)
            SayTo(player, $"Monsters use level {rules.MobLevel} before any trial level bonus.");
        if (!string.IsNullOrWhiteSpace(rules.ObjectiveNameContains))
            SayTo(player, $"Only monsters whose names contain '{rules.ObjectiveNameContains}' count toward the objective.");
        if (rules.TimeLimitSeconds > 0 && definition.ObjectiveType == "kill_all_mobs")
            SayTo(player, $"You have {rules.TimeLimitSeconds} seconds to complete the clear.");
        if (definition.MeleeCleaveRadius > 0)
            SayTo(player, $"Melee strikes can cleave nearby enemies within {definition.MeleeCleaveRadius} units.");
        if (rules.DeathExplosionDamage > 0)
            SayTo(player, $"Fallen targets explode for up to {rules.DeathExplosionDamage} body damage within {rules.DeathExplosionRadius} units.");
        if (definition.ObjectiveType == "kill_all_mobs")
            SayTo(player, $"If a target is lost, the leader can use /timetrial finish and accept {rules.MissingMobPenaltySeconds} seconds per remaining monster.");
        if (definition.ObjectiveType == "wave_survival")
            SayTo(player, $"The first wave has {rules.WaveInitialMobs} enemies; each later wave adds {rules.WaveMobsAdded}. You get {rules.WavePreparationSeconds} seconds before the first wave and {rules.WaveBreakSeconds} seconds between waves. Each wave raises enemy levels by {rules.WaveLevelIncrease}.");
        if (CanOfferEntry(player, rules))
            SayTo(player, $"Your group is large enough. Whisper [enter {definition.DefinitionId}] when everyone is ready.");
    }

    private static bool CanOfferEntry(GamePlayer player, TimeTrialRules rules)
    {
        if (player.Group != null && player.Group.Leader != player) return false;
        int count = player.Group?.MemberCount ?? 1;
        return count >= rules.MinPlayers && count <= rules.MaxPlayers;
    }

    private static TimeTrialDefinition FindTrial(List<TimeTrialDefinition> trials, string id)
    {
        foreach (TimeTrialDefinition definition in trials)
            if (definition.DefinitionId.Equals(id, StringComparison.OrdinalIgnoreCase))
                return definition;
        return null;
    }
}
