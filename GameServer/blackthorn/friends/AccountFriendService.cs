using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.Services;
using DOL.GS.PacketHandler;
using Newtonsoft.Json;

namespace DOL.GS
{
	internal static class AccountFriendService
	{
		private const int MaxFriendActivityItems = 20;
		private const int MaxRecommendedFriends = 10;
		private static readonly Regex DisplayNameRegex = new Regex("^[A-Za-z0-9 _-]{3,20}$", RegexOptions.Compiled);
		private static readonly Regex StatusTextRegex = new Regex("^[A-Za-z0-9 .,!?'-]{0,80}$", RegexOptions.Compiled);
		public static AccountHomeDto GetAccountHome(string accountName)
		{
			DbAccount account = GetAccount(accountName);
			if (account == null)
			{
				return null;
			}

				int characterPage = 1;
			DbAccountXCustomParam pageParam = Array.Find(account.CustomParams ?? [], p => p.KeyName == "CharacterPage");
			if (pageParam != null && int.TryParse(pageParam.Value, out int pg) && (pg == 1 || pg == 2))
			{
				characterPage = pg;
			}

			return new AccountHomeDto
			{
				accountName = account.Name,
				displayName = GetDisplayName(account),
				requiresDisplayName = string.IsNullOrWhiteSpace(GetDisplayName(account)),
				privacyMode = IsPrivacyModeEnabled(account),
				characterPage = characterPage,
				status = BuildAccountStatus(account),
				friends = BuildFriendSummaries(account),
				recommendedFriends = BuildRecommendedFriendSummaries(account),
				pendingFriendRequests = BuildPendingRequestSummaries(account.Name),
				activityFeed = BuildActivityFeed(account.Name)
			};
		}

		public static void TrackRecentGroupMembers(IEnumerable<GamePlayer> members)
		{
			if (members == null)
			{
				return;
			}

			List<string> accountNames = members
				.Where(member => member?.Client?.Account != null)
				.Select(member => NormalizeAccountName(member.Client.Account.Name))
				.Where(accountName => !string.IsNullOrWhiteSpace(accountName))
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToList();

			if (accountNames.Count < 2)
			{
				return;
			}

			foreach (string accountName in accountNames)
			{
				foreach (string groupedAccountName in accountNames)
				{
					if (string.Equals(accountName, groupedAccountName, StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}

					RedisManager.AddToListUniqueFront(
						GetRecommendedFriendRedisKey(accountName),
						groupedAccountName,
						MaxRecommendedFriends);
				}

				PushAccountHomeUpdate(accountName);
			}
		}

		public static bool TrySetDisplayName(DbAccount account, string requestedDisplayName, out string error)
		{
			error = string.Empty;
			if (account == null)
			{
				error = "Account not found.";
				return false;
			}

			string normalizedDisplayName = NormalizeDisplayName(requestedDisplayName);
			if (!IsValidDisplayName(normalizedDisplayName, out error))
			{
				return false;
			}

			account.DisplayName = normalizedDisplayName;
			GameServer.Database.SaveObject(account);
			return true;
		}

		public static bool TrySetStatus(string accountName, string requestedStatusText, out string error)
		{
			error = string.Empty;
			DbAccount account = GetAccount(accountName);
			if (account == null)
			{
				error = "Account not found.";
				return false;
			}

			if (!EnsureDisplayNameConfigured(account, out error))
			{
				return false;
			}

			string normalizedStatusText = NormalizeStatusText(requestedStatusText);
			if (!IsValidStatus(normalizedStatusText, out error))
			{
				return false;
			}
			account.FriendStatusText = normalizedStatusText;
			account.FriendStatusUpdatedAt = DateTime.UtcNow;
			GameServer.Database.SaveObject(account);

			foreach (DbFriend friend in account.Friends ?? Array.Empty<DbFriend>())
			{
				PushAccountHomeUpdate(friend.FriendAccountName);
			}
			PushAccountHomeUpdate(account.Name);

			TrackActivityForFriends(
				account.Name,
				"status",
				string.IsNullOrWhiteSpace(normalizedStatusText)
					? $"{GetEffectiveDisplayName(account)} cleared their status."
					: $"{GetEffectiveDisplayName(account)} updated their status: {normalizedStatusText}",
				GetOnlinePlayerForAccount(account.Name));

			return true;
		}

		public static bool TrySetPrivacyMode(string accountName, bool privacyMode, out string error)
		{
			error = string.Empty;
			DbAccount account = GetAccount(accountName);
			if (account == null)
			{
				error = "Account not found.";
				return false;
			}

			if (!EnsureDisplayNameConfigured(account, out error))
			{
				return false;
			}

			account.FriendPrivacyMode = privacyMode;
			GameServer.Database.SaveObject(account);
			NotifyFriendsOfPresenceChange(account.Name);
			return true;
		}

		public static bool TrySetFavorite(string accountName, string friendId, bool isFavorite, out string error)
		{
			error = string.Empty;
			DbAccount account = GetAccount(accountName);
			if (account == null)
			{
				error = "Account not found.";
				return false;
			}

			if (!EnsureDisplayNameConfigured(account, out error))
			{
				return false;
			}

			DbFriend friendRow = FindFriendRowById(account.Name, friendId);
			if (friendRow == null)
			{
				error = "That friend entry was not found.";
				return false;
			}

			friendRow.IsFavorite = isFavorite;
			GameServer.Database.SaveObject(friendRow);
			return true;
		}

		public static FriendOperationResult SendFriendRequest(GamePlayer requester, string targetCharacterName)
		{
			if (requester?.Client?.Account == null)
			{
				return FriendOperationResult.Fail("You must be logged in to use friends.");
			}

			return SendFriendRequestInternal(requester.Client.Account, requester.Name, targetCharacterName);
		}

		public static FriendOperationResult SendFriendRequest(string requesterAccountName, string targetIdentifier)
		{
			DbAccount requesterAccount = GetAccount(requesterAccountName);
			if (requesterAccount == null)
			{
				return FriendOperationResult.Fail("You must be logged in to use friends.");
			}

			string requesterCharacterName = GetLatestCharacter(requesterAccount)?.Name ?? GetEffectiveDisplayName(requesterAccount);
			return SendFriendRequestInternal(requesterAccount, requesterCharacterName, targetIdentifier);
		}

		private static FriendOperationResult SendFriendRequestInternal(DbAccount fromAccount, string requesterCharacterName, string targetIdentifier)
		{
			if (!EnsureDisplayNameConfigured(fromAccount, out string displayNameError))
			{
				return FriendOperationResult.Fail(displayNameError);
			}

			string normalizedTargetName = NormalizeCharacterName(targetIdentifier);
			if (string.IsNullOrEmpty(normalizedTargetName))
			{
				return FriendOperationResult.Fail("Enter a character or account name.");
			}

			DbCoreCharacter targetCharacter = FindCharacterByName(normalizedTargetName);
			DbAccount toAccount = targetCharacter != null
				? GetAccount(targetCharacter.AccountName)
				: GetAccount(normalizedTargetName);

			if (toAccount == null)
			{
				return FriendOperationResult.Fail("That character or account does not exist.");
			}

			if (string.Equals(fromAccount.Name, toAccount.Name, StringComparison.OrdinalIgnoreCase))
			{
				return FriendOperationResult.Fail("You cannot friend your own account.");
			}

			if (AreFriends(fromAccount, toAccount.Name))
			{
				return FriendOperationResult.Fail($"You are already friends with {GetEffectiveDisplayName(toAccount)}.");
			}

			DbFriendRequest reverseRequest = FindPendingRequest(toAccount.Name, fromAccount.Name);
			if (reverseRequest != null)
			{
				string responseMessage;
				if (!TryRespondToFriendRequest(fromAccount.Name, reverseRequest.ObjectId, true, out responseMessage))
				{
					return FriendOperationResult.Fail(responseMessage);
				}

				return FriendOperationResult.Ok($"Accepted {GetEffectiveDisplayName(toAccount)}'s pending friend request.");
			}

			DbFriendRequest existingRequest = FindPendingRequest(fromAccount.Name, toAccount.Name);
			if (existingRequest != null)
			{
				return FriendOperationResult.Fail($"You already sent {GetEffectiveDisplayName(toAccount)} a friend request.");
			}

			DbFriendRequest newRequest = new DbFriendRequest
			{
				FromAccountName = NormalizeAccountName(fromAccount.Name),
				ToAccountName = NormalizeAccountName(toAccount.Name),
				RequestCharacterName = requesterCharacterName,
				CreatedAt = DateTime.UtcNow
			};

			GameServer.Database.AddObject(newRequest);
			fromAccount.OutgoingFriendRequests = (fromAccount.OutgoingFriendRequests ?? new DbFriendRequest[0]).Append(newRequest).ToArray();
			toAccount.IncomingFriendRequests = (toAccount.IncomingFriendRequests ?? new DbFriendRequest[0]).Append(newRequest).ToArray();

			NotifyIncomingRequest(toAccount.Name, requesterCharacterName, GetEffectiveDisplayName(fromAccount));

			string targetLabel =  string.Empty;
			return FriendOperationResult.Ok($"Friend request sent to {GetEffectiveDisplayName(toAccount)}{targetLabel}.");
		}

		public static bool TryRespondToFriendRequest(string targetAccountName, string requestId, bool accept, out string message)
		{
			message = string.Empty;
			DbAccount targetAccount = GetAccount(targetAccountName);
			if (targetAccount == null)
			{
				message = "Friend request account data was not found.";
				return false;
			}

			if (!EnsureDisplayNameConfigured(targetAccount, out message))
			{
				return false;
			}

			DbFriendRequest request = FindPendingRequestById(targetAccount.Name, requestId);
			if (request == null)
			{
				message = "That friend request is no longer pending.";
				return false;
			}

			DbAccount requesterAccount = GetAccount(request.FromAccountName);
			if (requesterAccount == null)
			{
				message = "Friend request account data was not found.";
				return false;
			}

			if (accept)
			{
				AddFriendship(targetAccount, requesterAccount);
				request.AcceptedAt = DateTime.UtcNow;
				GameServer.Database.SaveObject(request);
				targetAccount.IncomingFriendRequests = null;
				targetAccount.OutgoingFriendRequests = null;
				requesterAccount.IncomingFriendRequests = null;
				requesterAccount.OutgoingFriendRequests = null;
				RejectReversePendingRequests(targetAccount.Name, requesterAccount.Name);
				TrackDirectActivity(targetAccount.Name, requesterAccount.Name, "friendship", $"You are now friends with {GetEffectiveDisplayName(requesterAccount)}.");
				TrackDirectActivity(requesterAccount.Name, targetAccount.Name, "friendship", $"You are now friends with {GetEffectiveDisplayName(targetAccount)}.");
				NotifyAccepted(targetAccount.Name, requesterAccount.Name);
				message = $"You are now friends with {GetEffectiveDisplayName(requesterAccount)}.";
				return true;
			}

			request.DeclinedAt = DateTime.UtcNow;
			GameServer.Database.SaveObject(request);
			targetAccount.IncomingFriendRequests = null;
			targetAccount.OutgoingFriendRequests = null;
			requesterAccount.IncomingFriendRequests = null;
			requesterAccount.OutgoingFriendRequests = null;
			NotifyDeclined(targetAccount.Name, requesterAccount.Name);
			message = $"Declined {GetEffectiveDisplayName(requesterAccount)}'s friend request.";
			return true;
		}

		public static bool TryRespondToFriendRequestByCharacter(GamePlayer player, string requesterIdentifier, bool accept, out string message)
		{
			message = string.Empty;
			if (player?.Client?.Account == null)
			{
				message = "You must be logged in to use friends.";
				return false;
			}

			DbFriendRequest request = FindPendingRequestForIdentifier(player.Client.Account.Name, requesterIdentifier);
			if (request == null)
			{
				message = "No pending friend request matched that name.";
				return false;
			}

			return TryRespondToFriendRequest(player.Client.Account.Name, request.ObjectId, accept, out message);
		}

		public static bool TryRemoveFriend(string accountName, string targetIdentifier, out string message)
		{
			message = string.Empty;
			DbAccount account = GetAccount(accountName);
			if (account == null)
			{
				message = "You must be logged in to use friends.";
				return false;
			}

			if (!EnsureDisplayNameConfigured(account, out message))
			{
				return false;
			}

			DbAccount targetAccount = ResolveAccountFromIdentifier(targetIdentifier);
			if (targetAccount == null)
			{
				message = "That character does not exist.";
				return false;
			}

			if (!AreFriends(account, targetAccount.Name))
			{
				message = $"You are not friends with {GetEffectiveDisplayName(targetAccount)}.";
				return false;
			}

			RemoveFriendship(account, targetAccount);
			PushAccountHomeUpdate(account.Name);
			PushAccountHomeUpdate(targetAccount.Name);
			message = $"Removed {GetEffectiveDisplayName(targetAccount)} from your friends.";
			return true;
		}

		public static bool TryRemoveFriend(GamePlayer player, string targetIdentifier, out string message)
		{
			message = string.Empty;
			if (player?.Client?.Account == null)
			{
				message = "You must be logged in to use friends.";
				return false;
			}

			DbAccount account = player.Client.Account;
			if (!EnsureDisplayNameConfigured(account, out message))
			{
				return false;
			}

			DbAccount targetAccount = ResolveAccountFromIdentifier(targetIdentifier);
			if (targetAccount == null)
			{
				message = "That character does not exist.";
				return false;
			}

			if (!AreFriends(account, targetAccount.Name))
			{
				message = $"You are not friends with {GetEffectiveDisplayName(targetAccount)}.";
				return false;
			}

			RemoveFriendship(account, targetAccount);
			message = $"Removed {GetEffectiveDisplayName(targetAccount)} from your friends.";
			return true;
		}

		public static void NotifyPendingRequests(GamePlayer player)
		{
			if (player?.Client?.Account == null)
			{
				return;
			}

			if (!HasDisplayName(player.Client.Account))
			{
				player.Out.SendMessage(
					"Set a display name with /friend displayname <name> before using /friend.",
					eChatType.CT_System,
					eChatLoc.CL_SystemWindow);
				return;
			}

			List<FriendRequestSummaryDto> pendingRequests = BuildPendingRequestSummaries(player.Client.Account.Name);
			if (pendingRequests.Count == 0)
			{
				return;
			}

			string requestNames = string.Join(", ", pendingRequests.Select(request => request.requesterCharacterName).Take(5));
			if (pendingRequests.Count > 5)
			{
				requestNames += ", ...";
			}

			player.Out.SendMessage(
				$"You have {pendingRequests.Count} pending friend request(s): {requestNames}. Use /friend accept <character> or /friend decline <character>.",
				eChatType.CT_System,
				eChatLoc.CL_SystemWindow);
		}

		public static void TrackGameEntered(GamePlayer player)
		{
			if (player?.Client?.Account == null)
			{
				return;
			}

			TrackActivityForFriends(
				player.Client.Account.Name,
				"online",
				IsPrivacyModeEnabled(player.Client.Account)
					? $"{GetEffectiveDisplayName(player.Client.Account)} is online."
					: $"{GetEffectiveDisplayName(player.Client.Account)} entered the game as {player.Name} in {GetLauncherZoneName(player.CurrentZone, "Unknown")}.",
				player);
		}

		public static void TrackLevelMilestones(GamePlayer player, int previousLevel)
		{
			if (player?.Client?.Account == null)
			{
				return;
			}

			int firstMilestone = ((previousLevel / 10) + 1) * 10;
			for (int milestoneLevel = firstMilestone; milestoneLevel <= player.Level; milestoneLevel += 10)
			{
				TrackActivityForFriends(
					player.Client.Account.Name,
					"level_milestone",
					IsPrivacyModeEnabled(player.Client.Account)
						? $"{GetEffectiveDisplayName(player.Client.Account)} reached level {milestoneLevel}."
						: $"{GetEffectiveDisplayName(player.Client.Account)} reached level {milestoneLevel} as {player.Name}.",
					player);
			}
		}

		public static void SendFriendOverview(GamePlayer player)
		{
			if (player?.Client?.Account == null)
			{
				return;
			}

			if (!HasDisplayName(player.Client.Account))
			{
				player.Out.SendMessage(
					"Set a display name with /friend displayname <name> before using /friend.",
					eChatType.CT_System,
					eChatLoc.CL_SystemWindow);
				return;
			}

			AccountHomeDto home = GetAccountHome(player.Client.Account.Name);
			if (home == null)
			{
				player.Out.SendMessage("Unable to load your friends.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			if (home.pendingFriendRequests.Count > 0)
			{
				player.Out.SendMessage($"Pending requests: {string.Join(", ", home.pendingFriendRequests.Select(request => request.requesterCharacterName))}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
			else
			{
				player.Out.SendMessage("Pending requests: none.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}

			if (home.friends.Count == 0)
			{
				player.Out.SendMessage("Friends: none.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			foreach (FriendSummaryDto friend in home.friends)
			{
				string summary = friend.isFavorite ? "[Favorite] " : string.Empty;
				summary += friend.isOnline
					? friend.privacyMode
						? "Online"
						: $"Online as {friend.characterName} in {friend.zoneName} ({friend.className})"
					: friend.cardSubtitle;
				player.Out.SendMessage($"{friend.displayName}: {summary}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private static FriendStatusDto BuildAccountStatus(DbAccount account)
		{
			return new FriendStatusDto
			{
				text = NormalizeStatusText(account?.FriendStatusText),
				updatedAt = account?.FriendStatusUpdatedAt ?? default(DateTime)
			};
		}

		private static List<FriendSummaryDto> BuildFriendSummaries(DbAccount account)
		{
			return GetFriendRows(account.Name)
				.Select(friendRow =>
				{
					DbAccount friendAccount = GetAccount(friendRow.FriendAccountName);
					if (friendAccount == null)
					{
						return null;
					}

					BTPlayer onlinePlayer = GetOnlinePlayerForAccount(friendAccount.Name);
					DbCoreCharacter latestCharacter = GetLatestCharacter(friendAccount);
					FriendStatusDto status = BuildAccountStatus(friendAccount);
					bool privacyMode = IsPrivacyModeEnabled(friendAccount);
					string zoneName = GetLauncherZoneName(onlinePlayer?.CurrentZone);
					string characterName = onlinePlayer?.Name ?? latestCharacter?.Name ?? string.Empty;
					string className = onlinePlayer?.CharacterClass?.Name ?? GetClassName(latestCharacter?.Class ?? 0);
					int classId = onlinePlayer?.CharacterClass?.ID ?? latestCharacter?.Class ?? 0;
					int level = onlinePlayer?.Level ?? latestCharacter?.Level ?? 0;

					if (privacyMode)
					{
						characterName = string.Empty;
						zoneName = string.Empty;
						className = string.Empty;
						classId = 0;
						level = 0;
					}

					return new FriendSummaryDto
					{
						friendId = friendRow.ObjectId,
						accountName = friendAccount.Name,
						displayName = GetEffectiveDisplayName(friendAccount),
						isFavorite = friendRow.IsFavorite,
						isOnline = onlinePlayer != null,
						privacyMode = privacyMode,
						characterName = characterName,
						zoneName = zoneName,
						className = className,
						classId = classId,
						level = level,
						status = status,
						cardSubtitle = privacyMode
							? onlinePlayer != null ? "Online" : "Offline"
							: onlinePlayer != null
							? $"{onlinePlayer.Name} · {onlinePlayer.CharacterClass?.Name} · {zoneName}"
							: latestCharacter != null
								? $"Last seen on {latestCharacter.Name} · {GetClassName(latestCharacter.Class)}"
								: "No recent character information."
					};
				})
				.Where(friend => friend != null)
				.OrderByDescending(friend => friend.isFavorite)
				.ThenByDescending(friend => friend.isOnline)
				.ThenBy(friend => friend.displayName, StringComparer.OrdinalIgnoreCase)
				.ToList();
		}

		private static List<FriendSummaryDto> BuildRecommendedFriendSummaries(DbAccount account)
		{
			if (account == null)
			{
				return new List<FriendSummaryDto>();
			}

			HashSet<string> existingFriends = GetFriendAccountNames(account)
				.Where(name => !string.IsNullOrWhiteSpace(name))
				.ToHashSet(StringComparer.OrdinalIgnoreCase);
			HashSet<string> pendingAccounts = GetPendingRecommendationExclusions(account.Name);

			return LoadRecommendedFriendAccountNames(account.Name)
				.Where(candidateAccountName =>
					!string.IsNullOrWhiteSpace(candidateAccountName)
					&& !string.Equals(candidateAccountName, account.Name, StringComparison.OrdinalIgnoreCase)
					&& !existingFriends.Contains(candidateAccountName)
					&& !pendingAccounts.Contains(candidateAccountName))
				.Select(BuildRecommendedFriendSummary)
				.Where(friend => friend != null)
				.Take(MaxRecommendedFriends)
				.OrderByDescending(friend => friend.isOnline)
				.ThenBy(friend => friend.displayName, StringComparer.OrdinalIgnoreCase)
				.ToList();
		}

		private static List<FriendRequestSummaryDto> BuildPendingRequestSummaries(string accountName)
		{
			return GetPendingRequestsForAccount(accountName)
				.GroupBy(request => request.FromAccountName, StringComparer.OrdinalIgnoreCase)
				.Select(group => group.OrderByDescending(request => request.CreatedAt).First())
				.Select(request =>
				{
					DbAccount requesterAccount = GetAccount(request.FromAccountName);
					return new FriendRequestSummaryDto
					{
						requestId = request.ObjectId,
						requesterAccountName = request.FromAccountName,
						requesterDisplayName = GetEffectiveDisplayName(requesterAccount),
						requesterCharacterName = request.RequestCharacterName,
						createdAt = request.CreatedAt
					};
				})
				.OrderByDescending(request => request.createdAt)
				.ToList();
		}

		private static List<FriendActivityDto> BuildActivityFeed(string accountName)
		{
			DbAccount account = GetAccount(accountName);
			if (account == null)
			{
				return new List<FriendActivityDto>();
			}

			return LoadFriendActivities(account.Name)
				.Where(activity => activity != null)
				.OrderByDescending(activity => activity.createdAt)
				.Take(MaxFriendActivityItems)
				.ToList();
		}

		private static List<DbFriendRequest> GetPendingRequestsForAccount(string accountName)
		{
			DbAccount account = GetAccount(accountName);
			if (account == null)
			{
				return new List<DbFriendRequest>();
			}

			return account.IncomingFriendRequests?.Where(r => r != null && r.IsPending).ToList() ?? new List<DbFriendRequest>();
		}

		private static DbFriendRequest FindPendingRequest(string fromAccountName, string toAccountName)
		{
			DbAccount fromAccount = GetAccount(fromAccountName);
			if (fromAccount == null)
			{
				return null;
			}

			return fromAccount.OutgoingFriendRequests?.Where(r => r != null && r.IsPending && NormalizeAccountName(r.ToAccountName) == NormalizeAccountName(toAccountName)).OrderByDescending(r => r.CreatedAt).FirstOrDefault();
		}

		private static DbFriendRequest FindPendingRequestById(string targetAccountName, string requestId)
		{
			if (string.IsNullOrWhiteSpace(requestId))
			{
				return null;
			}

			return GetPendingRequestsForAccount(targetAccountName)
				.FirstOrDefault(request => string.Equals(request.ObjectId, requestId, StringComparison.Ordinal));
		}

		private static DbFriendRequest FindPendingRequestForIdentifier(string targetAccountName, string requesterIdentifier)
		{
			string normalizedIdentifier = NormalizeCharacterName(requesterIdentifier);
			if (string.IsNullOrEmpty(normalizedIdentifier))
			{
				return null;
			}

			List<DbFriendRequest> pendingRequests = GetPendingRequestsForAccount(targetAccountName);
			DbFriendRequest byCharacter = pendingRequests.FirstOrDefault(request => string.Equals(request.RequestCharacterName, normalizedIdentifier, StringComparison.OrdinalIgnoreCase));
			if (byCharacter != null)
			{
				return byCharacter;
			}

			DbAccount resolvedAccount = ResolveAccountFromIdentifier(normalizedIdentifier);
			if (resolvedAccount != null)
			{
				return pendingRequests.FirstOrDefault(request => string.Equals(request.FromAccountName, resolvedAccount.Name, StringComparison.OrdinalIgnoreCase));
			}

			return pendingRequests.FirstOrDefault(request =>
			{
				DbAccount requesterAccount = GetAccount(request.FromAccountName);
				return string.Equals(GetEffectiveDisplayName(requesterAccount), normalizedIdentifier, StringComparison.OrdinalIgnoreCase);
			});
		}

		private static void AddFriendship(DbAccount leftAccount, DbAccount rightAccount)
		{
			EnsureFriendRow(leftAccount.Name, rightAccount.Name);
			EnsureFriendRow(rightAccount.Name, leftAccount.Name);
		}

		private static void RemoveFriendship(DbAccount leftAccount, DbAccount rightAccount)
		{
			DeleteFriendRow(leftAccount.Name, rightAccount.Name);
			DeleteFriendRow(rightAccount.Name, leftAccount.Name);
		}

		private static void EnsureFriendRow(string accountName, string friendAccountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			string normalizedFriendAccountName = NormalizeAccountName(friendAccountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName)
				|| string.IsNullOrWhiteSpace(normalizedFriendAccountName)
				|| string.Equals(normalizedAccountName, normalizedFriendAccountName, StringComparison.OrdinalIgnoreCase))
			{
				return;
			}

			if (FindFriendRow(normalizedAccountName, normalizedFriendAccountName) != null)
			{
				return;
			}

			DbFriend friendRow = new DbFriend
			{
				AccountName = normalizedAccountName,
				FriendAccountName = normalizedFriendAccountName,
				CreatedAt = DateTime.UtcNow,
				IsFavorite = false
			};

			GameServer.Database.AddObject(friendRow);
			DbAccount account = GetAccount(normalizedAccountName);
			if (account != null)
			{
				account.Friends = (account.Friends ?? new DbFriend[0]).Append(friendRow).ToArray();
			}
		}

		private static IEnumerable<string> GetFriendAccountNames(DbAccount account)
		{
			return GetFriendRows(account?.Name).Select(friend => NormalizeAccountName(friend.FriendAccountName));
		}

		private static List<DbAccount> GetFriendAccounts(string accountName)
		{
			DbAccount account = GetAccount(accountName);
			if (account == null)
			{
				return new List<DbAccount>();
			}

			return account.Friends?
				.Where(f => f != null)
				.Select(f => GetAccount(f.FriendAccountName))
				.Where(a => a != null)
				.ToList() ?? new List<DbAccount>();
		}

		private static List<DbFriend> GetFriendRows(string accountName)
		{
			DbAccount account = GetAccount(accountName);
			if (account == null)
			{
				return new List<DbFriend>();
			}

			return account.Friends?.ToList() ?? new List<DbFriend>();
		}

		private static bool AreFriends(DbAccount account, string otherAccountName)
		{
			return account != null && account.Friends?.Any(f => f != null && NormalizeAccountName(f.FriendAccountName) == NormalizeAccountName(otherAccountName)) == true;
		}

		private static HashSet<string> GetPendingRecommendationExclusions(string accountName)
		{
			HashSet<string> exclusions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			foreach (DbFriendRequest request in LoadIncomingPendingRequests(accountName))
			{
				if (!string.IsNullOrWhiteSpace(request?.FromAccountName))
				{
					exclusions.Add(NormalizeAccountName(request.FromAccountName));
				}
			}

			foreach (DbFriendRequest request in LoadOutgoingPendingRequests(accountName))
			{
				if (!string.IsNullOrWhiteSpace(request?.ToAccountName))
				{
					exclusions.Add(NormalizeAccountName(request.ToAccountName));
				}
			}

			return exclusions;
		}

		private static DbCoreCharacter FindCharacterByName(string characterName)
		{
			return GameServer.Database.SelectObject<DbCoreCharacter>(DB.Column("Name").IsEqualTo(characterName));
		}

		private static DbFriend FindFriendRow(string accountName, string friendAccountName)
		{
			DbAccount account = GetAccount(accountName);
			if (account == null)
			{
				return null;
			}

			return account.Friends?.FirstOrDefault(f => f != null && NormalizeAccountName(f.FriendAccountName) == NormalizeAccountName(friendAccountName));
		}

		private static DbFriend FindFriendRowById(string accountName, string friendId)
		{
			if (string.IsNullOrWhiteSpace(friendId))
			{
				return null;
			}

			DbAccount account = GetAccount(accountName);
			if (account == null)
			{
				return null;
			}

			return account.Friends?.FirstOrDefault(friend => friend != null && string.Equals(friend.ObjectId, friendId, StringComparison.Ordinal));
		}

		private static void DeleteFriendRow(string accountName, string friendAccountName)
		{
			DbFriend existingFriend = FindFriendRow(accountName, friendAccountName);
			if (existingFriend != null)
			{
				GameServer.Database.DeleteObject(existingFriend);
				DbAccount account = GetAccount(accountName);
				if (account != null)
				{
					account.Friends = account.Friends?.Where(f => !NormalizeAccountName(f.FriendAccountName).Equals(NormalizeAccountName(friendAccountName))).ToArray();
				}
			}
		}

		private static DbAccount ResolveAccountFromIdentifier(string identifier)
		{
			string normalizedIdentifier = NormalizeCharacterName(identifier);
			if (string.IsNullOrEmpty(normalizedIdentifier))
			{
				return null;
			}

			DbCoreCharacter character = FindCharacterByName(normalizedIdentifier);
			if (character != null)
			{
				return GetAccount(character.AccountName);
			}

			return GetAccount(normalizedIdentifier);
		}

		private static DbCoreCharacter GetLatestCharacter(DbAccount account)
		{
			IEnumerable<DbCoreCharacter> characters = account?.Characters?.Where(character => character != null);
			if (characters == null || !characters.Any())
			{
				characters = GameServer.Database.SelectObjects<DbCoreCharacter>(DB.Column("AccountName").IsEqualTo(account.Name));
			}

			return characters?
				.OrderByDescending(character => character.LastPlayed)
				.ThenByDescending(character => character.Level)
				.FirstOrDefault();
		}

		private static BTPlayer GetOnlinePlayerForAccount(string accountName)
		{
			return ClientService.Instance
				.GetPlayers()
				.OfType<BTPlayer>()
				.FirstOrDefault(player => player?.Client?.Account != null && string.Equals(player.Client.Account.Name, accountName, StringComparison.OrdinalIgnoreCase));
		}

		private static string GetClassName(int classId)
		{
			return ScriptMgr.FindCharacterClass(classId)?.Name ?? "Unknown";
		}

		private static void RejectReversePendingRequests(string leftAccountName, string rightAccountName)
		{
			DbFriendRequest reverseRequest = FindPendingRequest(leftAccountName, rightAccountName);
			if (reverseRequest == null)
			{
				return;
			}

			reverseRequest.DeclinedAt = DateTime.UtcNow;
			GameServer.Database.SaveObject(reverseRequest);
			DbAccount leftAccount = GetAccount(leftAccountName);
			if (leftAccount != null)
			{
				leftAccount.IncomingFriendRequests = null;
				leftAccount.OutgoingFriendRequests = null;
			}
			DbAccount rightAccount = GetAccount(rightAccountName);
			if (rightAccount != null)
			{
				rightAccount.IncomingFriendRequests = null;
				rightAccount.OutgoingFriendRequests = null;
			}
		}

		private static void PushAccountHomeUpdate(string accountName)
		{
			BlackthornWebSocket.PushAccountHomeUpdate(accountName);
		}

		private static void NotifyIncomingRequest(string targetAccountName, string requesterCharacterName, string requesterDisplayName)
		{
			PushAccountHomeUpdate(targetAccountName);

			BTPlayer targetPlayer = GetOnlinePlayerForAccount(targetAccountName);
			if (targetPlayer == null)
			{
				return;
			}

			targetPlayer.Out.SendMessage(
				$"{requesterCharacterName} sent you a friend request from {requesterCharacterName}. Use /friend accept {requesterCharacterName} or /friend decline {requesterCharacterName}.",
				eChatType.CT_System,
				eChatLoc.CL_SystemWindow);
		}

		private static void NotifyAccepted(string targetAccountName, string requesterAccountName)
		{
			PushAccountHomeUpdate(targetAccountName);
			PushAccountHomeUpdate(requesterAccountName);

			DbAccount targetAccount = GetAccount(targetAccountName);
			DbAccount requesterAccount = GetAccount(requesterAccountName);

			BTPlayer targetPlayer = GetOnlinePlayerForAccount(targetAccountName);
			if (targetPlayer != null)
			{
				targetPlayer.Out.SendMessage($"You are now friends with {GetEffectiveDisplayName(requesterAccount)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}

			BTPlayer requesterPlayer = GetOnlinePlayerForAccount(requesterAccountName);
			if (requesterPlayer != null)
			{
				requesterPlayer.Out.SendMessage($"{GetEffectiveDisplayName(targetAccount)} accepted your friend request.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private static void NotifyDeclined(string targetAccountName, string requesterAccountName)
		{
			PushAccountHomeUpdate(requesterAccountName);

			DbAccount targetAccount = GetAccount(targetAccountName);
			BTPlayer requesterPlayer = GetOnlinePlayerForAccount(requesterAccountName);
			if (requesterPlayer != null)
			{
				requesterPlayer.Out.SendMessage($"{GetEffectiveDisplayName(targetAccount)} declined your friend request.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private static void TrackActivityForFriends(string actorAccountName, string eventType, string message, GamePlayer actorPlayer)
		{
			DbAccount actorAccount = GetAccount(actorAccountName);
			if (actorAccount == null)
			{
				return;
			}

			string characterName = actorPlayer?.Name ?? GetLatestCharacter(actorAccount)?.Name ?? string.Empty;
			string zoneName = GetLauncherZoneName(actorPlayer?.CurrentZone);
			string className = actorPlayer?.CharacterClass?.Name ?? string.Empty;
			if (IsPrivacyModeEnabled(actorAccount))
			{
				characterName = string.Empty;
				zoneName = string.Empty;
				className = string.Empty;
			}

			foreach (DbFriend friend in GetFriendRows(actorAccount.Name))
			{
				AppendFriendActivity(
					friend.FriendAccountName,
					actorAccount.Name,
					eventType,
					message,
					characterName,
					zoneName,
					className,
					DateTime.UtcNow);
			}
		}

		private static string GetLauncherZoneName(Zone zone, string fallback = "")
		{
			if (zone == null)
			{
				return fallback;
			}

			return zone.IsRvR ? "Frontiers" : zone.Description;
		}

		private static void TrackDirectActivity(string accountName, string friendAccountName, string eventType, string message)
		{
			AppendFriendActivity(
				accountName,
				friendAccountName,
				eventType,
				message,
				string.Empty,
				string.Empty,
				string.Empty,
				DateTime.UtcNow);
		}

		private static void AppendFriendActivity(string accountName, string friendAccountName, string eventType, string message, string characterName, string zoneName, string className, DateTime createdAt)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			string normalizedFriendAccountName = NormalizeAccountName(friendAccountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName) || string.IsNullOrWhiteSpace(normalizedFriendAccountName))
			{
				return;
			}

			FriendActivityCacheEntry activity = new FriendActivityCacheEntry
			{
				friendAccountName = normalizedFriendAccountName,
				eventType = eventType,
				message = message,
				characterName = characterName,
				zoneName = zoneName,
				className = className,
				createdAt = createdAt
			};

			string json = JsonConvert.SerializeObject(activity);
			RedisManager.AddToList(GetFriendActivityRedisKey(normalizedAccountName), json, MaxFriendActivityItems);
		}

		private static List<FriendActivityDto> LoadFriendActivities(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return new List<FriendActivityDto>();
			}

			return RedisManager.GetList(GetFriendActivityRedisKey(normalizedAccountName))
				.Select(TryDeserializeFriendActivity)
				.Where(activity => activity != null)
				.ToList();
		}

		private static FriendActivityDto TryDeserializeFriendActivity(string json)
		{
			if (string.IsNullOrWhiteSpace(json))
			{
				return null;
			}

			try
			{
				FriendActivityCacheEntry activity = JsonConvert.DeserializeObject<FriendActivityCacheEntry>(json);
				if (activity == null)
				{
					return null;
				}

				DbAccount friendAccount = GetAccount(activity.friendAccountName);
				bool privacyMode = IsPrivacyModeEnabled(friendAccount);
				return new FriendActivityDto
				{
					friendDisplayName = GetEffectiveDisplayName(friendAccount),
					eventType = activity.eventType,
					message = privacyMode && activity.eventType == "online"
						? $"{GetEffectiveDisplayName(friendAccount)} is online."
						: activity.message,
					privacyMode = privacyMode,
					characterName = privacyMode ? string.Empty : activity.characterName,
					zoneName = privacyMode ? string.Empty : activity.zoneName,
					className = privacyMode ? string.Empty : activity.className,
					createdAt = activity.createdAt
				};
			}
			catch (JsonException)
			{
				return null;
			}
		}

		private static string GetFriendActivityRedisKey(string accountName)
		{
			return $"{NormalizeAccountName(accountName)}_friend_activity";
		}

		private static string GetRecommendedFriendRedisKey(string accountName)
		{
			return $"{NormalizeAccountName(accountName)}_recommended_friends";
		}

		private static List<string> LoadRecommendedFriendAccountNames(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return new List<string>();
			}

			return RedisManager.GetList(GetRecommendedFriendRedisKey(normalizedAccountName))
				.Select(NormalizeAccountName)
				.Where(name => !string.IsNullOrWhiteSpace(name))
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.Take(MaxRecommendedFriends)
				.ToList();
		}

		private static FriendSummaryDto BuildRecommendedFriendSummary(string accountName)
		{
			DbAccount recommendedAccount = GetAccount(accountName);
			if (recommendedAccount == null)
			{
				return null;
			}

			BTPlayer onlinePlayer = GetOnlinePlayerForAccount(recommendedAccount.Name);
			DbCoreCharacter latestCharacter = GetLatestCharacter(recommendedAccount);
			FriendStatusDto status = BuildAccountStatus(recommendedAccount);
			bool privacyMode = IsPrivacyModeEnabled(recommendedAccount);
			string zoneName = GetLauncherZoneName(onlinePlayer?.CurrentZone);
			string characterName = onlinePlayer?.Name ?? latestCharacter?.Name ?? string.Empty;
			string className = onlinePlayer?.CharacterClass?.Name ?? GetClassName(latestCharacter?.Class ?? 0);
			int classId = onlinePlayer?.CharacterClass?.ID ?? latestCharacter?.Class ?? 0;
			int level = onlinePlayer?.Level ?? latestCharacter?.Level ?? 0;

			if (privacyMode)
			{
				characterName = string.Empty;
				zoneName = string.Empty;
				className = string.Empty;
				classId = 0;
				level = 0;
			}

			return new FriendSummaryDto
			{
				friendId = null,
				accountName = recommendedAccount.Name,
				displayName = GetEffectiveDisplayName(recommendedAccount),
				isFavorite = false,
				isOnline = onlinePlayer != null,
				privacyMode = privacyMode,
				characterName = characterName,
				zoneName = zoneName,
				className = className,
				classId = classId,
				level = level,
				status = status,
				cardSubtitle = privacyMode
					? onlinePlayer != null ? "Grouped recently · Online" : "Grouped recently"
					: onlinePlayer != null
						? $"Grouped recently · {onlinePlayer.Name} · {zoneName}"
						: latestCharacter != null
							? $"Grouped recently · {latestCharacter.Name} · {GetClassName(latestCharacter.Class)}"
							: "Grouped recently"
			};
		}

		private static IList<DbFriendRequest> LoadIncomingPendingRequests(string accountName)
		{
			return GameServer.Database
				.SelectObjects<DbFriendRequest>(DB.Column("ToAccountName").IsEqualTo(NormalizeAccountName(accountName)))
				.Where(request => request != null && request.IsPending)
				.ToList();
		}

		private static IList<DbFriendRequest> LoadOutgoingPendingRequests(string accountName)
		{
			return GameServer.Database
				.SelectObjects<DbFriendRequest>(DB.Column("FromAccountName").IsEqualTo(NormalizeAccountName(accountName)))
				.Where(request => request != null && request.IsPending)
				.ToList();
		}

		private static IList<DbFriend> LoadFriendRows(string accountName)
		{
			return GameServer.Database
				.SelectObjects<DbFriend>(DB.Column("AccountName").IsEqualTo(NormalizeAccountName(accountName)))
				.Where(friend => friend != null)
				.ToList();
		}

		private static DbAccount GetAccount(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			return string.IsNullOrWhiteSpace(normalizedAccountName)
				? null
				: GameServer.Database.FindObjectByKey<DbAccount>(normalizedAccountName);
		}

		private static string NormalizeAccountName(string accountName)
		{
			return string.IsNullOrWhiteSpace(accountName) ? string.Empty : accountName.Trim().ToLowerInvariant();
		}

		private static string NormalizeCharacterName(string characterName)
		{
			return string.IsNullOrWhiteSpace(characterName) ? string.Empty : characterName.Trim();
		}

		private static string NormalizeDisplayName(string displayName)
		{
			return string.IsNullOrWhiteSpace(displayName) ? string.Empty : Regex.Replace(displayName.Trim(), "\\s+", " ");
		}

		private static string NormalizeStatusText(string statusText)
		{
			return string.IsNullOrWhiteSpace(statusText) ? string.Empty : Regex.Replace(statusText.Trim(), "\\s+", " ");
		}

		private static bool IsValidDisplayName(string displayName, out string error)
		{
			error = string.Empty;
			if (string.IsNullOrWhiteSpace(displayName))
			{
				error = "Display name is required.";
				return false;
			}

			if (!DisplayNameRegex.IsMatch(displayName))
			{
				error = "Display name must be 3-20 characters and use letters, numbers, spaces, hyphens, or underscores.";
				return false;
			}

			return true;
		}

		private static bool IsValidStatus(string statusText, out string error)
		{
			error = string.Empty;
			if (!StatusTextRegex.IsMatch(statusText ?? string.Empty))
			{
				error = "Status text must be 80 characters or less and use standard punctuation.";
				return false;
			}

			return true;
		}

		private static string GetDisplayName(DbAccount account)
		{
			return account?.DisplayName?.Trim() ?? string.Empty;
		}

		private static bool HasDisplayName(DbAccount account)
		{
			return !string.IsNullOrWhiteSpace(GetDisplayName(account));
		}

		private static bool IsPrivacyModeEnabled(DbAccount account)
		{
			return account?.FriendPrivacyMode == true;
		}

		private static bool EnsureDisplayNameConfigured(DbAccount account, out string error)
		{
			error = string.Empty;
			if (account == null)
			{
				error = "Account not found.";
				return false;
			}

			if (HasDisplayName(account))
			{
				return true;
			}

			error = "Set a display name first with /friend displayname <name> before using /friend.";
			return false;
		}

		private static string GetEffectiveDisplayName(DbAccount account)
		{
			if (account == null)
			{
				return "Unknown player";
			}

			string displayName = GetDisplayName(account);
			if (!string.IsNullOrWhiteSpace(displayName))
			{
				return displayName;
			}

			string latestCharacterName = GetLatestCharacter(account)?.Name;
			return string.IsNullOrWhiteSpace(latestCharacterName) ? "Unknown player" : latestCharacterName;
		}

		/// <summary>
		/// Pushes a Type 18 AccountHomeUpdate to every friend that has an open WebSocket.
		/// Friendship rows are always written in both directions (A→B and B→A) by AddFriendship,
		/// so account.Friends already contains the complete symmetric set — no reverse lookup needed.
		/// Cost: O(friend_count), typically well under 100 entries. Zero DB calls.
		/// </summary>
		public static void NotifyFriendsOfPresenceChange(string accountName)
		{
			if (string.IsNullOrWhiteSpace(accountName))
				return;

			foreach (DbFriend row in GetFriendRows(accountName))
				BlackthornWebSocket.PushAccountHomeUpdate(row.FriendAccountName);

			// Refresh the changing player's own launcher view.
			BlackthornWebSocket.PushAccountHomeUpdate(accountName);
		}
	}

	internal sealed class AccountHomeDto
	{
		public string accountName { get; set; }
		public string displayName { get; set; }
		public bool requiresDisplayName { get; set; }
		public bool privacyMode { get; set; }
		public int characterPage { get; set; } = 1;
		public FriendStatusDto status { get; set; }
		public List<FriendSummaryDto> friends { get; set; } = new List<FriendSummaryDto>();
		public List<FriendSummaryDto> recommendedFriends { get; set; } = new List<FriendSummaryDto>();
		public List<FriendRequestSummaryDto> pendingFriendRequests { get; set; } = new List<FriendRequestSummaryDto>();
		public List<FriendActivityDto> activityFeed { get; set; } = new List<FriendActivityDto>();
	}

	internal sealed class FriendSummaryDto
	{
		public string friendId { get; set; }
		public string accountName { get; set; }
		public string displayName { get; set; }
		public bool isFavorite { get; set; }
		public bool isOnline { get; set; }
		public bool privacyMode { get; set; }
		public string characterName { get; set; }
		public string zoneName { get; set; }
		public string className { get; set; }
		public int classId { get; set; }
		public int level { get; set; }
		public string cardSubtitle { get; set; }
		public FriendStatusDto status { get; set; }
	}

	internal sealed class FriendStatusDto
	{
		public string text { get; set; }
		public DateTime updatedAt { get; set; }
	}

	internal sealed class FriendRequestSummaryDto
	{
		public string requestId { get; set; }
		public string requesterAccountName { get; set; }
		public string requesterDisplayName { get; set; }
		public string requesterCharacterName { get; set; }
		public DateTime createdAt { get; set; }
	}

	internal sealed class FriendActivityDto
	{
		public string friendDisplayName { get; set; }
		public string eventType { get; set; }
		public string message { get; set; }
		public bool privacyMode { get; set; }
		public string characterName { get; set; }
		public string zoneName { get; set; }
		public string className { get; set; }
		public DateTime createdAt { get; set; }
	}

	internal sealed class FriendActivityCacheEntry
	{
		public string friendAccountName { get; set; }
		public string eventType { get; set; }
		public string message { get; set; }
		public string characterName { get; set; }
		public string zoneName { get; set; }
		public string className { get; set; }
		public DateTime createdAt { get; set; }
	}

	internal sealed class FriendOperationResult
	{
		public bool Success { get; private set; }
		public string Message { get; private set; }

		public static FriendOperationResult Ok(string message)
		{
			return new FriendOperationResult { Success = true, Message = message };
		}

		public static FriendOperationResult Fail(string message)
		{
			return new FriendOperationResult { Success = false, Message = message };
		}
	}
}
