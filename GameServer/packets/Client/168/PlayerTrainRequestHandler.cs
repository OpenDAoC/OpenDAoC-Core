using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.Commands;
using DOL.GS.RealmAbilities;

namespace DOL.GS.PacketHandler.Client.v168
{
    /// <summary>
    /// handles Train clicks from Trainer Window
    /// </summary>
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.ChampionTrainHandler, "Handles Player Train", eClientStatus.PlayerInGame)]
    public class PlayerChampionTrainHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            // Train Champion Skills.

            uint x = packet.ReadInt();
            uint y = packet.ReadInt();
            int idLine = packet.ReadByte();
            int unk = packet.ReadByte();
            int row = packet.ReadByte();
            int skillIndex = packet.ReadByte();

            // idline not null so this is a Champion level training window.
            if (idLine <= 0)
                return;

            if (row <= 0 || skillIndex <= 0)
                return;

            LiveChampionsSpecialization clSpec = client.Player.GetSpecList().Where(sp => sp is LiveChampionsSpecialization).Cast<LiveChampionsSpecialization>().FirstOrDefault();
            List<Tuple<MiniLineSpecialization, List<Tuple<Skill, byte>>>> tree = null;

            if (clSpec != null)
                tree = clSpec.GetTrainerTreeDisplay(client.Player, clSpec.RetrieveTypeForIndex(idLine));

            if (tree == null)
            {
                client.Out.SendMessage("Could not find Champion Spec!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            Tuple<byte, MiniLineSpecialization> skillStatus = clSpec.GetSkillStatus(tree, row - 1, skillIndex - 1);

            if (skillStatus.Item1 == 1)
            {
                client.Out.SendMessage("You already have that ability!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (skillStatus.Item1 != 2)
            {
                client.Out.SendMessage("You do not meet the requirements for that ability!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (client.Player.ChampionSpecialtyPoints < 1)
            {
                client.Out.SendMessage("You do not have enough champion specialty points for that ability!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            skillStatus.Item2.Level++;
            client.Player.AddSpecialization(skillStatus.Item2);
            client.Player.RefreshSpecDependantSkills(false);
            client.Player.Out.SendUpdatePlayer();
            client.Player.Out.SendUpdatePoints();
            client.Player.Out.SendUpdatePlayerSkills(true);

            if (client.Player is BTPlayer btPlayer)
                btPlayer.castingComponent.UpdateSequences();

            client.Player.Out.SendChampionTrainerWindow(idLine);
            return;
        }
    }

    /// <summary>
    /// Handles Train clicks from Trainer Window
    /// </summary>
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.TrainHandler, "Handles Player Train", eClientStatus.PlayerInGame)]
    public class PlayerTrainHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            if (!TrainCommandHandler.CanTrain(client))
                return;

            // Specializations.
            uint size = 8;
            long position = packet.Position;
            List<uint> skills = new();
            Dictionary<uint, uint> amounts = new();
            bool stop = false;

            for (uint i = 0; i < size; i++)
            {
                uint code = packet.ReadInt();

                if (!stop)
                {
                    if (code == 0xFFFFFFFF)
                        stop = true;
                    else
                    {
                        if (!skills.Contains(code))
                            skills.Add(code);
                    }
                }
            }

            foreach (uint code in skills)
            {
                uint val = packet.ReadInt();

                if (val > 1)
                    amounts.TryAdd(code, val);
            }

            List<Specialization> specs = client.Player.GetSpecList().Where(e => e.Trainable).ToList();
            uint skillCount = 0;
            List<string> done = new();
            bool trained = false;

            foreach (Specialization spec in specs)
            {
                if (amounts.TryGetValue(skillCount, out uint level) && spec.Level < level)
                {
                    TrainCommandHandler.Train(client, spec, (int) level);
                    trained = true;
                }

                skillCount++;
            }

            amounts.Clear();

            // Realm abilities.
            packet.Seek(position + 64, System.IO.SeekOrigin.Begin);
            size = 50;
            List<(int Index, uint Value)> raAmounts = new();

            for (int i = 0; i < size; i++)
            {
                uint val = packet.ReadInt();

                if (val > 0)
                    raAmounts.Add((i, val));
            }

            if (raAmounts.Count > 0)
            {
                var raList = SkillBase.GetClassRealmAbilities(client.Player.CharacterClass.ID).Where(ra => ra is not RR5RealmAbility).ToArray();
                List<(int Index, uint Value)> pending = raAmounts;
                bool shouldRetry;

                do
                {
                    bool progressMadeThisRound = false;
                    List<(int Index, uint Value)> retryNextRound = new();

                    foreach (var pair in pending)
                    {
                        RealmAbility ra = raList.ElementAtOrDefault(pair.Index);

                        if (ra == null)
                            continue;

                        RealmAbility playerRA = client.Player.GetAbility(ra.KeyName) as RealmAbility;

                        if (playerRA != null && (playerRA.Level >= ra.MaxLevel || playerRA.Level >= pair.Value))
                            continue;

                        int cost = 0;

                        for (int i = playerRA != null ? playerRA.Level : 0; i < pair.Value; i++)
                            cost += ra.CostForUpgrade(i);

                        if (client.Player.RealmSpecialtyPoints < cost)
                        {
                            client.Out.SendMessage($"{ra.Name} costs {cost} realm ability points!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            client.Out.SendMessage("You don't have that many realm ability points left to get this.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            continue;
                        }

                        // [BT] Extra check.
                        if (!ra.CheckRequirement(client.Player) || !ra.CheckRequirement(client.Player, (int) pair.Value))
                        {
                            // Might just be waiting on a prerequisite trained this same batch.
                            retryNextRound.Add(pair);
                            continue;
                        }

                        if (playerRA != null)
                            playerRA.Level = (int) pair.Value;
                        else
                        {
                            ra.Level = (int) pair.Value;
                            client.Player.AddRealmAbility(ra, false);
                        }

                        trained = true;
                        progressMadeThisRound = true;
                    }

                    pending = retryNextRound;
                    shouldRetry = progressMadeThisRound && pending.Count > 0;

                    // Let CheckRequirement see what we just trained.
                    if (shouldRetry)
                        client.Player.RefreshSpecDependantSkills(true);
                } while (shouldRetry);

                // Whatever's left genuinely failed CheckRequirement.
                foreach (var pair in pending)
                {
                    RealmAbility ra = raList.ElementAtOrDefault(pair.Index);

                    if (ra != null)
                        client.Out.SendMessage($"You are not experienced enough or are missing prerequisites to train {ra.Name}. Come back later.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            if (trained)
            {
                // [BT] Grants the matching hybrid archery spell (Longshot/Volley) now that the RA is owned, instead of waiting for the next login/trainer visit.
                DOL.GS.Spells.HybridArcherySpellLineSync.Sync(client.Player);
                client.Player.RefreshSpecDependantSkills(true);
                TrainCommandHandler.SendUpdates(client);
            }
        }
    }

    /// <summary>
    /// Summon trainer window
    /// </summary>
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.TrainWindowHandler, "Call Player Train Window", eClientStatus.PlayerInGame)]
    public class PlayerTrainWindowHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            if (!TrainCommandHandler.CanTrain(client))
                return;

            client.Out.SendTrainerWindow();
        }
    }
}
