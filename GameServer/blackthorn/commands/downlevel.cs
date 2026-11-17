/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 * 
 */

using System;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Friends;
using BlackthornLauncher;
using DOL.GS.API;
using Newtonsoft.Json;
using WebSocketSharp.Server;
using DOL.AI.Brain;
using Discord;
using Blackthorn.GS.QuestDirector;

namespace DOL.GS.Commands
{
    [Cmd(
        "&downlevel",
        ePrivLevel.Player,
        "downlevel.",
        "downlevel"
        )]
    public class DownLevelCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            if (player == null)
                return;

            if (client.Player.CurrentRegionID == OldThidranki.RegionId)
            {
                client.Player.Out.SendMessage("This command is disabled in Thidranki", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            if (client.Player.IsCasting)
            {
                client.Player.Out.SendMessage("You can't downlevel whilst casting!", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                return;
            }

            if (!client.Player.IsAlive)
            {
                client.Player.Out.SendMessage("You're dead!", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                return;
            }

            if (args.Length >= 2 && args[1].Equals("sync", StringComparison.OrdinalIgnoreCase))
            {
                if (player.Group == null)
                {
                    player.Out.SendMessage("You must be in a group to use level sync.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    return;
                }

                if (player.Group.Leader != player)
                {
                    player.Out.SendMessage("Only the group leader can toggle level sync.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    return;
                }

                string syncArg = args.Length >= 3 ? args[2] : null;

                if (syncArg == null)
                {
                    if (player.Group.LevelSyncEnabled)
                        player.Group.LevelSync.Disable();
                    else
                    {
                        player.Group.LevelSync.Enable(player);
                        SignalQuestDirector(player, "downlevel sync");
                    }
                }
                else if (syncArg.Equals("on", StringComparison.OrdinalIgnoreCase))
                {
                    if (player.Group.LevelSyncEnabled)
                        player.Out.SendMessage("Group level sync is already enabled.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    else
                    {
                        player.Group.LevelSync.Enable(player);
                        SignalQuestDirector(player, "downlevel sync");
                    }
                }
                else if (syncArg.Equals("off", StringComparison.OrdinalIgnoreCase))
                {
                    if (!player.Group.LevelSyncEnabled)
                        player.Out.SendMessage("Group level sync is not enabled.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    else
                        player.Group.LevelSync.Disable();
                }
                else
                {
                    player.Out.SendMessage("Usage: /downlevel sync [on|off]", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                }

                return;
            }

            if (args.Length >= 2 && args[1].Equals("status", StringComparison.OrdinalIgnoreCase))
            {
                if (player.Group == null)
                {
                    player.Out.SendMessage("You must be in a group to use level sync.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    return;
                }

                bool enabled = player.Group.LevelSyncEnabled;
                player.Out.SendMessage(enabled ? "Group level sync is enabled." : "Group level sync is disabled.", eChatType.CT_System, eChatLoc.CL_ChatWindow);

                List<GamePlayer> members = player.Group.GetPlayersInTheGroup();

                if (enabled)
                {
                    GamePlayer lowestMember = members.OrderBy(m => m.Level).FirstOrDefault();
                    byte target = GroupLevelSyncPolicy.ComputeSyncTargetLevel(members.Select(m => m.Level));

                    if (lowestMember != null)
                        player.Out.SendMessage($"Lowest member: {lowestMember.Name} (level {lowestMember.Level}). Sync target: {target}.", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                }

                foreach (GamePlayer member in members)
                {
                    string state = member.HasActiveDownLevel ? $"synced to {member.DownLevelTo}" : "at anchor / not synced";
                    player.Out.SendMessage($"{member.Name}: level {member.Level}, {state}", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                }

                return;
            }

            if (player.HeldDownLevel > 0)
            {
                player.Out.SendMessage($"Your realm's objective has downleveled you to level {player.HeldDownLevel} while you are here. Leave to change your level.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            if (args.Length >= 2 && args[1].Equals("stop", StringComparison.OrdinalIgnoreCase))
            {
                if (player.Group?.LevelSyncEnabled == true)
                {
                    player.Out.SendMessage("Group level sync is controlled by the leader; use /downlevel sync off.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    return;
                }

                ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(player, eEffect.DownLevel);

                if (bolsterEffect != null)
                {
                    // Ending a downlevel turns a nearly dead low level character back into a
                    // full level one, so it may not be used to escape a fight.
                    if (DownLevelExitGuard.IsEngaged(player))
                    {
                        client.Player.Out.SendMessage("You can not stop your downlevel while you are in combat or a monster is after you.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        return;
                    }

                    bolsterEffect.End();
                }

                DownLevelExitGuard.CancelPendingEnd(player);
                player.DownLevelTo = 0;
                client.Player.Out.SendMessage("Effect stopped", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                SignalQuestDirector(player, "downlevel stop");
                return;
            }

            if (DownLevelActivationPolicy.IsHardcoreRun(player))
            {
                player.Out.SendMessage("Hardcore characters cannot downlevel.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            byte level;
            string conContext = string.Empty;
            string colorArg = args.Length >= 3 && args[1].Equals("color", StringComparison.OrdinalIgnoreCase) ? args[2] : args.Length >= 2 ? args[1] : null;

            if (colorArg != null && DownLevelConColorPolicy.TryParseColor(colorArg, out ConColor desiredColor))
            {
                if (player.TargetObject is not GameNPC targetNpc)
                {
                    player.Out.SendMessage("You must target a mob to use /downlevel <color>.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    return;
                }

                string colorName = desiredColor.ToString().ToLowerInvariant();
                ConColor currentColor = CharacterConLevelGrid.GetConColor(player.GetConLevel(targetNpc));

                if (currentColor == desiredColor)
                {
                    player.Out.SendMessage($"{targetNpc.Name} already cons {colorName} to you.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    return;
                }

                if (desiredColor < currentColor)
                {
                    player.Out.SendMessage("Downleveling can only make mobs con higher, not lower.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    return;
                }

                level = DownLevelConColorPolicy.GetLevelForConColor(player.Level, targetNpc.LevelToUse, desiredColor);

                if (level == 0)
                {
                    player.Out.SendMessage($"There is no level you can downlevel to that makes {targetNpc.Name} con {colorName}.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    return;
                }

                conContext = $" ({targetNpc.Name} cons {colorName})";
            }
            else if (args.Length < 2 || !byte.TryParse(args[1], out level))
            {
                client.Player.Out.SendMessage("Usage: /downlevel <level> (solo), /downlevel <con color> (solo, requires a target), /downlevel sync [on|off] (group leader), /downlevel status, /downlevel stop", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            if (player.Group != null)
            {
                player.Out.SendMessage("You cannot downlevel manually while grouped - the group leader can enable level sync with /downlevel sync on.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            if (level >= client.Player.Level || level <= 0)
            {
                client.Player.Out.SendMessage("You must downlevel to a lower level than your current level.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            if (level < 10)
            {
                client.Player.Out.SendMessage("You can't downlevel to a level under 10", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            ECSGameEffect existingEffect = EffectListService.GetEffectOnTarget(player, eEffect.DownLevel);
            int combatLockoutMilliseconds = DownLevelActivationPolicy.GetCombatLockoutMilliseconds(existingEffect != null);
            if (DownLevelExitGuard.IsEngaged(player, combatLockoutMilliseconds))
            {
                client.Player.Out.SendMessage("You can not use this command while you are in combat or a monster is after you.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return;
            }

            DownLevelExitGuard.CancelPendingEnd(player);

            if (existingEffect is DownLevelECSEffect dlEffect)
            {
                bool falling = level < player.DownLevelTo;

                if (falling)
                {
                    GroupLevelSync.ResetDamagedPulls(player);
                    player.CancelBolsterSensitiveBuffs();
                    player.CleanupPreBolsterEffects();

                    if (player.ControlledBrain != null)
                        player.CommandNpcRelease(true);
                }

                player.DownLevelTo = level;
                dlEffect.RecalculateBonuses(resetSpellHighWaterMarks: falling);
                player.PlayerObjectCache.Clear();

                client.Player.Out.SendMessage($"You are now downleveled to {level}{conContext}.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                SignalDownLevelStarted(player, conContext);
                return;
            }

            List<GameNPC> nearbyNpcs = player.GetNPCsInRadius(50000).ToList();
            GroupLevelSync.ResetDamagedPulls(player, nearbyNpcs);

            player.EffectList.CancelAll();
            if (player.ControlledBrain != null)
                player.CommandNpcRelease(true);

            foreach (GameNPC npc in nearbyNpcs)
            {
                if (npc.Brain is ControlledMobBrain brain && brain.GetPlayerOwner() == player)
                    npc.Die(npc);
            }

            player.DownLevelTo = level;
            player.StartDownLevelEffect();

            if (!player.GainXPPreference)
                player.Out.SendMessage("XP gain is enabled while you are using /downlevel. Your /xp off setting will apply again afterwards.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);

            client.Player.Out.SendMessage($"Effect started. You are now downleveled to {level}{conContext}.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
            SignalDownLevelStarted(player, conContext);
        }

        // Quest Director tutorials count a downlevel only once it has taken effect; a con colour
        // downlevel also counts as a plain one.
        private static void SignalDownLevelStarted(GamePlayer player, string conContext)
        {
            SignalQuestDirector(player, "downlevel");
            if (conContext.Length > 0)
                SignalQuestDirector(player, "downlevel color");
        }

        private static void SignalQuestDirector(GamePlayer player, string command) =>
            QuestDirectorNpcBehaviorService.Progress(player, new QuestDirectorObjectiveSignal("use-command", command));

        private static void ResetDamagedPulls(GamePlayer player, List<GameNPC> nearbyNpcs)
        {
            HashSet<GameLiving> playerAndPets = new() { player };

            foreach (GameNPC npc in nearbyNpcs)
            {
                if (npc.Brain is IControlledBrain controlledBrain && controlledBrain.GetPlayerOwner() == player)
                    playerAndPets.Add(npc);
            }

            foreach (GameNPC npc in nearbyNpcs)
            {
                if (!npc.IsAlive || playerAndPets.Contains(npc))
                    continue;

                bool hasDamageCredit;
                lock (npc.XpGainersLock)
                {
                    hasDamageCredit = npc.XPGainers.Any(pair => pair.Value > 0 && playerAndPets.Contains(pair.Key));
                }

                bool hasAggro = npc.Brain is StandardMobBrain brain &&
                    playerAndPets.Any(brain.IsInAggroList);

                if (!hasDamageCredit && !hasAggro)
                    continue;

                npc.EffectList.CancelAll();
                npc.effectListComponent.CancelAll();

                npc.ClearXPGainers();

                npc.Health = npc.MaxHealth;
                npc.Mana = npc.MaxMana;
                npc.Endurance = npc.MaxEndurance;

                if (npc.Brain is StandardMobBrain standardBrain)
                {
                    standardBrain.Disengage();
                    standardBrain.FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
                }
            }
        }
    }
}
