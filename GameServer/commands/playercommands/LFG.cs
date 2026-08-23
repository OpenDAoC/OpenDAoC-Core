using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts.discord;
using DOL.GS.ServerProperties;
using DOL.Language;
using DOL.Network;

namespace DOL.GS.Commands
{
    [CmdAttribute(
         "&lfg",
         ePrivLevel.Player,
         "Broadcast a LFG message to other players in the same region",
         "/lfg <message>",
         "/lfg mock <class> <level> - Admin: add a fake player to your group",
         "/lfg mock lfg <class> <level> - Admin: add a fake player to live LFG",
         "/lfg mock request - Admin: have a random LFG mock ask to join your group",
         "/lfg mockgrp <id> <class> <level> [...] - Admin: create a standalone mock group",
         "/lfg mockclear - Admin: remove all LFG mock players, groups, and flags")]
    public class LFGCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const string LFG_TIMEOUT_KEY = "lastLFGTick";
        private const string MockAccountPrefix = "__lfg_mock__";
        private const string MockFlagNote = "Admin LFG mock";
        private const string MockJoinRequestMessage = "Mock request: I would like to join your group.";
        private const int MockGuildChancePercent = 75;
        private static readonly string[] MockGuildNames =
        {
            "Dawnbringers",
            "The Iron Vigil",
            "Ashen Company",
            "Wardens of the Vale",
            "Thornwatch",
            "The Gilded Hound",
            "Emberfall",
            "Old Bones Brigade"
        };
        private static readonly string[] MockGroupPurposes =
        {
            "XP grind, need more damage - whisper for an invite",
            "RvR roam in the frontiers, bring stealth detection",
            "Dungeon crawl for drops, all levels welcome"
        };
        private static readonly Dictionary<string, eCharacterClass> ClassAliases = BuildClassAliases();
        private static readonly Dictionary<int, Group> MockGroups = new();

        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplayMessage(client, LanguageMgr.GetTranslation(client.Account.Language, "Scripts.Players.Broadcast.NoText"));
                return;
            }

            if (args[1].Equals("mock", StringComparison.OrdinalIgnoreCase))
            {
                HandleMockCommand(client, args);
                return;
            }

            if (args[1].Equals("mockgrp", StringComparison.OrdinalIgnoreCase))
            {
                HandleMockGroupCommand(client, args);
                return;
            }

            if (args[1].Equals("mockclear", StringComparison.OrdinalIgnoreCase))
            {
                HandleMockClearCommand(client);
                return;
            }

            if (client.Player.IsMuted)
            {
                client.Player.Out.SendMessage("You have been muted. You cannot broadcast.", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
                return;
            }

            string message = string.Join(" ", args, 1, args.Length - 1);
            long lastLfgTick = client.Player.TempProperties.GetProperty<long>(LFG_TIMEOUT_KEY);
            int slowModeLength = Properties.LFG_SLOWMODE_LENGTH * 1000;

            if ((GameLoop.GameLoopTime - lastLfgTick) < slowModeLength && client.Account.PrivLevel == 1)
            {
                ChatUtil.SendSystemMessage(client, "PLCommands.LFG.List.Wait", Properties.LFG_SLOWMODE_LENGTH - (GameLoop.GameLoopTime - lastLfgTick) / 1000);
                return;
            }

            Broadcast(client.Player, message);
            ApplyKeywordActions(client.Player, message);
        }

        private static void ApplyKeywordActions(GamePlayer player, string message)
        {
            if (player is not BTPlayer btPlayer)
                return;

            string accountName = player.Client?.Account?.Name;
            if (string.IsNullOrEmpty(accountName))
                return;

            Group group = player.Group;

            if (group == null)
            {
                if (!LfgChatKeywords.MatchesLfg(message))
                    return;

                GroupWindowDto result = LiveGroupFinderService.Instance.FlagCurrentCharacter(accountName, btPlayer, message);

                if (!result.success || result.currentPlayer?.isFlaggedLfg != true)
                    return;

                ChatUtil.SendSystemMessage(player, $"You are now flagged as looking for a group for the next {LiveGroupFinderService.FlagExpirationHours} hours, with the note: {result.currentPlayer.lfgNote}. Use /lfgflag off to clear it.");
                return;
            }

            if (group.Leader != player || !LfgChatKeywords.MatchesLfm(message))
                return;

            GroupWindowDto purposeResult = LiveGroupFinderService.Instance.SetGroupPurpose(accountName, btPlayer, message);

            if (purposeResult.success)
                ChatUtil.SendSystemMessage(player, $"Your group's purpose is now: {purposeResult.group?.purpose}");
        }

        private static void Broadcast(GamePlayer player, string message)
        {
            string senderInfo = $"{player.Name} ({player.Level}, {player.CharacterClass.Name})";
            string realmTag = GetRealmString(player.Realm);

            foreach (GamePlayer otherPlayer in ClientService.Instance.GetPlayersForRealmWideChatMessage(player))
            {
                if (otherPlayer.IgnoreList.Contains(player.Name))
                    continue;

                // Admins (PrivLevel > 1) always see a realm-tagged prefix so they can identify the source realm
                string formattedMsg = otherPlayer.Client.Account.PrivLevel > 1
                    ? $"[LFG {realmTag}] {senderInfo}: {message}"
                    : LanguageMgr.GetTranslation(player.Client.Account.Language, "Scripts.Players.LFG.Message", senderInfo, message);

                otherPlayer.Out.SendMessage(formattedMsg, eChatType.CT_LookingForGroup, eChatLoc.CL_ChatWindow);
            }

            if (Properties.DISCORD_ACTIVE)
                WebhookMessage.LogChatMessage(player, eChatType.CT_LookingForGroup, message);

            if (player.Client.Account.PrivLevel == 1)
                player.Client.Player.TempProperties.SetProperty(LFG_TIMEOUT_KEY, GameLoop.GameLoopTime);
        }

        private static string GetRealmString(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => "ALB",
                eRealm.Midgard => "MID",
                eRealm.Hibernia => "HIB",
                _ => "NONE",
            };
        }

        private static void HandleMockCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (client.Account?.PrivLevel < (uint)ePrivLevel.Admin)
            {
                SendMockMessage(client, "Only admins can use /lfg mock.");
                return;
            }

            if (args.Length >= 3 && args[2].Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                ClearMocks(client);
                return;
            }

            if (args.Length >= 3 && args[2].Equals("request", StringComparison.OrdinalIgnoreCase))
            {
                HandleMockJoinRequestCommand(client);
                return;
            }

            bool createLfgFlag = args.Length >= 3 && args[2].Equals("lfg", StringComparison.OrdinalIgnoreCase);
            int classArgIndex = createLfgFlag ? 3 : 2;
            int levelArgIndex = createLfgFlag ? 4 : 3;

            if (args.Length <= levelArgIndex)
            {
                SendMockMessage(client, "Usage: /lfg mock <class> <level> or /lfg mock lfg <class> <level>");
                return;
            }

            if (!TryParseClass(args[classArgIndex], out eCharacterClass characterClass))
            {
                SendMockMessage(client, $"Unknown class '{args[classArgIndex]}'. Try wizard, minstrel, healer, druid, warrior, hero, etc.");
                return;
            }

            if (!int.TryParse(args[levelArgIndex], out int level))
            {
                SendMockMessage(client, $"Invalid level '{args[levelArgIndex]}'.");
                return;
            }

            level = Math.Clamp(level, 1, 50);

            if (!createLfgFlag && client.Player.Group?.MemberCount >= 8)
            {
                SendMockMessage(client, "Your group is full.");
                return;
            }

            FakePlayer fakePlayer = CreateMockPlayer(client.Player, characterClass, level);

            if (fakePlayer == null)
            {
                SendMockMessage(client, "Could not create LFG mock player.");
                return;
            }

            if (createLfgFlag)
            {
                CreateMockLfgFlag(fakePlayer, client.Player);
                SendMockMessage(client, $"Created LFG mock: {fakePlayer.Name}, level {fakePlayer.Level} {fakePlayer.CharacterClass.Name}.");
                return;
            }

            if (AddMockToGroup(client.Player, fakePlayer))
                SendMockMessage(client, $"Added group mock: {fakePlayer.Name}, level {fakePlayer.Level} {fakePlayer.CharacterClass.Name}.");
            else
                SendMockMessage(client, "Your group is full.");
        }

        private static void HandleMockGroupCommand(GameClient client, string[] args)
        {
            if (!CanManageMocks(client))
                return;

            if (args.Length < 5 || !int.TryParse(args[2], out int groupId) || groupId < 1 || (args.Length - 3) % 2 != 0)
            {
                SendMockMessage(client, "Usage: /lfg mockgrp <id> <class> <level> [<class> <level> ...]");
                return;
            }

            if (MockGroups.ContainsKey(groupId))
            {
                SendMockMessage(client, $"Mock group {groupId} already exists. Use /lfg mockclear first.");
                return;
            }

            List<(eCharacterClass characterClass, int level)> members = new();
            for (int index = 3; index < args.Length; index += 2)
            {
                if (!TryParseClass(args[index], out eCharacterClass characterClass) || !int.TryParse(args[index + 1], out int level))
                {
                    SendMockMessage(client, $"Invalid member '{args[index]} {args[index + 1]}'.");
                    return;
                }

                members.Add((characterClass, Math.Clamp(level, 1, 50)));
            }

            if (members.Count > Properties.GROUP_MAX_MEMBER)
            {
                SendMockMessage(client, $"A mock group can contain at most {Properties.GROUP_MAX_MEMBER} members.");
                return;
            }

            List<FakePlayer> fakePlayers = new();
            foreach ((eCharacterClass characterClass, int level) in members)
            {
                FakePlayer fakePlayer = CreateMockPlayer(client.Player, characterClass, level, groupId);
                if (fakePlayer == null)
                {
                    foreach (FakePlayer createdPlayer in fakePlayers)
                        createdPlayer.Delete();

                    SendMockMessage(client, "Could not create LFG mock group.");
                    return;
                }

                fakePlayers.Add(fakePlayer);
            }

            Group group = new(fakePlayers[0]);
            group.AddMember(fakePlayers[0]);
            for (int index = 1; index < fakePlayers.Count; index++)
                group.AddMember(fakePlayers[index]);

            GroupMgr.AddGroup(group);
            MockGroups[groupId] = group;

            string purpose = MockGroupPurposes[Util.Random(0, MockGroupPurposes.Length - 1)];
            LiveGroupFinderService.Instance.SetGroupPurpose(group, purpose);

            SendMockMessage(client, $"Created mock group {groupId}: {string.Join(", ", fakePlayers.Select(player => $"{player.Level} {player.CharacterClass.Name}"))}.");
            SendMockMessage(client, $"Mock group {groupId} purpose: {purpose}");
        }

        private static void HandleMockJoinRequestCommand(GameClient client)
        {
            if (!CanManageMocks(client))
                return;

            if (client.Player is not BTPlayer player)
                return;

            if (player.Group != null && player.Group.Leader != player)
            {
                SendMockMessage(client, "You must lead your group to receive join requests.");
                return;
            }

            List<FakePlayer> candidates = GetFlaggedLfgMocks(player.Realm);

            if (candidates.Count == 0)
            {
                SendMockMessage(client, "No LFG mock players are available. Create one with /lfg mock lfg <class> <level>.");
                return;
            }

            FakePlayer requester = candidates[Util.Random(0, candidates.Count - 1)];
            GroupJoinRequestResult result = LiveGroupFinderService.Instance.RequestToJoinGroup(
                requester: requester,
                leaderCharacterId: player.InternalID,
                message: MockJoinRequestMessage);

            SendMockMessage(client, result.success
                ? $"{requester.Name} (level {requester.Level} {requester.CharacterClass.Name}) asked to join your group."
                : $"Could not send the mock request: {result.error}");
        }

        // Only mocks already spawned into the world can be looked up by character id, so a mock
        // still waiting to be added would have its request pruned before the leader sees it.
        private static List<FakePlayer> GetFlaggedLfgMocks(eRealm realm)
        {
            List<FakePlayer> candidates = new();

            foreach (FakePlayer fakePlayer in FakePlayerService.FakePlayers)
            {
                if (fakePlayer == null ||
                    fakePlayer.Group != null ||
                    fakePlayer.Realm != realm ||
                    !IsLfgMockPlayer(fakePlayer) ||
                    !LiveGroupFinderService.Instance.IsFlaggedAsLfg(fakePlayer.InternalID))
                {
                    continue;
                }

                candidates.Add(fakePlayer);
            }

            return candidates;
        }

        private static void HandleMockClearCommand(GameClient client)
        {
            if (CanManageMocks(client))
                ClearMocks(client);
        }

        private static bool CanManageMocks(GameClient client)
        {
            if (client?.Player == null)
                return false;

            if (client.Account?.PrivLevel >= (uint)ePrivLevel.Admin)
                return true;

            SendMockMessage(client, "Only admins can use LFG mock commands.");
            return false;
        }

        private static bool AddMockToGroup(GamePlayer leader, GamePlayer fakePlayer)
        {
            if (leader.Group == null)
            {
                Group group = new(leader);
                group.AddMember(leader);
                GroupMgr.AddGroup(group);
            }

            if (leader.Group.MemberCount >= 8)
                return false;

            leader.Group.AddMember(fakePlayer);
            return true;
        }

        private static FakePlayer CreateMockPlayer(GamePlayer owner, eCharacterClass characterClass, int level, int? mockGroupId = null)
        {
            ICharacterClass classInfo = ScriptMgr.FindCharacterClass((int)characterClass);
            if (classInfo == null)
                return null;

            string shortId = Guid.NewGuid().ToString("N")[..6];
            string accountName = $"{MockAccountPrefix}{shortId}";
            string name = mockGroupId.HasValue
                ? $"MockGrp{mockGroupId.Value}{classInfo.Name}{shortId[..3]}"
                : $"Mock{classInfo.Name}{shortId[..3]}";

            DbAccount account = new()
            {
                Name = accountName,
                Password = "mock",
                PrivLevel = 1,
                Realm = (int)owner.Realm,
                Language = owner.Client?.Account?.Language ?? "EN",
                CreationDate = DateTime.UtcNow,
                LastLogin = DateTime.UtcNow
            };

            DbCoreCharacter character = new()
            {
                Name = name,
                AccountName = accountName,
                Xpos = owner.X + Util.Random(-60, 60),
                Ypos = owner.Y + Util.Random(-60, 60),
                Zpos = owner.Z,
                Region = owner.CurrentRegionID,
                Realm = (int)owner.Realm,
                GuildID = string.Empty,
                Level = level,
                Class = (int)characterClass,
                LastPlayed = DateTime.UtcNow,
                CreationDate = DateTime.UtcNow
            };

            account.Characters = new[] { character };

            FakeClient fakeClient = new();
            SessionId sessionId = GameServer.Instance.GetNewSessionId();
            fakeClient.Version = GameClient.eClientVersion.Version1127;
            fakeClient.ClientType = GameClient.eClientType.LabyrinthOfTheMinotaur;
            fakeClient.Account = account;
            fakeClient.Out = new DummyPacketLib();
            fakeClient.OnConnect(sessionId);

            FakePlayer fakePlayer = new(fakeClient, character);
            fakeClient.Player = fakePlayer;
            fakePlayer.LoadFromDatabase(character);
            fakePlayer.SetCharacterClass((int)characterClass);
            fakePlayer.X = owner.X;
            fakePlayer.Y = owner.Y;
            fakePlayer.Z = owner.Z;
            fakePlayer.CurrentRegionID = owner.CurrentRegionID;
            fakePlayer.Realm = owner.Realm;
            fakePlayer.Level = (byte)level;
            fakePlayer.GuildName = Util.Chance(MockGuildChancePercent)
                ? MockGuildNames[Util.Random(0, MockGuildNames.Length - 1)]
                : null;
            fakePlayer.Health = fakePlayer.MaxHealth;
            fakePlayer.Mana = fakePlayer.MaxMana;
            fakePlayer.Endurance = fakePlayer.MaxEndurance;

            ClientService.Instance.FakeClientsToAddToWorld.Add(fakeClient);
            return fakePlayer;
        }

        private static void CreateMockLfgFlag(FakePlayer fakePlayer, GamePlayer requestor)
        {
            DateTime now = DateTime.UtcNow;
            DbLfgFlag flag = new()
            {
                CharacterId = fakePlayer.InternalID,
                AccountName = fakePlayer.Client.Account.Name,
                CharacterName = fakePlayer.Name,
                Level = fakePlayer.Level,
                ClassId = fakePlayer.CharacterClass.ID,
                Realm = (int)requestor.Realm,
                GuildName = fakePlayer.GuildName,
                FlaggedByCharacterId = requestor.InternalID,
                FlaggedAt = now,
                ExpiresAt = now.AddHours(4),
                Note = MockFlagNote
            };

            LiveGroupFinderService.AddFlag(flag);
        }

        private static void ClearMocks(GameClient client)
        {
            MockGroups.Clear();
            int removedPlayers = 0;
            foreach (FakePlayer fakePlayer in FakePlayerService.FakePlayers
                         .Where(IsLfgMockPlayer)
                         .ToList())
            {
                fakePlayer.Group?.RemoveMember(fakePlayer);
                fakePlayer.Delete();
                FakePlayerService.FakePlayers.Remove(fakePlayer);
                removedPlayers++;
            }

            foreach (GameClient fakeClient in ClientService.Instance.FakeClientsToAddToWorld
                         .Where(fakeClient => IsLfgMockPlayer(fakeClient.Player))
                         .ToList())
            {
                ClientService.Instance.FakeClientsToAddToWorld.Remove(fakeClient);
                removedPlayers++;
            }

            List<DbLfgFlag> flags = GameServer.Database
                .SelectObjects<DbLfgFlag>(DB.Column(nameof(DbLfgFlag.Note)).IsEqualTo(MockFlagNote))
                .Where(flag => (flag.AccountName ?? string.Empty).StartsWith(MockAccountPrefix, StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (DbLfgFlag flag in flags)
            {
                LiveGroupFinderService.DeleteFlag(flag);
            }

            SendMockMessage(client, $"Cleared {removedPlayers} LFG mock player(s) and {flags.Count} LFG mock flag(s).");
        }

        private static void SendMockMessage(GameClient client, string message)
        {
            client?.Out?.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static bool IsLfgMockPlayer(GamePlayer player)
        {
            return player?.Client?.Account?.Name?.StartsWith(MockAccountPrefix, StringComparison.OrdinalIgnoreCase) == true;
        }

        private static bool TryParseClass(string rawClassName, out eCharacterClass characterClass)
        {
            string key = NormalizeClassName(rawClassName);
            if (ClassAliases.TryGetValue(key, out characterClass))
                return true;

            characterClass = eCharacterClass.Unknown;
            return false;
        }

        private static Dictionary<string, eCharacterClass> BuildClassAliases()
        {
            Dictionary<string, eCharacterClass> aliases = new(StringComparer.OrdinalIgnoreCase);

            foreach (eCharacterClass value in Enum.GetValues(typeof(eCharacterClass)).Cast<eCharacterClass>())
            {
                if (value == eCharacterClass.Unknown)
                    continue;

                aliases[NormalizeClassName(value.ToString())] = value;

                ICharacterClass classInfo = ScriptMgr.FindCharacterClass((int)value);
                if (!string.IsNullOrWhiteSpace(classInfo?.Name))
                    aliases[NormalizeClassName(classInfo.Name)] = value;
            }

            aliases["wiz"] = eCharacterClass.Wizard;
            aliases["min"] = eCharacterClass.Minstrel;
            aliases["ment"] = eCharacterClass.Mentalist;
            aliases["rm"] = eCharacterClass.Runemaster;
            aliases["sm"] = eCharacterClass.Spiritmaster;
            aliases["sb"] = eCharacterClass.Shadowblade;
            aliases["ns"] = eCharacterClass.Nightshade;
            aliases["inf"] = eCharacterClass.Infiltrator;
            aliases["cleric"] = eCharacterClass.Cleric;

            return aliases;
        }

        private static string NormalizeClassName(string value)
        {
            return new string((value ?? string.Empty)
                .Where(char.IsLetterOrDigit)
                .Select(char.ToLowerInvariant)
                .ToArray());
        }
    }
}
