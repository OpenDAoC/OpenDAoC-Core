using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.RegularExpressions;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.Services;
using DOL.GS.PacketHandler;
using DOL.Timing;
using Newtonsoft.Json;

namespace DOL.GS
{
	internal static class AccountFriendService
	{
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
		private const int MaxFriendActivityItems = 20;
		private const int MaxRecommendedFriends = 10;
		private const int AccountHomeCacheSeconds = 600;
		private static readonly Regex DisplayNameRegex = new Regex("^[A-Za-z0-9 _-]{3,20}$", RegexOptions.Compiled);
		private static readonly Regex StatusTextRegex = new Regex("^[A-Za-z0-9 .,!?'-]{0,80}$", RegexOptions.Compiled);
		[ThreadStatic]
		private static Dictionary<string, DbAccount> _accountLookupScope;
		[ThreadStatic]
		private static int _accountLookupScopeDepth;

		private static IDisposable BeginAccountLookupScope()
		{
			if (_accountLookupScopeDepth++ == 0)
			{
				_accountLookupScope = new Dictionary<string, DbAccount>(StringComparer.OrdinalIgnoreCase);
			}

			return new AccountLookupScope();
		}

		private sealed class AccountLookupScope : IDisposable
		{
			private bool _disposed;

			public void Dispose()
			{
				if (_disposed)
				{
					return;
				}

				_disposed = true;
				if (--_accountLookupScopeDepth <= 0)
				{
					_accountLookupScopeDepth = 0;
					_accountLookupScope = null;
				}
			}
		}

		public static AccountHomeDto GetAccountHome(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return null;
			}

			AccountHomeDto home = BTCache.GetOrUpdate(
				GetAccountHomeCacheKey(normalizedAccountName),
				() => BuildAccountHome(normalizedAccountName),
				AccountHomeCacheSeconds);

			RefreshRecoveryStatus(normalizedAccountName, home);
			return home;
		}

		private static void RefreshRecoveryStatus(string normalizedAccountName, AccountHomeDto home)
		{
			if (home == null)
			{
				return;
			}

			var recoveryStatus = AccountRecoveryService.GetRecoveryStatus(normalizedAccountName);
			home.requiresEmailVerification = recoveryStatus.RequiresEmailVerification;
			home.maskedEmail = recoveryStatus.MaskedEmail;
		}

		private static AccountHomeDto BuildAccountHome(string normalizedAccountName)
		{
			long totalStart = MonotonicTime.NowMs;

			long redisStart = MonotonicTime.NowMs;
			List<string> recommendedAccountNames = LoadRecommendedFriendAccountNames(normalizedAccountName);
			List<FriendActivityCacheEntry> activityEntries = LoadFriendActivityEntries(normalizedAccountName);
			long redisMs = MonotonicTime.NowMs - redisStart;

			AccountHomeSqlData homeData = LoadAccountHomeSqlData(normalizedAccountName, recommendedAccountNames, activityEntries);
			if (homeData?.Account == null)
			{
				Console.WriteLine("AccountFriendService.GetAccountHome: account={0}, found=false, redisMs={1}, totalMs={2}",
					normalizedAccountName,
					redisMs,
					MonotonicTime.NowMs - totalStart);
				return null;
			}

			homeData.Account.SourceAccount = GetAccount(normalizedAccountName);
			if (homeData.Account.SourceAccount == null)
			{
				return null;
			}

			long shapeStart = MonotonicTime.NowMs;
			Dictionary<string, BTPlayer> onlinePlayersByAccount = GetOnlinePlayersByAccount();
			HashSet<string> existingFriends = homeData.Friends.Select(friend => friend.AccountName).ToHashSet(StringComparer.OrdinalIgnoreCase);
			HashSet<string> pendingAccounts = homeData.PendingRecommendationExclusions;
			string displayName = NormalizeDisplayName(homeData.Account.DisplayName);

			AccountHomeDto home = new AccountHomeDto
			{
				accountName = homeData.Account.AccountName,
				displayName = displayName,
				requiresDisplayName = string.IsNullOrWhiteSpace(displayName),
				requiresEmailVerification = AccountRecoveryService.RequiresVerifiedEmail(homeData.Account.SourceAccount),
				maskedEmail = AccountRecoveryService.GetMaskedPendingOrVerifiedEmail(homeData.Account.SourceAccount),
				privacyMode = homeData.Account.PrivacyMode,
				characterPage = homeData.Account.CharacterPage,
				status = new FriendStatusDto
				{
					text = NormalizeStatusText(homeData.Account.StatusText),
					updatedAt = homeData.Account.StatusUpdatedAt
				},
				friends = BuildFriendSummaries(homeData.Friends, onlinePlayersByAccount),
				recommendedFriends = BuildRecommendedFriendSummaries(homeData.RecommendedAccounts, existingFriends, pendingAccounts, normalizedAccountName, onlinePlayersByAccount),
				pendingFriendRequests = BuildPendingRequestSummaries(homeData.PendingRequests),
				activityFeed = BuildActivityFeed(activityEntries, homeData.ActivityAccountsByName)
			};

			long shapeMs = MonotonicTime.NowMs - shapeStart;
			Console.WriteLine(
				"AccountFriendService.GetAccountHome: account={0}, found=true, friends={1}, recommendedInput={2}, recommended={3}, pending={4}, activityInput={5}, activity={6}, redisMs={7}, dbMs={8}, shapeMs={9}, totalMs={10}",
				normalizedAccountName,
				home.friends.Count,
				recommendedAccountNames.Count,
				home.recommendedFriends.Count,
				home.pendingFriendRequests.Count,
				activityEntries.Count,
				home.activityFeed.Count,
				redisMs,
				homeData.QueryMs,
				shapeMs,
				MonotonicTime.NowMs - totalStart);

			return home;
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

			if (IsDisplayNameTaken(account, normalizedDisplayName))
			{
				error = "That display name is already taken.";
				return false;
			}

			account.DisplayName = normalizedDisplayName;
			GameServer.Database.SaveObject(account);
			InvalidateAccountHomeForAccountAndFriends(account.Name);
			return true;
		}

		public static bool TrySetStatus(string accountName, string requestedStatusText, out string error)
		{
			using (BeginAccountLookupScope())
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

			TrackActivityForFriends(
				account.Name,
				"status",
				string.IsNullOrWhiteSpace(normalizedStatusText)
					? $"{GetEffectiveDisplayName(account)} cleared their status."
					: $"{GetEffectiveDisplayName(account)} updated their status: {normalizedStatusText}",
				GetOnlinePlayerForAccount(account.Name));

			foreach (DbFriend friend in account.Friends ?? Array.Empty<DbFriend>())
			{
				PushAccountHomeUpdate(friend.FriendAccountName);
			}
			PushAccountHomeUpdate(account.Name);

			return true;
			}
		}

		public static bool TrySetPrivacyMode(string accountName, bool privacyMode, out string error)
		{
			using (BeginAccountLookupScope())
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
		}

		public static bool TrySetFavorite(string accountName, string friendId, bool isFavorite, out string error)
		{
			using (BeginAccountLookupScope())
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
			InvalidateAccountHome(account.Name);
			return true;
			}
		}

		public static FriendOperationResult SendFriendRequest(GamePlayer requester, string targetCharacterName)
		{
			using (BeginAccountLookupScope())
			{
			if (requester?.Client?.Account == null)
			{
				return FriendOperationResult.Fail("You must be logged in to use friends.");
			}

			return SendFriendRequestInternal(requester.Client.Account, requester.Name, targetCharacterName);
			}
		}

		public static FriendOperationResult SendFriendRequest(string requesterAccountName, string targetIdentifier)
		{
			using (BeginAccountLookupScope())
			{
			DbAccount requesterAccount = GetAccount(requesterAccountName);
			if (requesterAccount == null)
			{
				return FriendOperationResult.Fail("You must be logged in to use friends.");
			}

			string requesterCharacterName = GetLatestCharacter(requesterAccount)?.Name ?? GetEffectiveDisplayName(requesterAccount);
			return SendFriendRequestInternal(requesterAccount, requesterCharacterName, targetIdentifier);
			}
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
			InvalidateAccountHome(fromAccount.Name);

			NotifyIncomingRequest(toAccount.Name, requesterCharacterName, GetEffectiveDisplayName(fromAccount));

			string targetLabel =  string.Empty;
			return FriendOperationResult.Ok($"Friend request sent to {GetEffectiveDisplayName(toAccount)}{targetLabel}.");
		}

		public static bool TryRespondToFriendRequest(string targetAccountName, string requestId, bool accept, out string message)
		{
			using (BeginAccountLookupScope())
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
			InvalidateAccountHome(targetAccount.Name);
			NotifyDeclined(targetAccount.Name, requesterAccount.Name);
			message = $"Declined {GetEffectiveDisplayName(requesterAccount)}'s friend request.";
			return true;
			}
		}

		public static bool TryRespondToFriendRequestByCharacter(GamePlayer player, string requesterIdentifier, bool accept, out string message)
		{
			using (BeginAccountLookupScope())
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
		}

		public static bool TryRemoveFriend(string accountName, string targetIdentifier, out string message)
		{
			using (BeginAccountLookupScope())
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
		}

		public static bool TryRemoveFriend(GamePlayer player, string targetIdentifier, out string message)
		{
			using (BeginAccountLookupScope())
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
			PushAccountHomeUpdate(account.Name);
			PushAccountHomeUpdate(targetAccount.Name);
			message = $"Removed {GetEffectiveDisplayName(targetAccount)} from your friends.";
			return true;
			}
		}

		public static void NotifyPendingRequests(GamePlayer player)
		{
			using (BeginAccountLookupScope())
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
		}

		public static void TrackGameEntered(GamePlayer player)
		{
			using (BeginAccountLookupScope())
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
		}

		public static void TrackLevelMilestones(GamePlayer player, int previousLevel)
		{
			using (BeginAccountLookupScope())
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

		
		private static List<FriendSummaryDto> BuildFriendSummaries(List<AccountFriendSqlRow> friends, Dictionary<string, BTPlayer> onlinePlayersByAccount)
		{
			return friends
				.Select(friend =>
				{
					onlinePlayersByAccount.TryGetValue(friend.AccountName, out BTPlayer onlinePlayer);
					return BuildFriendSummary(friend, friend.FriendId, friend.IsFavorite, onlinePlayer, string.Empty);
				})
				.Where(friend => friend != null)
				.OrderByDescending(friend => friend.isFavorite)
				.ThenByDescending(friend => friend.isOnline)
				.ThenBy(friend => friend.displayName, StringComparer.OrdinalIgnoreCase)
				.ToList();
		}

		private static FriendSummaryDto BuildFriendSummary(AccountProfileSqlRow account, string friendId, bool isFavorite, BTPlayer onlinePlayer, string subtitlePrefix)
		{
			if (account == null)
			{
				return null;
			}

			bool privacyMode = account.PrivacyMode;
			string zoneName = GetLauncherZoneName(onlinePlayer?.CurrentZone);
			string characterName = onlinePlayer?.Name ?? account.LatestCharacterName ?? string.Empty;
			string className = onlinePlayer?.CharacterClass?.Name ?? GetClassName(account.LatestCharacterClass);
			int classId = onlinePlayer?.CharacterClass?.ID ?? account.LatestCharacterClass;
			int level = onlinePlayer?.Level ?? account.LatestCharacterLevel;

			if (privacyMode)
			{
				characterName = string.Empty;
				zoneName = string.Empty;
				className = string.Empty;
				classId = 0;
				level = 0;
			}

			string prefix = string.IsNullOrWhiteSpace(subtitlePrefix) ? string.Empty : $"{subtitlePrefix} · ";
			string cardSubtitle = privacyMode
				? onlinePlayer != null ? $"{prefix}Online".Trim() : string.IsNullOrWhiteSpace(prefix) ? "Offline" : subtitlePrefix
				: onlinePlayer != null
					? $"{prefix}{onlinePlayer.Name} · {onlinePlayer.CharacterClass?.Name} · {zoneName}"
					: !string.IsNullOrWhiteSpace(account.LatestCharacterName)
						? $"{prefix}Last seen on {account.LatestCharacterName} · {GetClassName(account.LatestCharacterClass)}"
						: string.IsNullOrWhiteSpace(prefix) ? "No recent character information." : subtitlePrefix;

			return new FriendSummaryDto
			{
				friendId = friendId,
				accountName = account.AccountName,
				displayName = GetEffectiveDisplayName(account),
				isFavorite = isFavorite,
				isOnline = onlinePlayer != null,
				privacyMode = privacyMode,
				characterName = characterName,
				zoneName = zoneName,
				className = className,
				classId = classId,
				level = level,
				status = new FriendStatusDto
				{
					text = NormalizeStatusText(account.StatusText),
					updatedAt = account.StatusUpdatedAt
				},
				cardSubtitle = cardSubtitle
			};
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

		private static List<FriendSummaryDto> BuildRecommendedFriendSummaries(
			List<AccountProfileSqlRow> recommendedAccounts,
			HashSet<string> existingFriends,
			HashSet<string> pendingAccounts,
			string accountName,
			Dictionary<string, BTPlayer> onlinePlayersByAccount)
		{
			return recommendedAccounts
				.Where(candidate =>
					candidate != null
					&& !string.Equals(candidate.AccountName, accountName, StringComparison.OrdinalIgnoreCase)
					&& !existingFriends.Contains(candidate.AccountName)
					&& !pendingAccounts.Contains(candidate.AccountName))
				.Select(candidate =>
				{
					onlinePlayersByAccount.TryGetValue(candidate.AccountName, out BTPlayer onlinePlayer);
					return BuildFriendSummary(candidate, null, false, onlinePlayer, "Grouped recently");
				})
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
					DbAccount requesterAccount = GetAccountCached(request.FromAccountName);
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

		private static List<FriendRequestSummaryDto> BuildPendingRequestSummaries(List<PendingFriendRequestSqlRow> pendingRequests)
		{
			return pendingRequests
				.GroupBy(request => request.Requester.AccountName, StringComparer.OrdinalIgnoreCase)
				.Select(group => group.OrderByDescending(request => request.CreatedAt).First())
				.Select(request => new FriendRequestSummaryDto
				{
					requestId = request.RequestId,
					requesterAccountName = request.Requester.AccountName,
					requesterDisplayName = GetEffectiveDisplayName(request.Requester),
					requesterCharacterName = request.RequestCharacterName,
					createdAt = request.CreatedAt
				})
				.OrderByDescending(request => request.createdAt)
				.ToList();
		}

	
		private static List<FriendActivityDto> BuildActivityFeed(List<FriendActivityCacheEntry> activityEntries, Dictionary<string, AccountProfileSqlRow> activityAccountsByName)
		{
			return activityEntries
				.Where(activity => activity != null)
				.Select(activity =>
				{
					activityAccountsByName.TryGetValue(activity.friendAccountName, out AccountProfileSqlRow friendAccount);
					bool privacyMode = friendAccount?.PrivacyMode == true;
					string friendDisplayName = GetEffectiveDisplayName(friendAccount);

					return new FriendActivityDto
					{
						friendDisplayName = friendDisplayName,
						eventType = activity.eventType,
						message = privacyMode && activity.eventType == "online"
							? $"{friendDisplayName} is online."
							: activity.message,
						privacyMode = privacyMode,
						characterName = privacyMode ? string.Empty : activity.characterName,
						zoneName = privacyMode ? string.Empty : activity.zoneName,
						className = privacyMode ? string.Empty : activity.className,
						createdAt = activity.createdAt
					};
				})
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

			string normalizedRequestId = NormalizeAccountName(requestId);
			return GetPendingRequestsForAccount(targetAccountName)
				.FirstOrDefault(request =>
					string.Equals(request.ObjectId, requestId, StringComparison.Ordinal)
					|| string.Equals(NormalizeAccountName(request.FromAccountName), normalizedRequestId, StringComparison.OrdinalIgnoreCase));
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
				DbAccount requesterAccount = GetAccountCached(request.FromAccountName);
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
			if (log.IsWarnEnabled)
				log.WarnFormat("[DBTRACE_CONTEXT] Account friends: resolving identifier by character name via SelectObject<DbCoreCharacter>. characterName={0}", characterName);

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
				if (log.IsWarnEnabled)
					log.WarnFormat("[DBTRACE_CONTEXT] Account friends: account.Characters empty; querying DOLCharacters for latest character. account={0}", account.Name);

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

		private static Dictionary<string, BTPlayer> GetOnlinePlayersByAccount()
		{
			return ClientService.Instance
				.GetPlayers()
				.OfType<BTPlayer>()
				.Where(player => player?.Client?.Account != null)
				.GroupBy(player => NormalizeAccountName(player.Client.Account.Name), StringComparer.OrdinalIgnoreCase)
				.ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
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
			InvalidateAccountHome(accountName);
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
			InvalidateAccountHome(normalizedAccountName);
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

		private static List<FriendActivityCacheEntry> LoadFriendActivityEntries(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return new List<FriendActivityCacheEntry>();
			}

			return RedisManager.GetList(GetFriendActivityRedisKey(normalizedAccountName))
				.Select(TryDeserializeFriendActivityEntry)
				.Where(activity => activity != null)
				.ToList();
		}

		private static FriendActivityCacheEntry TryDeserializeFriendActivityEntry(string json)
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

				activity.friendAccountName = NormalizeAccountName(activity.friendAccountName);
				return string.IsNullOrWhiteSpace(activity.friendAccountName) ? null : activity;
			}
			catch (JsonException)
			{
				return null;
			}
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

		private static AccountHomeSqlData LoadAccountHomeSqlData(string accountName, List<string> recommendedAccountNames, List<FriendActivityCacheEntry> activityEntries)
		{
			long start = MonotonicTime.NowMs;
			List<QueryParameter> parameters = new List<QueryParameter>
			{
				new QueryParameter("@accountName", accountName, typeof(string))
			};

			string recommendedInClause = BuildInClause("@recommended", recommendedAccountNames, parameters);
			List<string> activityAccountNames = activityEntries
				.Select(activity => NormalizeAccountName(activity.friendAccountName))
				.Where(name => !string.IsNullOrWhiteSpace(name))
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToList();
			string activityInClause = BuildInClause("@activity", activityAccountNames, parameters);

			string sql = $@"
SELECT
	a.`Name` AS AccountName,
	a.`DisplayName`,
	a.`FriendStatusText`,
	a.`FriendStatusUpdatedAt`,
	a.`FriendPrivacyMode`,
	cp.`Value` AS CharacterPage
FROM `Account` a
LEFT JOIN `AccountXCustomParam` cp ON cp.`Name` = a.`Name` AND cp.`KeyName` = 'CharacterPage'
WHERE a.`Name` = @accountName;

SELECT
	CAST(f.`Id` AS CHAR) AS FriendId,
	f.`FriendAccountName` AS AccountName,
	f.`IsFavorite`,
	fa.`DisplayName`,
	fa.`FriendStatusText`,
	fa.`FriendStatusUpdatedAt`,
	fa.`FriendPrivacyMode`,
	lc.`Name` AS LatestCharacterName,
	lc.`Class` AS LatestCharacterClass,
	lc.`Level` AS LatestCharacterLevel
FROM `friend` f
JOIN `Account` fa ON fa.`Name` = f.`FriendAccountName`
LEFT JOIN `DOLCharacters` lc ON lc.`DOLCharacters_ID` = (
	SELECT c.`DOLCharacters_ID`
	FROM `DOLCharacters` c
	WHERE c.`AccountName` = f.`FriendAccountName`
	ORDER BY c.`LastPlayed` DESC, c.`Level` DESC
	LIMIT 1
)
WHERE f.`AccountName` = @accountName;

SELECT
	r.`FromAccountName` AS RequestId,
	r.`FromAccountName` AS AccountName,
	r.`RequestCharacterName`,
	r.`CreatedAt`,
	ra.`DisplayName`,
	ra.`FriendStatusText`,
	ra.`FriendStatusUpdatedAt`,
	ra.`FriendPrivacyMode`,
	lc.`Name` AS LatestCharacterName,
	lc.`Class` AS LatestCharacterClass,
	lc.`Level` AS LatestCharacterLevel
FROM `friend_request` r
JOIN `Account` ra ON ra.`Name` = r.`FromAccountName`
LEFT JOIN `DOLCharacters` lc ON lc.`DOLCharacters_ID` = (
	SELECT c.`DOLCharacters_ID`
	FROM `DOLCharacters` c
	WHERE c.`AccountName` = r.`FromAccountName`
	ORDER BY c.`LastPlayed` DESC, c.`Level` DESC
	LIMIT 1
)
WHERE r.`ToAccountName` = @accountName
	AND (r.`AcceptedAt` IS NULL OR r.`AcceptedAt` <= '0001-01-01 00:00:00')
	AND (r.`DeclinedAt` IS NULL OR r.`DeclinedAt` <= '0001-01-01 00:00:00');

SELECT
	r.`FromAccountName` AS AccountName
FROM `friend_request` r
WHERE r.`ToAccountName` = @accountName
	AND (r.`AcceptedAt` IS NULL OR r.`AcceptedAt` <= '0001-01-01 00:00:00')
	AND (r.`DeclinedAt` IS NULL OR r.`DeclinedAt` <= '0001-01-01 00:00:00')
UNION
SELECT
	r.`ToAccountName` AS AccountName
FROM `friend_request` r
WHERE r.`FromAccountName` = @accountName
	AND (r.`AcceptedAt` IS NULL OR r.`AcceptedAt` <= '0001-01-01 00:00:00')
	AND (r.`DeclinedAt` IS NULL OR r.`DeclinedAt` <= '0001-01-01 00:00:00');

SELECT
	a.`Name` AS AccountName,
	a.`DisplayName`,
	a.`FriendStatusText`,
	a.`FriendStatusUpdatedAt`,
	a.`FriendPrivacyMode`,
	lc.`Name` AS LatestCharacterName,
	lc.`Class` AS LatestCharacterClass,
	lc.`Level` AS LatestCharacterLevel
FROM `Account` a
LEFT JOIN `DOLCharacters` lc ON lc.`DOLCharacters_ID` = (
	SELECT c.`DOLCharacters_ID`
	FROM `DOLCharacters` c
	WHERE c.`AccountName` = a.`Name`
	ORDER BY c.`LastPlayed` DESC, c.`Level` DESC
	LIMIT 1
)
WHERE {recommendedInClause}
	AND a.`Name` <> @accountName
	AND NOT EXISTS (
		SELECT 1 FROM `friend` f
		WHERE f.`AccountName` = @accountName AND f.`FriendAccountName` = a.`Name`
	)
	AND NOT EXISTS (
		SELECT 1 FROM `friend_request` r
		WHERE ((r.`FromAccountName` = @accountName AND r.`ToAccountName` = a.`Name`)
			OR (r.`ToAccountName` = @accountName AND r.`FromAccountName` = a.`Name`))
			AND (r.`AcceptedAt` IS NULL OR r.`AcceptedAt` <= '0001-01-01 00:00:00')
			AND (r.`DeclinedAt` IS NULL OR r.`DeclinedAt` <= '0001-01-01 00:00:00')
	);

SELECT
	a.`Name` AS AccountName,
	a.`DisplayName`,
	a.`FriendStatusText`,
	a.`FriendStatusUpdatedAt`,
	a.`FriendPrivacyMode`,
	lc.`Name` AS LatestCharacterName,
	lc.`Class` AS LatestCharacterClass,
	lc.`Level` AS LatestCharacterLevel
FROM `Account` a
LEFT JOIN `DOLCharacters` lc ON lc.`DOLCharacters_ID` = (
	SELECT c.`DOLCharacters_ID`
	FROM `DOLCharacters` c
	WHERE c.`AccountName` = a.`Name`
	ORDER BY c.`LastPlayed` DESC, c.`Level` DESC
	LIMIT 1
)
WHERE {activityInClause};";

			AccountHomeSqlData data = new AccountHomeSqlData();
			if (log.IsWarnEnabled)
				log.WarnFormat("[DBTRACE_CONTEXT] Account home SQL: ExecuteReader includes DOLCharacters latest-character joins/subqueries. account={0} recommended={1} activityAccounts={2}", accountName, recommendedAccountNames?.Count ?? 0, activityAccountNames?.Count ?? 0);

			GameServer.Database.ExecuteReader(sql, parameters, reader =>
			{
				if (reader.Read())
				{
					data.Account = ReadAccountHomeProfile(reader);
				}

				if (!reader.NextResult())
					return;

				while (reader.Read())
				{
					data.Friends.Add(ReadFriendRow(reader));
				}

				if (!reader.NextResult())
					return;

				while (reader.Read())
				{
					data.PendingRequests.Add(ReadPendingRequestRow(reader));
				}

				if (!reader.NextResult())
					return;

				while (reader.Read())
				{
					string pendingAccountName = NormalizeAccountName(ReadString(reader, "AccountName"));
					if (!string.IsNullOrWhiteSpace(pendingAccountName))
					{
						data.PendingRecommendationExclusions.Add(pendingAccountName);
					}
				}

				if (!reader.NextResult())
					return;

				while (reader.Read())
				{
					data.RecommendedAccounts.Add(ReadAccountProfile(reader));
				}

				if (!reader.NextResult())
					return;

				while (reader.Read())
				{
					AccountProfileSqlRow account = ReadAccountProfile(reader);
					if (!string.IsNullOrWhiteSpace(account.AccountName))
					{
						data.ActivityAccountsByName[account.AccountName] = account;
					}
				}
			});

			data.QueryMs = MonotonicTime.NowMs - start;
			Console.WriteLine(
				"AccountFriendService.GetAccountHome SQL: account={0}, friends={1}, pending={2}, pendingExclusions={3}, recommended={4}, activityAccounts={5}, params={6}, queryMs={7}",
				accountName,
				data.Friends.Count,
				data.PendingRequests.Count,
				data.PendingRecommendationExclusions.Count,
				data.RecommendedAccounts.Count,
				data.ActivityAccountsByName.Count,
				parameters.Count,
				data.QueryMs);

			return data;
		}

		private static string BuildInClause(string parameterPrefix, List<string> values, List<QueryParameter> parameters)
		{
			List<string> normalizedValues = values?
				.Select(NormalizeAccountName)
				.Where(value => !string.IsNullOrWhiteSpace(value))
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToList() ?? new List<string>();

			if (normalizedValues.Count == 0)
			{
				return "1 = 0";
			}

			List<string> parameterNames = new List<string>();
			for (int i = 0; i < normalizedValues.Count; i++)
			{
				string parameterName = $"{parameterPrefix}{i}";
				parameterNames.Add(parameterName);
				parameters.Add(new QueryParameter(parameterName, normalizedValues[i], typeof(string)));
			}

			return $"a.`Name` IN ({string.Join(", ", parameterNames)})";
		}

		private static AccountHomeSqlRow ReadAccountHomeProfile(IDataRecord reader)
		{
			AccountHomeSqlRow account = new AccountHomeSqlRow
			{
				AccountName = NormalizeAccountName(ReadString(reader, "AccountName")),
				DisplayName = ReadString(reader, "DisplayName"),
				StatusText = ReadString(reader, "FriendStatusText"),
				StatusUpdatedAt = ReadDateTime(reader, "FriendStatusUpdatedAt"),
				PrivacyMode = ReadBool(reader, "FriendPrivacyMode"),
				CharacterPage = 1
			};

			if (int.TryParse(ReadString(reader, "CharacterPage"), out int characterPage) && (characterPage == 1 || characterPage == 2))
			{
				account.CharacterPage = characterPage;
			}

			return account;
		}

		private static AccountFriendSqlRow ReadFriendRow(IDataRecord reader)
		{
			AccountFriendSqlRow row = new AccountFriendSqlRow
			{
				FriendId = ReadString(reader, "FriendId"),
				IsFavorite = ReadBool(reader, "IsFavorite")
			};

			CopyAccountProfile(reader, row);
			return row;
		}

		private static PendingFriendRequestSqlRow ReadPendingRequestRow(IDataRecord reader)
		{
			PendingFriendRequestSqlRow row = new PendingFriendRequestSqlRow
			{
				RequestId = ReadString(reader, "RequestId"),
				RequestCharacterName = ReadString(reader, "RequestCharacterName"),
				CreatedAt = ReadDateTime(reader, "CreatedAt"),
				Requester = ReadAccountProfile(reader)
			};

			return row;
		}

		private static AccountProfileSqlRow ReadAccountProfile(IDataRecord reader)
		{
			AccountProfileSqlRow account = new AccountProfileSqlRow();
			CopyAccountProfile(reader, account);
			return account;
		}

		private static void CopyAccountProfile(IDataRecord reader, AccountProfileSqlRow account)
		{
			account.AccountName = NormalizeAccountName(ReadString(reader, "AccountName"));
			account.DisplayName = ReadString(reader, "DisplayName");
			account.StatusText = ReadString(reader, "FriendStatusText");
			account.StatusUpdatedAt = ReadDateTime(reader, "FriendStatusUpdatedAt");
			account.PrivacyMode = ReadBool(reader, "FriendPrivacyMode");
			account.LatestCharacterName = ReadString(reader, "LatestCharacterName");
			account.LatestCharacterClass = ReadInt(reader, "LatestCharacterClass");
			account.LatestCharacterLevel = ReadInt(reader, "LatestCharacterLevel");
		}

		private static string ReadString(IDataRecord reader, string columnName)
		{
			int ordinal = reader.GetOrdinal(columnName);
			return reader.IsDBNull(ordinal) ? string.Empty : Convert.ToString(reader.GetValue(ordinal)) ?? string.Empty;
		}

		private static int ReadInt(IDataRecord reader, string columnName)
		{
			int ordinal = reader.GetOrdinal(columnName);
			return reader.IsDBNull(ordinal) ? 0 : Convert.ToInt32(reader.GetValue(ordinal));
		}

		private static bool ReadBool(IDataRecord reader, string columnName)
		{
			int ordinal = reader.GetOrdinal(columnName);
			return !reader.IsDBNull(ordinal) && Convert.ToInt32(reader.GetValue(ordinal)) != 0;
		}

		private static DateTime ReadDateTime(IDataRecord reader, string columnName)
		{
			int ordinal = reader.GetOrdinal(columnName);
			return reader.IsDBNull(ordinal) ? default(DateTime) : Convert.ToDateTime(reader.GetValue(ordinal));
		}

		private static DbAccount GetAccount(string accountName)
		{
            string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return null;
			}

			if (_accountLookupScope != null && _accountLookupScope.TryGetValue(normalizedAccountName, out DbAccount scopedAccount))
			{
				return scopedAccount;
			}

			DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(normalizedAccountName);
			_accountLookupScope?[normalizedAccountName] = account;
			return account;
        }
		private static DbAccount GetAccountCached(string accountName)
        {
            string normalizedAccountName = NormalizeAccountName(accountName);
			return BTCache.GetOrUpdate<DbAccount>($"account_{normalizedAccountName}", () =>
			{
				return string.IsNullOrWhiteSpace(normalizedAccountName)
					? null
					: GameServer.Database.FindObjectByKey<DbAccount>(normalizedAccountName);
			}, 300);
        }

		private static string GetAccountHomeCacheKey(string accountName)
		{
			return $"account_home_{NormalizeAccountName(accountName)}";
		}

		private static void InvalidateAccountHome(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return;
			}

			BTCache.Remove(GetAccountHomeCacheKey(normalizedAccountName));
		}

		private static void InvalidateAccountHomeForAccountAndFriends(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return;
			}

			InvalidateAccountHome(normalizedAccountName);
			foreach (DbFriend row in GetFriendRows(normalizedAccountName))
			{
				InvalidateAccountHome(row.FriendAccountName);
			}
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

		private static bool IsDisplayNameTaken(DbAccount account, string normalizedDisplayName)
		{
			string escapedDisplayName = GameServer.Database.Escape(normalizedDisplayName.ToLowerInvariant());
			IList<DbAccount> matchingAccounts = GameServer.Database.SelectObjectsRaw<DbAccount>(
				$"LOWER(DisplayName) = '{escapedDisplayName}'");

			return matchingAccounts.Any(existingAccount =>
				existingAccount != null
				&& !string.Equals(existingAccount.Name, account.Name, StringComparison.OrdinalIgnoreCase)
				&& string.Equals(NormalizeDisplayName(existingAccount.DisplayName), normalizedDisplayName, StringComparison.OrdinalIgnoreCase));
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

		private static string GetEffectiveDisplayName(AccountProfileSqlRow account)
		{
			if (account == null)
			{
				return "Unknown player";
			}

			string displayName = NormalizeDisplayName(account.DisplayName);
			if (!string.IsNullOrWhiteSpace(displayName))
			{
				return displayName;
			}

			return string.IsNullOrWhiteSpace(account.LatestCharacterName) ? "Unknown player" : account.LatestCharacterName;
		}

		/// <summary>
		/// Pushes a Type 18 AccountHomeUpdate to every friend that has an open WebSocket.
		/// Friendship rows are always written in both directions (A→B and B→A) by AddFriendship,
		/// so account.Friends already contains the complete symmetric set — no reverse lookup needed.
		/// Cost: O(friend_count), typically well under 100 entries. Zero DB calls.
		/// </summary>
		public static void NotifyFriendsOfPresenceChange(string accountName)
		{
			using (BeginAccountLookupScope())
			{
			if (string.IsNullOrWhiteSpace(accountName))
				return;

			foreach (DbFriend row in GetFriendRows(accountName))
				PushAccountHomeUpdate(row.FriendAccountName);

			// Refresh the changing player's own launcher view.
			PushAccountHomeUpdate(accountName);
			}
		}
	}

	internal sealed class AccountHomeDto
	{
		public string accountName { get; set; }
		public string displayName { get; set; }
		public bool requiresDisplayName { get; set; }
		public bool requiresEmailVerification { get; set; }
		public string maskedEmail { get; set; }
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

	internal sealed class AccountHomeSqlData
	{
		public AccountHomeSqlRow Account { get; set; }
		public long QueryMs { get; set; }
		public List<AccountFriendSqlRow> Friends { get; } = new List<AccountFriendSqlRow>();
		public List<PendingFriendRequestSqlRow> PendingRequests { get; } = new List<PendingFriendRequestSqlRow>();
		public HashSet<string> PendingRecommendationExclusions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		public List<AccountProfileSqlRow> RecommendedAccounts { get; } = new List<AccountProfileSqlRow>();
		public Dictionary<string, AccountProfileSqlRow> ActivityAccountsByName { get; } = new Dictionary<string, AccountProfileSqlRow>(StringComparer.OrdinalIgnoreCase);
	}

	internal class AccountProfileSqlRow
	{
		public string AccountName { get; set; }
		public string DisplayName { get; set; }
		public string StatusText { get; set; }
		public DateTime StatusUpdatedAt { get; set; }
		public bool PrivacyMode { get; set; }
		public string LatestCharacterName { get; set; }
		public int LatestCharacterClass { get; set; }
		public int LatestCharacterLevel { get; set; }
	}

	internal sealed class AccountHomeSqlRow : AccountProfileSqlRow
	{
		public DbAccount SourceAccount { get; set; }
		public int CharacterPage { get; set; } = 1;
	}

	internal sealed class AccountFriendSqlRow : AccountProfileSqlRow
	{
		public string FriendId { get; set; }
		public bool IsFavorite { get; set; }
	}

	internal sealed class PendingFriendRequestSqlRow
	{
		public string RequestId { get; set; }
		public AccountProfileSqlRow Requester { get; set; }
		public string RequestCharacterName { get; set; }
		public DateTime CreatedAt { get; set; }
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
