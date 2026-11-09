using Blackthorn.GS;
using DOL.Database;
using DOL.Events;
using DOL.GS.Commands;
using DOL.GS.Quests;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading;
using System;

namespace DOL.GS.Bots
{
    // /autobot diag detail for quests that stop advancing, turn-ins above all: a failed
    // turn-in changes no goal counter, so the party otherwise just looks idle.
    public sealed partial class BotParty
    {
        private string _turnInStep;
        private string _turnInResult;
        private int _turnInAttempts;
        private long _turnInAt;

        private void ResetTurnInDiagnostics()
        {
            _turnInStep = null;
            _turnInResult = null;
            _turnInAttempts = 0;
            _turnInAt = 0;
        }

        private void NoteTurnInAttempt(BotPlayer member, string npc, long now)
        {
            _turnInAttempts++;
            _turnInAt = now;
            _turnInStep = "reward event sent";
            string[] messages = member.Out is DummyPacketLib packets ? packets.RecentMessages() : Array.Empty<string>();
            _turnInResult = $"{member.Name} at {npc}: {(FindQuest(member, _questId) != null ? "quest STILL ACTIVE" : "quest left the journal")}; "
                + $"chat after: {string.Join(" | ", messages.TakeLast(2))}";
        }

        private void NoteTurnInRefused(BotPlayer member, string npc, long now)
        {
            _turnInAttempts++;
            _turnInAt = now;
            _turnInStep = "NPC is not a finisher for this quest";
            _turnInResult = $"{member.Name} at {npc}: skipped the reward event";
        }

        private void NoteTurnInButton(BotPlayer member, long now)
        {
            _turnInAttempts++;
            _turnInAt = now;
            _turnInStep = "finish button request sent";
            _turnInResult = $"{member.Name}: quests/finish requested";
        }

        private void AppendQuestDiagnostics(List<string> lines, long now)
        {
            if (_questId == 0) return;
            string last = _turnInAttempts == 0 ? "no attempt yet" : $"last {Math.Max(0, now - _turnInAt) / 1000.0:0.0}s ago: {_turnInResult}";
            lines.Add($"Turn-in: step {_turnInStep ?? "not started"}; attempts {_turnInAttempts}; {last}; next action in {Math.Max(0, _nextQuestAction - now) / 1000.0:0.0}s");
            foreach (BotPlayer member in _members)
                lines.Add(DescribeQuestMember(member));
        }

        private string DescribeQuestMember(BotPlayer member)
        {
            BotQuestClient client = member.QuestClient;
            string api = $"api ready {client.Ready}, requests {client.Requests}, failures {client.Failures}";
            PlayerRewardQuestProgress quest = FindQuest(member, _questId);
            if (quest == null)
                return $"Quest member {member.Name}: not on quest; participant {_questParticipants.Contains(member)}; "
                    + $"finished at limit {_questTemplate != null && member.HasFinishedRewardQuestAtLimit(_questTemplate, _questTemplate.MaxQuestCount)}; {api}";

            BTUIQuest journal = FindView(client.Journal, _questId);
            IEnumerable<string> open = quest.Goals.Where(g => !quest.IsGoalSatisfied(g)).Select(g =>
                $"#{g.GoalIndex} {g.Type} {g.Current}/{g.Target}{(journal?.ActiveStepIds?.Contains(g.ID) == true ? " active" : string.Empty)}");

            int rewards = quest.FinalRewards.Count + Math.Min(quest.NumOptionalRewardsChoice, quest.OptionalRewards.Count);
            int slots = eInventorySlot.LastBackpack - eInventorySlot.FirstBackpack + 1;
            int used = member.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).Count;
            bool room = member.Inventory.IsSlotsFree(rewards, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

            string finisher = "none in this region";
            if (Leader != null && NearestMarker(journal, Leader, EMapMarkerType.QuestFinish.GetStringValue()) is BTUIMapMarker marker)
            {
                GameNPC npc = NpcMgr.GetNPCByInternalID(marker.objectId);
                finisher = npc == null ? $"{marker.name} (no live NPC)"
                    : $"{npc.Name} alive {npc.IsAlive}, leader {npc.GetDistanceTo(Leader)}, member {npc.GetDistanceTo(member)}";
            }

            return $"Quest member {member.Name}: goals complete {quest.CheckGoalsCompleted()}; open [{string.Join(", ", open)}]; "
                + $"journal {(journal == null ? "MISSING" : "ok")}; finish type {quest.FinishType}; finisher ids {quest.FinisherInternalIDs?.Count ?? 0}; finisher {finisher}; "
                + $"bags {used}/{slots}, rewards {rewards}, room {room}; gainXP {member.GainXP}, gainRP {member.GainRP}; "
                + $"alive {member.IsAlive}, sitting {member.IsSitting}; {api}";
        }
    }
}
