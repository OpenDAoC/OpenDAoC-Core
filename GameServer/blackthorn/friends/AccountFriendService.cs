using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API.Realtime;
using DOL.GS.Services;
using DOL.GS.PacketHandler;
using DOL.Timing;
using Newtonsoft.Json;

namespace DOL.GS
{
	internal static class AccountFriendService
	{
		private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(typeof(AccountFriendService));
		private const int MaxFriendActivityItems = 20;
		private const int MaxRecommendedFriends = 10;
		// Recommendations last one day from the most recent shared group session.
		private const int RecommendedFriendExpiryHours = 24;
		private const int AccountHomeCacheSeconds = 600;
		private const int SocialFriendSnapshotCacheSeconds = 1800;
		private const long SocialFriendSnapshotPruneIntervalMs = 300000;
		private static readonly Regex DisplayNameRegex = new Regex("^[A-Za-z0-9 _-]{3,20}$", RegexOptions.Compiled);
		private static readonly Regex StatusTextRegex = new Regex("^[A-Za-z0-9 .,!?'-]{0,80}$", RegexOptions.Compiled);
		private static readonly ConcurrentDictionary<string, FriendSocialWindowState> FriendSocialWindowStates = new ConcurrentDictionary<string, FriendSocialWindowState>(StringComparer.OrdinalIgnoreCase);
		private static readonly ConcurrentDictionary<string, SocialFriendSnapshotCacheEntry> SocialFriendSnapshotCache = new ConcurrentDictionary<string, SocialFriendSnapshotCacheEntry>(StringComparer.OrdinalIgnoreCase);
		private static long _lastSocialFriendSnapshotPruneMs;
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
			return GetAccountHome(accountName, false);
		}

		public static AccountHomeDto GetAccountHome(string accountName, bool forceRefresh)
		{
			using (BeginAccountLookupScope())
			{
				string normalizedAccountName = NormalizeAccountName(accountName);
				if (string.IsNullOrWhiteSpace(normalizedAccountName))
				{
					return null;
                }

				if (forceRefresh)
				{
					InvalidateAccountHome(normalizedAccountName);
				}
				AccountHomeDto home = BTCache.GetOrUpdate(
					GetAccountHomeCacheKey(normalizedAccountName),
					() => BuildAccountHome(normalizedAccountName),
					AccountHomeCacheSeconds);

				return home;
			}
		}

		private static AccountHomeDto BuildAccountHome(string normalizedAccountName)
		{
			List<string> recommendedAccountNames = LoadRecommendedFriendAccountNames(normalizedAccountName);
			List<FriendActivityCacheEntry> activityEntries = LoadFriendActivityEntries(normalizedAccountName);

			AccountHomeSqlData homeData = LoadAccountHomeSqlData(normalizedAccountName, recommendedAccountNames, activityEntries);
			if (homeData?.Account == null)
			{
				return null;
			}

			Dictionary<string, BTPlayer> onlinePlayersByAccount = GetOnlinePlayersByAccount();
			HashSet<string> existingFriends = homeData.Friends.Select(friend => friend.AccountName).ToHashSet(StringComparer.OrdinalIgnoreCase);
			string displayName = NormalizeDisplayName(homeData.Account.DisplayName);

			AccountHomeDto home = new AccountHomeDto
			{
				accountName = homeData.Account.AccountName,
				displayName = displayName,
				requiresDisplayName = string.IsNullOrWhiteSpace(displayName),
				privacyMode = homeData.Account.PrivacyMode,
				characterPage = homeData.Account.CharacterPage,
				status = new FriendStatusDto
				{
					text = NormalizeStatusText(homeData.Account.StatusText),
					updatedAt = homeData.Account.StatusUpdatedAt
				},
				friends = BuildFriendSummaries(homeData.Friends, onlinePlayersByAccount),
				recommendedFriends = BuildRecommendedFriendSummaries(homeData.RecommendedAccounts, existingFriends, normalizedAccountName, onlinePlayersByAccount),
				pendingFriendRequests = BuildPendingRequestSummaries(homeData.PendingRequests),
				activityFeed = BuildActivityFeed(activityEntries, homeData.ActivityAccountsByName)
			};

			var recoveryStatus = AccountRecoveryService.BuildRecoveryStatus(
				homeData.Account.Mail,
				homeData.Account.PendingEmail,
				homeData.Account.VerifiedEmailAt);
			home.requiresEmailVerification = recoveryStatus.RequiresEmailVerification;
			home.maskedEmail = recoveryStatus.MaskedEmail;

			return home;
		}

		public static async Task TrackRecentGroupMembersAsync(IEnumerable<GamePlayer> members)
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

			double score = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
			Task[] updates = accountNames
				.Select(accountName => RedisManager.AddToSortedSetWithExpiryAsync(
					GetRecommendedFriendRedisKey(accountName),
					accountNames.Where(groupedAccountName => !string.Equals(accountName, groupedAccountName, StringComparison.OrdinalIgnoreCase)),
					score,
					MaxRecommendedFriends))
				.ToArray();

			try
			{
				await Task.WhenAll(updates).ConfigureAwait(false);
			}
			catch (Exception ex)
			{
				log.Error("Unable to track recent group members", ex);
				return;
			}

			foreach (string accountName in accountNames)
				PushAccountHomeUpdate(accountName);
		}

		public static bool TrySetDisplayName(DbAccount account, string requestedDisplayName, out string error)
		{
			using (BeginAccountLookupScope())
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
				UpdateSocialFriendSnapshot(account.Name, account, null);
				NotifyFriendPresenceChanged(account.Name);
				return true;
			}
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
			NotifyFriendPresenceChanged(account.Name);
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

			return SendFriendRequestInternal(requester.Client.Account, requester.Name, targetCharacterName, true);
			}
		}

		public static FriendOperationResult SendFriendRequest(
			string requesterAccountName,
			string targetIdentifier,
			bool notifyRequesterLauncher = true)
		{
			using (BeginAccountLookupScope())
			{
			DbAccount requesterAccount = GetAccountForFriendMutation(requesterAccountName);
			if (requesterAccount == null)
			{
				return FriendOperationResult.Fail("You must be logged in to use friends.");
			}

			string requesterCharacterName = GetLatestCharacter(requesterAccount)?.Name ?? GetEffectiveDisplayName(requesterAccount);
			return SendFriendRequestInternal(requesterAccount, requesterCharacterName, targetIdentifier, notifyRequesterLauncher);
			}
		}

		private static FriendOperationResult SendFriendRequestInternal(
			DbAccount fromAccount,
			string requesterCharacterName,
			string targetIdentifier,
			bool notifyRequesterLauncher)
		{
			if (!EnsureDisplayNameConfigured(fromAccount, out string displayNameError))
			{
				return FriendOperationResult.Fail(displayNameError);
			}

			string normalizedTargetName = NormalizeCharacterName(targetIdentifier);
			if (string.IsNullOrEmpty(normalizedTargetName))
			{
				return FriendOperationResult.Fail("Enter a character or display name.");
			}

			DbAccount toAccount = ResolveFriendRequestTarget(normalizedTargetName);

			if (toAccount == null)
			{
				return FriendOperationResult.Fail("That online character or display name does not exist.");
			}

			if (string.Equals(fromAccount.Name, toAccount.Name, StringComparison.OrdinalIgnoreCase))
			{
				return FriendOperationResult.Fail("You cannot friend your own account.");
			}

			if (AreFriends(fromAccount, toAccount.Name))
			{
				return FriendOperationResult.Fail($"You are already friends with {GetFriendTargetLabel(toAccount)}.");
			}

			DbFriendRequest reverseRequest = FindPendingRequest(toAccount.Name, fromAccount.Name);
			if (reverseRequest != null)
			{
				string responseMessage;
				FriendGraphUpdateMessage localUpdate;
				if (!TryRespondToFriendRequest(fromAccount.Name, reverseRequest.ObjectId, true, out responseMessage, out localUpdate, notifyRequesterLauncher))
				{
					return FriendOperationResult.Fail(responseMessage);
				}

				FriendOperationResult acceptedResult = FriendOperationResult.Ok($"Accepted {GetFriendNotificationLabel(toAccount)}'s pending friend request.");
				acceptedResult.FriendUpdate = localUpdate;
				return acceptedResult;
			}

			DbFriendRequest existingRequest = FindPendingRequest(fromAccount, toAccount.Name);
			if (existingRequest != null)
			{
				return FriendOperationResult.Fail($"You already sent {GetFriendTargetLabel(toAccount)} a friend request.");
			}

			DbFriendRequest newRequest = new DbFriendRequest
			{
				FromAccountName = NormalizeAccountName(fromAccount.Name),
				ToAccountName = NormalizeAccountName(toAccount.Name),
				RequestCharacterName = requesterCharacterName,
				CreatedAt = DateTime.UtcNow
			};

			GameServer.Database.AddObject(newRequest);
			AppendFriendRequest(ref fromAccount.OutgoingFriendRequests, newRequest);
			AppendFriendRequest(ref toAccount.IncomingFriendRequests, newRequest);
			InvalidateAccountHome(fromAccount.Name);

			NotifyIncomingRequest(toAccount.Name, newRequest, fromAccount);

			string targetLabel =  string.Empty;
			return FriendOperationResult.Ok($"Friend request sent to {GetFriendTargetLabel(toAccount)}{targetLabel}.");
		}

		public static bool TryRespondToFriendRequest(
			string targetAccountName,
			string requestId,
			bool accept,
			out string message,
			bool notifyTargetLauncher = true)
		{
			return TryRespondToFriendRequest(targetAccountName, requestId, accept, out message, out _, notifyTargetLauncher);
		}

		public static bool TryRespondToFriendRequest(
			string targetAccountName,
			string requestId,
			bool accept,
			out string message,
			out FriendGraphUpdateMessage localUpdate,
			bool notifyTargetLauncher = true)
		{
			using (BeginAccountLookupScope())
			{
			message = string.Empty;
			localUpdate = null;
			DbAccount targetAccount = GetAccountForFriendMutation(targetAccountName);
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
				TrackDirectActivity(targetAccount.Name, requesterAccount.Name, "friendship", $"You are now friends with {GetFriendNotificationLabel(requesterAccount)}.");
				TrackDirectActivity(requesterAccount.Name, targetAccount.Name, "friendship", $"You are now friends with {GetFriendNotificationLabel(targetAccount)}.");
				NotifyAccepted(targetAccount, requesterAccount, request, notifyTargetLauncher, out localUpdate);
				message = $"You are now friends with {GetFriendNotificationLabel(requesterAccount)}.";
				return true;
			}

			request.DeclinedAt = DateTime.UtcNow;
			GameServer.Database.SaveObject(request);
			targetAccount.IncomingFriendRequests = null;
			targetAccount.OutgoingFriendRequests = null;
			requesterAccount.IncomingFriendRequests = null;
			requesterAccount.OutgoingFriendRequests = null;
			InvalidateAccountHome(targetAccount.Name);
			InvalidateAccountHome(requesterAccount.Name);
			localUpdate = new FriendGraphUpdateMessage
			{
				AccountName = targetAccount.Name,
				Operation = "friend_request_removed",
				FriendAccountName = requesterAccount.Name,
				Request = new FriendGraphRequestMessage
				{
					RequestId = request.ObjectId,
					RequesterAccountName = requesterAccount.Name
				}
			};
			if (notifyTargetLauncher)
			{
				PushFriendGraphUpdate(targetAccount.Name, localUpdate);
			}
			NotifyDeclined(targetAccount.Name, requesterAccount.Name);
			message = $"Declined {GetFriendTargetLabel(requesterAccount)}'s friend request.";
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

		public static bool TryRemoveFriend(
			string accountName,
			string targetIdentifier,
			out string message,
			bool notifyRequesterLauncher = true)
		{
			return TryRemoveFriend(accountName, targetIdentifier, out message, out _, notifyRequesterLauncher);
		}

		public static bool TryRemoveFriend(
			string accountName,
			string targetIdentifier,
			out string message,
			out FriendGraphUpdateMessage localUpdate,
			bool notifyRequesterLauncher = true)
		{
			using (BeginAccountLookupScope())
			{
			message = string.Empty;
			localUpdate = null;
			DbAccount account = GetAccountForFriendMutation(accountName);
			if (account == null)
			{
				message = "You must be logged in to use friends.";
				return false;
			}

			if (!EnsureDisplayNameConfigured(account, out message))
			{
				return false;
			}

			DbAccount targetAccount = ResolveFriendRemovalTarget(account, targetIdentifier);
			if (targetAccount == null)
			{
				message = "That character or display name does not exist.";
				return false;
			}

			if (!AreFriends(account, targetAccount.Name))
			{
				message = $"You are not friends with {GetFriendTargetLabel(targetAccount)}.";
				return false;
			}

				RemoveFriendship(account, targetAccount);
				InvalidateAccountHome(account.Name);
				InvalidateAccountHome(targetAccount.Name);
				localUpdate = new FriendGraphUpdateMessage
				{
					AccountName = account.Name,
					Operation = "friend_removed",
					FriendAccountName = targetAccount.Name
				};
				if (notifyRequesterLauncher)
				{
					PushFriendGraphUpdate(account.Name, localUpdate);
				}
				PushFriendGraphUpdate(targetAccount.Name, new FriendGraphUpdateMessage
				{
					AccountName = targetAccount.Name,
					Operation = "friend_removed",
					FriendAccountName = account.Name
				});
				message = $"Removed {GetFriendTargetLabel(targetAccount)} from your friends.";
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

			DbAccount account = GetAccount(player.Client.Account.Name);
			if (account == null)
			{
				message = "You must be logged in to use friends.";
				return false;
			}

			if (!EnsureDisplayNameConfigured(account, out message))
			{
				return false;
			}

			DbAccount targetAccount = ResolveFriendRemovalTarget(account, targetIdentifier);
			if (targetAccount == null)
			{
				message = "That character or display name does not exist.";
				return false;
			}

			if (!AreFriends(account, targetAccount.Name))
			{
				message = $"You are not friends with {GetFriendTargetLabel(targetAccount)}.";
				return false;
			}

				RemoveFriendship(account, targetAccount);
				InvalidateAccountHome(account.Name);
				InvalidateAccountHome(targetAccount.Name);
				PushFriendGraphUpdate(account.Name, new FriendGraphUpdateMessage
				{
					AccountName = account.Name,
					Operation = "friend_removed",
					FriendAccountName = targetAccount.Name
				});
				PushFriendGraphUpdate(targetAccount.Name, new FriendGraphUpdateMessage
				{
					AccountName = targetAccount.Name,
					Operation = "friend_removed",
					FriendAccountName = account.Name
				});
				message = $"Removed {GetFriendTargetLabel(targetAccount)} from your friends.";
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

		public static void SendFriendSocialWindow(GamePlayer player)
		{
			using (BeginAccountLookupScope())
			{
			if (player?.Client?.Account == null)
			{
				return;
			}

				string normalizedAccountName = NormalizeAccountName(player.Client.Account.Name);
				FriendSocialWindowState state = FriendSocialWindowStates.GetOrAdd(normalizedAccountName, _ => new FriendSocialWindowState());
				state.IsWatching = true;

				DbAccount socialAccount = GetAccount(normalizedAccountName) ?? player.Client.Account;
				List<SocialFriendEntry> friends = LoadSocialFriends(socialAccount);
				if (friends == null)
				{
					player.Out.SendMessage("Unable to load your friends.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
					return;
			}

			SyncSocialOnlineFriendPackets(player, state, friends);

			player.Out.SendMessage("TF", eChatType.CT_SocialInterface, eChatLoc.CL_SystemWindow);

			int index = 0;
			foreach (SocialFriendEntry friend in friends)
			{
				string label = GetSocialFriendLabel(friend);
				string locationOrStatus = GetSocialFriendLocation(friend);
				player.Out.SendMessage(
						string.Format("F,{0},{1},{2},{3},\"{4}\"",
							index++,
							label,
							friend.Level,
							friend.ClassId,
							locationOrStatus),
						eChatType.CT_SocialInterface,
						eChatLoc.CL_SystemWindow);
			}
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
			if (friends == null || friends.Count == 0)
			{
				return new List<FriendSummaryDto>();
			}

			List<FriendSummaryDto> summaries = new List<FriendSummaryDto>(friends.Count);
			for (int i = 0; i < friends.Count; i++)
			{
				AccountFriendSqlRow friend = friends[i];
				if (friend == null)
				{
					continue;
				}

				onlinePlayersByAccount.TryGetValue(friend.AccountName, out BTPlayer onlinePlayer);
				FriendSummaryDto summary = BuildFriendSummary(friend, friend.FriendId, friend.IsFavorite, onlinePlayer, string.Empty);
				if (summary != null)
				{
					summaries.Add(summary);
				}
			}

			summaries.Sort(CompareFriendSummaries);
			return summaries;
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
			DateTime lastPlayed = account.LatestCharacterLastPlayed;

			if (privacyMode)
			{
				characterName = string.Empty;
				zoneName = string.Empty;
				className = string.Empty;
				classId = 0;
				level = 0;
				lastPlayed = default(DateTime);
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
				lastPlayed = lastPlayed,
				status = new FriendStatusDto
				{
					text = NormalizeStatusText(account.StatusText),
					updatedAt = account.StatusUpdatedAt
				},
				cardSubtitle = cardSubtitle
			};
		}

		private static int CompareFriendSummaries(FriendSummaryDto left, FriendSummaryDto right)
		{
			if (ReferenceEquals(left, right))
			{
				return 0;
			}

			if (left == null)
			{
				return 1;
			}

			if (right == null)
			{
				return -1;
			}

			int favoriteCompare = right.isFavorite.CompareTo(left.isFavorite);
			if (favoriteCompare != 0)
			{
				return favoriteCompare;
			}

			int onlineCompare = right.isOnline.CompareTo(left.isOnline);
			if (onlineCompare != 0)
			{
				return onlineCompare;
			}

			return string.Compare(left.displayName, right.displayName, StringComparison.OrdinalIgnoreCase);
		}

		private static List<SocialFriendEntry> LoadSocialFriends(DbAccount account)
		{
			string normalizedAccountName = NormalizeAccountName(account?.Name);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return null;
			}

			Dictionary<string, BTPlayer> onlinePlayersByAccount = GetOnlinePlayersByAccount();
			if (account == null || account.Friends == null || account.Friends.Length == 0)
			{
				return new List<SocialFriendEntry>();
			}

			DbFriend[] friendRows = account.Friends;
			List<SocialFriendEntry> friends = new List<SocialFriendEntry>(friendRows.Length);
			for (int i = 0; i < friendRows.Length; i++)
			{
				DbFriend friendRow = friendRows[i];
				if (friendRow == null)
				{
					continue;
				}

				string friendAccountName = NormalizeAccountName(friendRow.FriendAccountName);
				if (string.IsNullOrWhiteSpace(friendAccountName))
				{
					continue;
				}

				onlinePlayersByAccount.TryGetValue(friendAccountName, out BTPlayer onlinePlayer);
				if (onlinePlayer != null)
				{
					TryGetSocialFriendSnapshot(friendAccountName, out SocialFriendEntry previousSnapshot);
					SocialFriendEntry onlineFriend = BuildSocialFriendEntry(friendAccountName, onlinePlayer.Client?.Account, onlinePlayer);
					if (previousSnapshot == null || !previousSnapshot.IsOnline)
					{
						string cachedCharacterName = previousSnapshot?.CharacterName ?? string.Empty;
						onlineFriend.RequiresManualOnlineMessage = !string.Equals(cachedCharacterName, onlineFriend.CharacterName ?? string.Empty, StringComparison.OrdinalIgnoreCase);
					}

					friends.Add(onlineFriend);
					continue;
				}

				if (TryGetSocialFriendSnapshot(friendAccountName, out SocialFriendEntry cachedFriend))
				{
					friends.Add(cachedFriend);
					continue;
				}

				DbAccount friendAccount = GetAccount(friendAccountName);
				SocialFriendEntry offlineFriend = BuildSocialFriendEntry(friendAccountName, friendAccount, null);
				SetSocialFriendSnapshot(friendAccountName, offlineFriend);
				friends.Add(offlineFriend);
			}

			friends.Sort(CompareSocialFriends);
			return friends;
		}

		private static SocialFriendEntry BuildSocialFriendEntry(string accountName, DbAccount account, BTPlayer onlinePlayer)
		{
			DbCoreCharacter latestCharacter = onlinePlayer == null ? GetLatestCharacter(account) : null;
			SocialFriendEntry friend = new SocialFriendEntry
			{
				AccountName = accountName,
				DisplayName = account == null ? string.Empty : NormalizeDisplayName(account.DisplayName),
				LastPlayed = latestCharacter?.LastPlayed ?? default(DateTime)
			};

			if (onlinePlayer != null)
			{
				friend.IsOnline = true;
				friend.CharacterName = onlinePlayer.Name;
				friend.Level = onlinePlayer.Level;
				friend.ClassId = onlinePlayer.CharacterClass?.ID ?? 0;
				friend.ZoneName = GetLauncherZoneName(onlinePlayer.CurrentZone);
			}
			else
			{
				friend.CharacterName = latestCharacter?.Name ?? string.Empty;
				friend.Level = latestCharacter?.Level ?? 0;
				friend.ClassId = latestCharacter?.Class ?? 0;
			}

			friend.Label = BuildSocialFriendLabel(friend);
			if (onlinePlayer != null)
			{
				SetSocialFriendSnapshot(accountName, BuildOfflineSocialFriendSnapshot(accountName, account, onlinePlayer));
			}
			return friend;
		}

		private static SocialFriendEntry BuildOfflineSocialFriendSnapshot(string accountName, DbAccount account, BTPlayer onlinePlayer)
		{
			DbCoreCharacter latestCharacter = onlinePlayer?.DBCharacter ?? GetLatestCharacter(account);
			SocialFriendEntry friend = new SocialFriendEntry
			{
				AccountName = accountName,
				DisplayName = account == null ? string.Empty : NormalizeDisplayName(account.DisplayName),
				CharacterName = latestCharacter?.Name ?? string.Empty,
				Level = latestCharacter?.Level ?? 0,
				ClassId = latestCharacter?.Class ?? 0,
				LastPlayed = latestCharacter?.LastPlayed ?? default(DateTime),
				IsOnline = false,
				ZoneName = string.Empty
			};

			friend.Label = BuildSocialFriendLabel(friend);
			return friend;
		}

		private static void UpdateSocialFriendSnapshot(string accountName, DbAccount account, BTPlayer onlinePlayer)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return;
			}

			SetSocialFriendSnapshot(normalizedAccountName, BuildOfflineSocialFriendSnapshot(normalizedAccountName, account, onlinePlayer));
		}

		private static bool TryGetSocialFriendSnapshot(string accountName, out SocialFriendEntry snapshot)
		{
			snapshot = null;
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return false;
			}

			PruneExpiredSocialFriendSnapshotsIfNeeded();
			if (!SocialFriendSnapshotCache.TryGetValue(normalizedAccountName, out SocialFriendSnapshotCacheEntry cacheEntry))
			{
				return false;
			}

			long nowMs = MonotonicTime.NowMs;
			if (cacheEntry.ExpiresAtMs <= nowMs)
			{
				SocialFriendSnapshotCache.TryRemove(normalizedAccountName, out _);
				return false;
			}

			snapshot = cacheEntry.Entry;
			return snapshot != null;
		}

		private static void SetSocialFriendSnapshot(string accountName, SocialFriendEntry snapshot)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName) || snapshot == null)
			{
				return;
			}

			long nowMs = MonotonicTime.NowMs;
			SocialFriendSnapshotCache[normalizedAccountName] = new SocialFriendSnapshotCacheEntry
			{
				Entry = snapshot,
				ExpiresAtMs = nowMs + (SocialFriendSnapshotCacheSeconds * 1000L)
			};

			PruneExpiredSocialFriendSnapshotsIfNeeded(nowMs);
		}

		private static void RemoveSocialFriendSnapshot(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return;
			}

			SocialFriendSnapshotCache.TryRemove(normalizedAccountName, out _);
		}

		private static void PruneExpiredSocialFriendSnapshotsIfNeeded(long nowMs = -1)
		{
			if (nowMs < 0)
			{
				nowMs = MonotonicTime.NowMs;
			}

			long lastPruneMs = _lastSocialFriendSnapshotPruneMs;
			if (nowMs - lastPruneMs < SocialFriendSnapshotPruneIntervalMs)
			{
				return;
			}

			_lastSocialFriendSnapshotPruneMs = nowMs;
			foreach (KeyValuePair<string, SocialFriendSnapshotCacheEntry> pair in SocialFriendSnapshotCache)
			{
				if (pair.Value == null || pair.Value.ExpiresAtMs <= nowMs)
				{
					SocialFriendSnapshotCache.TryRemove(pair.Key, out _);
				}
			}
		}

		private static int CompareSocialFriends(SocialFriendEntry left, SocialFriendEntry right)
		{
			if (ReferenceEquals(left, right))
			{
				return 0;
			}

			if (left == null)
			{
				return 1;
			}

			if (right == null)
			{
				return -1;
			}

			int onlineCompare = right.IsOnline.CompareTo(left.IsOnline);
			if (onlineCompare != 0)
			{
				return onlineCompare;
			}

			return string.Compare(left.Label, right.Label, StringComparison.OrdinalIgnoreCase);
		}

		private static string BuildSocialFriendLabel(SocialFriendEntry friend)
		{
			if (friend == null)
			{
				return string.Empty;
			}

			return BuildSocialFriendLabel(friend.DisplayName, friend.AccountName, friend.CharacterName, friend.IsOnline);
		}

		private static string BuildSocialFriendLabel(string displayName, string accountName, string characterName, bool isOnline)
		{
			string effectiveDisplayName = string.IsNullOrWhiteSpace(displayName)
				? accountName
				: displayName;

			if (!isOnline || string.IsNullOrWhiteSpace(characterName))
			{
				return effectiveDisplayName ?? string.Empty;
			}

			if (string.IsNullOrWhiteSpace(effectiveDisplayName))
			{
				return characterName;
			}

			return $"{effectiveDisplayName} ({characterName})";
		}

		private static string GetSocialFriendLabel(SocialFriendEntry friend)
		{
			return friend?.Label ?? string.Empty;
		}

		private static string GetSocialFriendLocation(SocialFriendEntry friend)
		{
			if (friend == null)
			{
				return string.Empty;
			}

			if (friend.IsOnline)
			{
				return friend.ZoneName ?? string.Empty;
			}

			return friend.LastPlayed == default(DateTime) ? string.Empty : friend.LastPlayed.ToString();
		}

			private static void SyncSocialOnlineFriendPackets(GamePlayer player, FriendSocialWindowState state, List<SocialFriendEntry> friends)
			{
			if (player?.Client?.Account == null)
			{
				return;
			}

				string[] onlineLabels = BuildOnlineSocialFriendLabels(friends);
				string[] onlineAccounts = BuildOnlineSocialFriendAccounts(friends);
				string[] previousLabels;
				string[] previousOnlineAccounts;
				bool hadOnlineState;
				lock (state.SyncRoot)
				{
					previousLabels = state.LastOnlineLabels;
					previousOnlineAccounts = state.LastOnlineAccounts;
					hadOnlineState = state.HasOnlineState;
					if (AreSocialLabelsEqual(previousLabels, onlineLabels)
						&& AreSocialLabelsEqual(previousOnlineAccounts, onlineAccounts))
					{
						return;
					}

					state.LastOnlineLabels = onlineLabels;
					state.LastOnlineAccounts = onlineAccounts;
					state.HasOnlineState = true;
				}

			string[] labelsToRemove = GetSocialLabelDelta(previousLabels, onlineLabels);
			if (labelsToRemove.Length > 0)
			{
				player.Out.SendRemoveFriends(labelsToRemove);
			}

			string[] labelsToAdd = GetSocialLabelDelta(onlineLabels, previousLabels);
			if (labelsToAdd.Length > 0)
			{
				player.Out.SendAddFriends(labelsToAdd);
			}

				if (hadOnlineState)
				{
					SendManualSocialOnlineMessages(player, friends, previousOnlineAccounts);
				}
			}

		private static bool AreSocialLabelsEqual(string[] leftLabels, string[] rightLabels)
		{
			if (ReferenceEquals(leftLabels, rightLabels))
			{
				return true;
			}

			if (leftLabels == null || rightLabels == null || leftLabels.Length != rightLabels.Length)
			{
				return false;
			}

			for (int i = 0; i < leftLabels.Length; i++)
			{
				if (!string.Equals(leftLabels[i], rightLabels[i], StringComparison.Ordinal))
				{
					return false;
				}
			}

			return true;
		}

		private static string[] GetSocialLabelDelta(string[] sourceLabels, string[] comparisonLabels)
		{
			if (sourceLabels == null || sourceLabels.Length == 0)
			{
				return Array.Empty<string>();
			}

			if (comparisonLabels == null || comparisonLabels.Length == 0)
			{
				return sourceLabels;
			}

			HashSet<string> comparisonSet = new HashSet<string>(comparisonLabels, StringComparer.Ordinal);
			List<string> delta = new List<string>(sourceLabels.Length);
			foreach (string label in sourceLabels)
			{
				if (!comparisonSet.Contains(label))
				{
					delta.Add(label);
				}
			}

			return delta.Count == 0 ? Array.Empty<string>() : delta.ToArray();
		}

		private static string[] BuildOnlineSocialFriendLabels(List<SocialFriendEntry> friends)
		{
			if (friends == null || friends.Count == 0)
			{
				return Array.Empty<string>();
			}

			int onlineCount = 0;
			for (int i = 0; i < friends.Count; i++)
			{
				if (friends[i] != null && friends[i].IsOnline)
				{
					onlineCount++;
				}
			}

			if (onlineCount == 0)
			{
				return Array.Empty<string>();
			}

			string[] labels = new string[onlineCount];
			int index = 0;
			for (int i = 0; i < friends.Count; i++)
			{
				SocialFriendEntry friend = friends[i];
				if (friend == null || !friend.IsOnline)
				{
					continue;
				}

				labels[index++] = friend.Label;
			}

			return labels;
		}

		private static string[] BuildOnlineSocialFriendAccounts(List<SocialFriendEntry> friends)
		{
			if (friends == null || friends.Count == 0)
			{
				return Array.Empty<string>();
			}

			int onlineCount = 0;
			for (int i = 0; i < friends.Count; i++)
			{
				SocialFriendEntry friend = friends[i];
				if (friend != null && friend.IsOnline && !string.IsNullOrWhiteSpace(friend.AccountName))
				{
					onlineCount++;
				}
			}

			if (onlineCount == 0)
			{
				return Array.Empty<string>();
			}

			string[] accountNames = new string[onlineCount];
			int index = 0;
			for (int i = 0; i < friends.Count; i++)
			{
				SocialFriendEntry friend = friends[i];
				if (friend == null || !friend.IsOnline || string.IsNullOrWhiteSpace(friend.AccountName))
				{
					continue;
				}

				accountNames[index++] = friend.AccountName;
			}

			return accountNames;
		}

			private static void SendManualSocialOnlineMessages(GamePlayer player, List<SocialFriendEntry> friends, string[] previousOnlineAccounts)
			{
				if (player == null || friends == null || friends.Count == 0)
				{
					return;
				}

			HashSet<string> previousOnlineAccountSet = previousOnlineAccounts == null || previousOnlineAccounts.Length == 0
				? null
				: new HashSet<string>(previousOnlineAccounts, StringComparer.OrdinalIgnoreCase);

			for (int i = 0; i < friends.Count; i++)
			{
				SocialFriendEntry friend = friends[i];
				if (friend == null
					|| !friend.IsOnline
					|| !friend.RequiresManualOnlineMessage
					|| string.IsNullOrWhiteSpace(friend.AccountName))
				{
					continue;
				}

				if (previousOnlineAccountSet != null && previousOnlineAccountSet.Contains(friend.AccountName))
				{
					continue;
				}

				player.Out.SendMessage(
					$"Your friend {friend.Label} entered the game.",
					eChatType.CT_System,
					eChatLoc.CL_SystemWindow);
			}
		}

		private static void RefreshFriendSocialWindowForPresence(
			string recipientAccountName,
			string changedAccountName,
			DbAccount changedAccount,
			GamePlayer changedPlayer,
			bool isOnline)
		{
			string normalizedRecipientAccountName = NormalizeAccountName(recipientAccountName);
			string normalizedChangedAccountName = NormalizeAccountName(changedAccountName);
			if (string.IsNullOrWhiteSpace(normalizedRecipientAccountName)
				|| string.IsNullOrWhiteSpace(normalizedChangedAccountName))
			{
				return;
			}

			if (!FriendSocialWindowStates.TryGetValue(normalizedRecipientAccountName, out FriendSocialWindowState state)
				|| !state.IsWatching)
			{
				return;
			}

			BTPlayer recipientPlayer = GetOnlinePlayerForAccount(normalizedRecipientAccountName);
			if (recipientPlayer == null)
			{
				FriendSocialWindowStates.TryRemove(normalizedRecipientAccountName, out _);
				return;
			}

			string updatedLabel = isOnline
				? BuildSocialFriendLabel(
					NormalizeDisplayName(changedAccount?.DisplayName),
					normalizedChangedAccountName,
					changedPlayer?.Name,
					true)
				: string.Empty;
			List<string> previousLabelsToRemove = new List<string>();
			bool wasOnline = false;
			string previousLabel = string.Empty;
			List<string> updatedOnlineAccounts = new List<string>();
			List<string> updatedOnlineLabels = new List<string>();

			lock (state.SyncRoot)
			{
				string[] previousAccounts = state.LastOnlineAccounts ?? Array.Empty<string>();
				string[] previousLabels = state.LastOnlineLabels ?? Array.Empty<string>();
				for (int i = 0; i < previousAccounts.Length; i++)
				{
					string previousAccount = previousAccounts[i];
					if (string.Equals(previousAccount, normalizedChangedAccountName, StringComparison.OrdinalIgnoreCase))
					{
						wasOnline = true;
						if (i < previousLabels.Length)
						{
							previousLabel = previousLabels[i] ?? string.Empty;
						}

						if (!string.IsNullOrWhiteSpace(previousLabel)
							&& (!isOnline || !string.Equals(previousLabel, updatedLabel, StringComparison.Ordinal)))
						{
							previousLabelsToRemove.Add(previousLabel);
						}

						continue;
					}

					updatedOnlineAccounts.Add(previousAccount);
					if (i < previousLabels.Length)
					{
						updatedOnlineLabels.Add(previousLabels[i]);
					}
				}

				if (isOnline)
				{
					updatedOnlineAccounts.Add(normalizedChangedAccountName);
					updatedOnlineLabels.Add(updatedLabel);
				}

				state.LastOnlineAccounts = updatedOnlineAccounts.ToArray();
				state.LastOnlineLabels = updatedOnlineLabels.ToArray();
				state.HasOnlineState = true;
			}

			if (previousLabelsToRemove.Count > 0)
			{
				recipientPlayer.Out.SendRemoveFriends(previousLabelsToRemove.ToArray());
			}

			if (isOnline && (!wasOnline || !string.Equals(previousLabel, updatedLabel, StringComparison.Ordinal)))
			{
				recipientPlayer.Out.SendAddFriends(new[] { updatedLabel });
			}

			if (isOnline && !wasOnline)
			{
				recipientPlayer.Out.SendMessage(
					$"Your friend {updatedLabel} entered the game.",
					eChatType.CT_System,
					eChatLoc.CL_SystemWindow);
			}
		}

		private static void RefreshFriendSocialWindowFull(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return;
			}

			BTPlayer player = GetOnlinePlayerForAccount(normalizedAccountName);
			if (player == null)
			{
				FriendSocialWindowStates.TryRemove(normalizedAccountName, out _);
				return;
			}

			if (FriendSocialWindowStates.TryGetValue(normalizedAccountName, out FriendSocialWindowState state)
				&& state.IsWatching)
			{
				SendFriendSocialWindow(player);
			}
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
			string accountName,
			Dictionary<string, BTPlayer> onlinePlayersByAccount)
		{
			return recommendedAccounts
				.Where(candidate =>
					candidate != null
					&& !string.Equals(candidate.AccountName, accountName, StringComparison.OrdinalIgnoreCase)
					&& !existingFriends.Contains(candidate.AccountName))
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

		private static List<DbFriendRequest> GetPendingRequestsForAccount(string accountName, bool forceRefresh = false)
		{
			DbAccount account = GetAccount(accountName);
			if (account == null)
			{
				return new List<DbFriendRequest>();
			}

			DbFriendRequest[] requests = account.IncomingFriendRequests;
			if (forceRefresh || requests == null)
			{
				IList<DbFriendRequest> loadedRequests = GameServer.Database.SelectObjects<DbFriendRequest>(
					DB.Column("ToAccountName").IsEqualTo(NormalizeAccountName(account.Name)));
				requests = loadedRequests == null || loadedRequests.Count == 0
					? Array.Empty<DbFriendRequest>()
					: loadedRequests.ToArray();
				account.IncomingFriendRequests = requests;
			}

			if (requests.Length == 0)
			{
				return new List<DbFriendRequest>();
			}

			List<DbFriendRequest> pending = new List<DbFriendRequest>(requests.Length);
			for (int i = 0; i < requests.Length; i++)
			{
				DbFriendRequest request = requests[i];
				if (request != null && request.IsPending)
				{
					pending.Add(request);
				}
			}

			return pending;
		}

		private static DbFriendRequest FindPendingRequest(string fromAccountName, string toAccountName)
		{
			string normalizedFromAccountName = NormalizeAccountName(fromAccountName);
			string normalizedToAccountName = NormalizeAccountName(toAccountName);
			if (string.IsNullOrWhiteSpace(normalizedFromAccountName) || string.IsNullOrWhiteSpace(normalizedToAccountName))
			{
				return null;
			}

			IList<DbFriendRequest> requests = GameServer.Database.SelectObjects<DbFriendRequest>(
				DB.Column("FromAccountName").IsEqualTo(normalizedFromAccountName).And(
				DB.Column("ToAccountName").IsEqualTo(normalizedToAccountName)));
			DbFriendRequest latest = null;
			for (int i = 0; i < requests.Count; i++)
			{
				DbFriendRequest request = requests[i];
				if (request == null || !request.IsPending)
				{
					continue;
				}

				if (latest == null || request.CreatedAt > latest.CreatedAt)
				{
					latest = request;
				}
			}

			return latest;
		}

		private static DbFriendRequest FindPendingRequest(DbAccount fromAccount, string toAccountName)
		{
			if (fromAccount == null)
			{
				return null;
			}

			DbFriendRequest[] requests = fromAccount.OutgoingFriendRequests;
			if (requests == null)
			{
				return FindPendingRequest(fromAccount.Name, toAccountName);
			}

			string normalizedToAccountName = NormalizeAccountName(toAccountName);
			DbFriendRequest latest = null;
			for (int i = 0; i < requests.Length; i++)
			{
				DbFriendRequest request = requests[i];
				if (request == null
					|| !request.IsPending
					|| !string.Equals(NormalizeAccountName(request.ToAccountName), normalizedToAccountName, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				if (latest == null || request.CreatedAt > latest.CreatedAt)
				{
					latest = request;
				}
			}

			return latest;
		}

		private static DbFriendRequest FindPendingRequestById(string targetAccountName, string requestId)
		{
			if (string.IsNullOrWhiteSpace(requestId))
			{
				return null;
			}

			string normalizedRequestId = NormalizeAccountName(requestId);
			return GetPendingRequestsForAccount(targetAccountName, true)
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

			List<DbFriendRequest> pendingRequests = GetPendingRequestsForAccount(targetAccountName, true);
			for (int i = 0; i < pendingRequests.Count; i++)
			{
				DbFriendRequest request = pendingRequests[i];
				if (request != null && string.Equals(request.RequestCharacterName, normalizedIdentifier, StringComparison.OrdinalIgnoreCase))
				{
					return request;
				}
			}

			DbAccount resolvedAccount = ResolveAccountFromIdentifier(normalizedIdentifier);
			if (resolvedAccount == null)
			{
				resolvedAccount = FindAccountByDisplayName(normalizedIdentifier);
			}
			if (resolvedAccount != null)
			{
				for (int i = 0; i < pendingRequests.Count; i++)
				{
					DbFriendRequest request = pendingRequests[i];
					if (request != null
						&& string.Equals(
							NormalizeAccountName(request.FromAccountName),
							NormalizeAccountName(resolvedAccount.Name),
							StringComparison.OrdinalIgnoreCase))
					{
						return request;
					}
				}
			}

			for (int i = 0; i < pendingRequests.Count; i++)
			{
				DbFriendRequest request = pendingRequests[i];
				if (request == null)
				{
					continue;
				}

				DbAccount requesterAccount = GetAccountCached(request.FromAccountName);
				if (string.Equals(
					NormalizeDisplayName(GetEffectiveDisplayName(requesterAccount)),
					NormalizeDisplayName(normalizedIdentifier),
					StringComparison.OrdinalIgnoreCase))
				{
					return request;
				}
			}

			return null;
		}

		private static void AddFriendship(DbAccount leftAccount, DbAccount rightAccount)
		{
			EnsureFriendRow(leftAccount, rightAccount.Name);
			EnsureFriendRow(rightAccount, leftAccount.Name);
		}

		private static void RemoveFriendship(DbAccount leftAccount, DbAccount rightAccount)
		{
			DeleteFriendRow(leftAccount, rightAccount.Name);
			DeleteFriendRow(rightAccount, leftAccount.Name);
			RemoveSocialFriendSnapshot(leftAccount.Name);
			RemoveSocialFriendSnapshot(rightAccount.Name);
		}

		private static void EnsureFriendRow(DbAccount account, string friendAccountName)
		{
			string normalizedAccountName = NormalizeAccountName(account?.Name);
			string normalizedFriendAccountName = NormalizeAccountName(friendAccountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName)
				|| string.IsNullOrWhiteSpace(normalizedFriendAccountName)
				|| string.Equals(normalizedAccountName, normalizedFriendAccountName, StringComparison.OrdinalIgnoreCase))
			{
				return;
			}

			if (FindFriendRow(account, normalizedFriendAccountName) != null)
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
			AppendFriendRow(ref account.Friends, friendRow);
		}

		private static IEnumerable<string> GetFriendAccountNames(DbAccount account)
		{
			DbFriend[] friends = account?.Friends;
			if (friends == null || friends.Length == 0)
			{
				return Array.Empty<string>();
			}

			string[] friendAccountNames = new string[friends.Length];
			int index = 0;
			for (int i = 0; i < friends.Length; i++)
			{
				DbFriend friend = friends[i];
				if (friend == null)
				{
					continue;
				}

				string normalizedFriendAccountName = NormalizeAccountName(friend.FriendAccountName);
				if (string.IsNullOrWhiteSpace(normalizedFriendAccountName))
				{
					continue;
				}

				friendAccountNames[index++] = normalizedFriendAccountName;
			}

			if (index == 0)
			{
				return Array.Empty<string>();
			}

			if (index == friendAccountNames.Length)
			{
				return friendAccountNames;
			}

			string[] trimmed = new string[index];
			Array.Copy(friendAccountNames, trimmed, index);
			return trimmed;
		}

		private static DbFriend[] GetFriendRows(string accountName)
		{
			DbAccount account = GetAccount(accountName);
			return GetFriendRows(account);
		}

		private static DbFriend[] GetFriendRows(DbAccount account)
		{
			if (account == null)
			{
				return Array.Empty<DbFriend>();
			}

			DbFriend[] friends = account.Friends;
			if (friends != null)
			{
				return friends.Length == 0 ? Array.Empty<DbFriend>() : friends;
			}

			string normalizedAccountName = NormalizeAccountName(account.Name);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return Array.Empty<DbFriend>();
			}

			IList<DbFriend> loadedFriends = GameServer.Database.SelectObjects<DbFriend>(
				DB.Column("AccountName").IsEqualTo(normalizedAccountName));
			DbFriend[] loadedFriendArray = loadedFriends == null || loadedFriends.Count == 0
				? Array.Empty<DbFriend>()
				: loadedFriends.ToArray();
			account.Friends = loadedFriendArray;
			return loadedFriendArray;
		}

		public static bool AreAccountFriends(string accountName, string otherAccountName)
		{
			if (string.IsNullOrWhiteSpace(accountName) || string.IsNullOrWhiteSpace(otherAccountName))
			{
				return false;
			}

			return AreFriends(GetAccount(accountName), otherAccountName);
		}

		private static bool AreFriends(DbAccount account, string otherAccountName)
		{
			if (account == null)
			{
				return false;
			}

			string normalizedOtherAccountName = NormalizeAccountName(otherAccountName);
			return FindFriendRow(account, normalizedOtherAccountName) != null;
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

		private static DbAccount ResolveFriendRequestTarget(string identifier)
		{
			GamePlayer onlineCharacter = ClientService.Instance.GetPlayerByExactName(identifier);
			if (onlineCharacter?.Client?.Account != null)
			{
				return onlineCharacter.Client.Account;
			}

			return FindAccountByDisplayName(identifier);
		}

		private static DbAccount ResolveFriendRemovalTarget(DbAccount account, string identifier)
		{
			string normalizedIdentifier = NormalizeCharacterName(identifier);
			if (string.IsNullOrWhiteSpace(normalizedIdentifier))
			{
				return null;
			}

			DbFriend[] friendRows = GetFriendRows(account);
			if (friendRows.Length == 0)
			{
				return null;
			}

			List<string> friendAccountNames = new List<string>(friendRows.Length);
			HashSet<string> friendAccountNameSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			for (int i = 0; i < friendRows.Length; i++)
			{
				DbFriend friendRow = friendRows[i];
				string friendAccountName = NormalizeAccountName(friendRow?.FriendAccountName);
				if (!string.IsNullOrWhiteSpace(friendAccountName) && friendAccountNameSet.Add(friendAccountName))
				{
					friendAccountNames.Add(friendAccountName);
				}
			}

			if (friendAccountNames.Count == 0)
			{
				return null;
			}

			for (int i = 0; i < friendAccountNames.Count; i++)
			{
				BTPlayer onlinePlayer = GetOnlinePlayerForAccount(friendAccountNames[i]);
				if (onlinePlayer?.Client?.Account != null
					&& string.Equals(onlinePlayer.Name, normalizedIdentifier, StringComparison.OrdinalIgnoreCase))
				{
					return onlinePlayer.Client.Account;
				}
			}

			string accountInClause = BuildEscapedAccountNameInClause(friendAccountNames);
			IList<DbAccount> friendAccounts = GameServer.Database.SelectObjectsRaw<DbAccount>($"Name IN ({accountInClause})");
			for (int i = 0; i < friendAccounts.Count; i++)
			{
				DbAccount friendAccount = friendAccounts[i];
				if (friendAccount != null
					&& string.Equals(NormalizeDisplayName(friendAccount.DisplayName), NormalizeDisplayName(normalizedIdentifier), StringComparison.OrdinalIgnoreCase))
				{
					return friendAccount;
				}
			}

			IList<DbCoreCharacter> friendCharacters = GameServer.Database.SelectObjectsRaw<DbCoreCharacter>($"AccountName IN ({accountInClause})");
			Dictionary<string, DbCoreCharacter> latestCharacters = new Dictionary<string, DbCoreCharacter>(StringComparer.OrdinalIgnoreCase);
			for (int i = 0; i < friendCharacters.Count; i++)
			{
				DbCoreCharacter character = friendCharacters[i];
				if (character == null)
				{
					continue;
				}

				string characterAccountName = NormalizeAccountName(character.AccountName);
				if (string.IsNullOrWhiteSpace(characterAccountName))
				{
					continue;
				}

				if (!latestCharacters.TryGetValue(characterAccountName, out DbCoreCharacter latestCharacter)
					|| character.LastPlayed > latestCharacter.LastPlayed
					|| (character.LastPlayed == latestCharacter.LastPlayed && character.Level > latestCharacter.Level))
				{
					latestCharacters[characterAccountName] = character;
				}
			}

			foreach (KeyValuePair<string, DbCoreCharacter> pair in latestCharacters)
			{
				if (pair.Value != null
					&& string.Equals(NormalizeCharacterName(pair.Value.Name), normalizedIdentifier, StringComparison.OrdinalIgnoreCase))
				{
					for (int i = 0; i < friendAccounts.Count; i++)
					{
						if (friendAccounts[i] != null
							&& string.Equals(NormalizeAccountName(friendAccounts[i].Name), pair.Key, StringComparison.OrdinalIgnoreCase))
						{
							return friendAccounts[i];
						}
					}
				}
			}

			return null;
		}

		private static string BuildEscapedAccountNameInClause(List<string> accountNames)
		{
			List<string> escapedNames = new List<string>(accountNames?.Count ?? 0);
			if (accountNames != null)
			{
				for (int i = 0; i < accountNames.Count; i++)
				{
					escapedNames.Add($"'{GameServer.Database.Escape(accountNames[i])}'");
				}
			}

			return string.Join(", ", escapedNames);
		}

		private static string GetFriendTargetLabel(DbAccount account)
		{
			if (account == null)
			{
				return "Unknown player";
			}

			BTPlayer onlinePlayer = GetOnlinePlayerForAccount(account.Name);
			if (onlinePlayer != null && !string.IsNullOrWhiteSpace(onlinePlayer.Name))
			{
				string onlineDisplayName = GetDisplayName(account);
				if (string.IsNullOrWhiteSpace(onlineDisplayName) || string.Equals(onlineDisplayName, onlinePlayer.Name, StringComparison.OrdinalIgnoreCase))
				{
					return onlinePlayer.Name;
				}

				return $"{onlineDisplayName} ({onlinePlayer.Name})";
			}

			string displayName = GetDisplayName(account);
			if (!string.IsNullOrWhiteSpace(displayName))
			{
				return displayName;
			}

			return string.IsNullOrWhiteSpace(account.Name) ? "Unknown player" : account.Name;
		}

		private static string GetFriendNotificationLabel(DbAccount account)
		{
			if (account == null)
			{
				return "Unknown player";
			}

			string displayName = GetDisplayName(account);
			BTPlayer onlinePlayer = GetOnlinePlayerForAccount(account.Name);
			if (onlinePlayer != null && !string.IsNullOrWhiteSpace(onlinePlayer.Name))
			{
				if (string.IsNullOrWhiteSpace(displayName))
				{
					return onlinePlayer.Name;
				}

				return $"{displayName} ({onlinePlayer.Name})";
			}

			if (!string.IsNullOrWhiteSpace(displayName))
			{
				return displayName;
			}

			return string.IsNullOrWhiteSpace(account.Name) ? "Unknown player" : account.Name;
		}

		private static bool IsWatchingFriendSocialWindow(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return false;
			}

			return FriendSocialWindowStates.TryGetValue(normalizedAccountName, out FriendSocialWindowState state) && state.IsWatching;
		}

		private static DbAccount FindAccountByDisplayName(string displayName)
		{
			string normalizedDisplayName = NormalizeDisplayName(displayName);
			if (string.IsNullOrWhiteSpace(normalizedDisplayName))
			{
				return null;
			}

			string escapedDisplayName = GameServer.Database.Escape(normalizedDisplayName.ToLowerInvariant());
			return GameServer.Database
				.SelectObjectsRaw<DbAccount>($"LOWER(DisplayName) = '{escapedDisplayName}'")
				.FirstOrDefault();
		}

		private static DbFriend FindFriendRow(DbAccount account, string friendAccountName)
		{
			if (account == null)
			{
				return null;
			}

			string normalizedFriendAccountName = NormalizeAccountName(friendAccountName);
			DbFriend[] friends = account.Friends;
			if (friends != null)
			{
				for (int i = 0; i < friends.Length; i++)
				{
					DbFriend friend = friends[i];
					if (friend != null && string.Equals(NormalizeAccountName(friend.FriendAccountName), normalizedFriendAccountName, StringComparison.OrdinalIgnoreCase))
					{
						return friend;
					}
				}

				return null;
			}

			string normalizedAccountName = NormalizeAccountName(account.Name);
			if (string.IsNullOrWhiteSpace(normalizedAccountName) || string.IsNullOrWhiteSpace(normalizedFriendAccountName))
			{
				return null;
			}

			return GameServer.Database.SelectObject<DbFriend>(
				DB.Column("AccountName").IsEqualTo(normalizedAccountName).And(
				DB.Column("FriendAccountName").IsEqualTo(normalizedFriendAccountName)));
		}

		private static DbFriend FindFriendRow(string accountName, string friendAccountName)
		{
			return FindFriendRow(GetAccount(accountName), friendAccountName);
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

			DbFriend[] friends = account.Friends;
			if (friends == null || friends.Length == 0)
			{
				return null;
			}

			for (int i = 0; i < friends.Length; i++)
			{
				DbFriend friend = friends[i];
				if (friend != null && string.Equals(friend.ObjectId, friendId, StringComparison.Ordinal))
				{
					return friend;
				}
			}

			return null;
		}

		private static void AppendFriendRequest(ref DbFriendRequest[] requests, DbFriendRequest request)
		{
			if (request == null)
			{
				return;
			}

			DbFriendRequest[] existing = requests;
			if (existing == null || existing.Length == 0)
			{
				requests = new[] { request };
				return;
			}

			int length = existing.Length;
			DbFriendRequest[] updated = new DbFriendRequest[length + 1];
			Array.Copy(existing, updated, length);
			updated[length] = request;
			requests = updated;
		}

		private static void AppendFriendRow(ref DbFriend[] friends, DbFriend friendRow)
		{
			if (friendRow == null)
			{
				return;
			}

			DbFriend[] existing = friends;
			if (existing == null || existing.Length == 0)
			{
				friends = new[] { friendRow };
				return;
			}

			int length = existing.Length;
			DbFriend[] updated = new DbFriend[length + 1];
			Array.Copy(existing, updated, length);
			updated[length] = friendRow;
			friends = updated;
		}

		private static DbFriend[] RemoveFriendRowFromArray(DbFriend[] friends, string friendAccountName)
		{
			if (friends == null || friends.Length == 0)
			{
				return Array.Empty<DbFriend>();
			}

			string normalizedFriendAccountName = NormalizeAccountName(friendAccountName);
			int keepCount = 0;
			for (int i = 0; i < friends.Length; i++)
			{
				DbFriend friend = friends[i];
				if (friend != null && !string.Equals(NormalizeAccountName(friend.FriendAccountName), normalizedFriendAccountName, StringComparison.OrdinalIgnoreCase))
				{
					keepCount++;
				}
			}

			if (keepCount == friends.Length)
			{
				return friends;
			}

			if (keepCount == 0)
			{
				return Array.Empty<DbFriend>();
			}

			DbFriend[] updated = new DbFriend[keepCount];
			int index = 0;
			for (int i = 0; i < friends.Length; i++)
			{
				DbFriend friend = friends[i];
				if (friend != null && !string.Equals(NormalizeAccountName(friend.FriendAccountName), normalizedFriendAccountName, StringComparison.OrdinalIgnoreCase))
				{
					updated[index++] = friend;
				}
			}

			return updated;
		}

		private static void DeleteFriendRow(DbAccount account, string friendAccountName)
		{
			DbFriend existingFriend = FindFriendRow(account, friendAccountName);
			if (existingFriend != null)
			{
				GameServer.Database.DeleteObject(existingFriend);
				account.Friends = RemoveFriendRowFromArray(account.Friends, friendAccountName);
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
			if (account == null)
			{
				return null;
			}

			DbCoreCharacter[] characters = account.Characters;
			if (characters == null)
			{
				string normalizedAccountName = NormalizeAccountName(account.Name);
				if (string.IsNullOrWhiteSpace(normalizedAccountName))
				{
					return null;
				}

				IList<DbCoreCharacter> loadedCharacters = GameServer.Database.SelectObjects<DbCoreCharacter>(
					DB.Column("AccountName").IsEqualTo(normalizedAccountName));
				characters = loadedCharacters == null || loadedCharacters.Count == 0
					? Array.Empty<DbCoreCharacter>()
					: loadedCharacters.ToArray();
				account.Characters = characters;
			}

			if (characters.Length == 0)
			{
				return null;
			}

			DbCoreCharacter latest = null;
			for (int i = 0; i < characters.Length; i++)
			{
				DbCoreCharacter character = characters[i];
				if (character == null)
				{
					continue;
				}

				if (latest == null
					|| character.LastPlayed > latest.LastPlayed
					|| (character.LastPlayed == latest.LastPlayed && character.Level > latest.Level))
				{
					latest = character;
				}
			}

			return latest;
		}

		private static BTPlayer GetOnlinePlayerForAccount(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return null;
			}

			foreach (GamePlayer player in ClientService.Instance.GetPlayers())
			{
				BTPlayer btPlayer = player as BTPlayer;
				if (btPlayer?.Client?.Account == null)
				{
					continue;
				}

				if (string.Equals(NormalizeAccountName(btPlayer.Client.Account.Name), normalizedAccountName, StringComparison.OrdinalIgnoreCase))
				{
					return btPlayer;
				}
			}

			return null;
		}

		private static Dictionary<string, BTPlayer> GetOnlinePlayersByAccount()
		{
			Dictionary<string, BTPlayer> onlinePlayers = new Dictionary<string, BTPlayer>(StringComparer.OrdinalIgnoreCase);
			foreach (GamePlayer player in ClientService.Instance.GetPlayers())
			{
				BTPlayer btPlayer = player as BTPlayer;
				if (btPlayer?.Client?.Account == null)
				{
					continue;
				}

				string normalizedAccountName = NormalizeAccountName(btPlayer.Client.Account.Name);
				if (string.IsNullOrWhiteSpace(normalizedAccountName) || onlinePlayers.ContainsKey(normalizedAccountName))
				{
					continue;
				}

				onlinePlayers.Add(normalizedAccountName, btPlayer);
			}

			return onlinePlayers;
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

		private static void PushFriendGraphUpdate(string accountName, FriendGraphUpdateMessage message)
		{
			BlackthornWebSocket.PushFriendGraphUpdate(accountName, message);
		}

		private static void NotifyIncomingRequest(string targetAccountName, DbFriendRequest request, DbAccount requesterAccount)
		{
			InvalidateAccountHome(targetAccountName);
			PushFriendGraphUpdate(targetAccountName, new FriendGraphUpdateMessage
			{
				AccountName = targetAccountName,
				Operation = "friend_request_added",
				FriendAccountName = requesterAccount?.Name,
				Request = BuildFriendGraphRequest(request, requesterAccount)
			});

			BTPlayer targetPlayer = GetOnlinePlayerForAccount(targetAccountName);
			if (targetPlayer == null)
			{
				return;
			}

			targetPlayer.Out.SendMessage(
				$"{GetFriendNotificationLabel(requesterAccount)} sent you a friend request. Use /friend accept {request.RequestCharacterName} or /friend decline {request.RequestCharacterName}.",
				eChatType.CT_System,
				eChatLoc.CL_SystemWindow);
		}

		private static void NotifyAccepted(
			DbAccount targetAccount,
			DbAccount requesterAccount,
			DbFriendRequest request,
			bool notifyTargetLauncher,
			out FriendGraphUpdateMessage targetUpdate)
		{
			targetUpdate = BuildFriendAddedUpdate(
				targetAccount,
				requesterAccount,
				request,
				$"You are now friends with {GetFriendNotificationLabel(requesterAccount)}.");

			InvalidateAccountHome(targetAccount.Name);
			InvalidateAccountHome(requesterAccount.Name);
			if (notifyTargetLauncher)
			{
				PushFriendGraphUpdate(targetAccount.Name, targetUpdate);
			}

			PushFriendGraphUpdate(
				requesterAccount.Name,
				BuildFriendAddedUpdate(
					requesterAccount,
					targetAccount,
					request,
					$"You are now friends with {GetFriendNotificationLabel(targetAccount)}."));

			BTPlayer requesterPlayer = GetOnlinePlayerForAccount(requesterAccount.Name);
			if (requesterPlayer != null)
			{
				requesterPlayer.Out.SendMessage($"{GetFriendNotificationLabel(targetAccount)} accepted your friend request.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private static void NotifyDeclined(string targetAccountName, string requesterAccountName)
		{
			DbAccount targetAccount = GetAccount(targetAccountName);
			BTPlayer requesterPlayer = GetOnlinePlayerForAccount(requesterAccountName);
			if (requesterPlayer != null)
			{
				requesterPlayer.Out.SendMessage($"{GetFriendTargetLabel(targetAccount)} declined your friend request.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		private static FriendGraphUpdateMessage BuildFriendAddedUpdate(
			DbAccount viewerAccount,
			DbAccount friendAccount,
			DbFriendRequest request,
			string activityMessage)
		{
			DbFriend friendRow = FindFriendRow(viewerAccount, friendAccount?.Name);
			return new FriendGraphUpdateMessage
			{
				AccountName = viewerAccount?.Name,
				Operation = "friend_added",
				FriendAccountName = friendAccount?.Name,
				Friend = BuildFriendGraphFriend(friendAccount, friendRow == null ? null : friendRow.Id.ToString()),
				Request = BuildFriendGraphRequest(request, request == null ? null : friendAccount),
				Activity = BuildFriendGraphActivity(friendAccount, "friendship", activityMessage, DateTime.UtcNow)
			};
		}

		private static FriendGraphFriendMessage BuildFriendGraphFriend(DbAccount account, string friendId)
		{
			if (account == null)
			{
				return null;
			}

			BTPlayer onlinePlayer = GetOnlinePlayerForAccount(account.Name);
			DbCoreCharacter latestCharacter = onlinePlayer?.DBCharacter ?? GetLatestCharacter(account);
			bool privacyMode = IsPrivacyModeEnabled(account);
			string characterName = onlinePlayer?.Name ?? latestCharacter?.Name ?? string.Empty;
			string className = onlinePlayer?.CharacterClass?.Name ?? GetClassName(latestCharacter?.Class ?? 0);
			int classId = onlinePlayer?.CharacterClass?.ID ?? latestCharacter?.Class ?? 0;
			int level = onlinePlayer?.Level ?? latestCharacter?.Level ?? 0;
			string zoneName = GetLauncherZoneName(onlinePlayer?.CurrentZone);
			DateTime lastPlayed = latestCharacter?.LastPlayed ?? default(DateTime);

			if (privacyMode)
			{
				characterName = string.Empty;
				className = string.Empty;
				classId = 0;
				level = 0;
				zoneName = string.Empty;
				lastPlayed = default(DateTime);
			}

			string cardSubtitle = privacyMode
				? onlinePlayer != null ? "Online" : "Offline"
				: onlinePlayer != null
					? $"{characterName} · {className} · {zoneName}"
					: !string.IsNullOrWhiteSpace(characterName)
						? $"Last seen on {characterName} · {className}"
						: "No recent character information.";

			return new FriendGraphFriendMessage
			{
				FriendId = friendId,
				AccountName = account.Name,
				DisplayName = GetEffectiveDisplayName(account),
				IsFavorite = false,
				IsOnline = onlinePlayer != null,
				PrivacyMode = privacyMode,
				CharacterName = characterName,
				ZoneName = zoneName,
				ClassName = className,
				ClassId = classId,
				Level = level,
				LastPlayed = lastPlayed,
				CardSubtitle = cardSubtitle,
				Status = new FriendPresenceStatusMessage
				{
					Text = NormalizeStatusText(account.FriendStatusText),
					UpdatedAt = account.FriendStatusUpdatedAt
				}
			};
		}

		private static FriendGraphRequestMessage BuildFriendGraphRequest(DbFriendRequest request, DbAccount requesterAccount)
		{
			if (request == null)
			{
				return null;
			}

			return new FriendGraphRequestMessage
			{
				RequestId = request.ObjectId,
				RequesterAccountName = request.FromAccountName,
				RequesterDisplayName = GetEffectiveDisplayName(requesterAccount),
				RequesterCharacterName = request.RequestCharacterName,
				CreatedAt = request.CreatedAt
			};
		}

		private static FriendGraphActivityMessage BuildFriendGraphActivity(
			DbAccount friendAccount,
			string eventType,
			string message,
			DateTime createdAt)
		{
			bool privacyMode = IsPrivacyModeEnabled(friendAccount);
			return new FriendGraphActivityMessage
			{
				FriendAccountName = friendAccount?.Name,
				FriendDisplayName = GetEffectiveDisplayName(friendAccount),
				EventType = eventType,
				Message = message,
				PrivacyMode = privacyMode,
				CharacterName = string.Empty,
				ZoneName = string.Empty,
				ClassName = string.Empty,
				CreatedAt = createdAt
			};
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
			RedisManager.AddToList(GetFriendActivityRedisKey(normalizedAccountName), json, MaxFriendActivityItems, fireAndForget: true);
			InvalidateAccountHome(normalizedAccountName);
		}

		private static List<FriendActivityDto> LoadFriendActivities(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return new List<FriendActivityDto>();
			}

			List<FriendActivityDto> activities = new List<FriendActivityDto>();
			foreach (string json in RedisManager.GetList(GetFriendActivityRedisKey(normalizedAccountName)))
			{
				FriendActivityDto activity = TryDeserializeFriendActivity(json);
				if (activity != null)
				{
					activities.Add(activity);
				}
			}

			return activities;
		}

		private static List<FriendActivityCacheEntry> LoadFriendActivityEntries(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return new List<FriendActivityCacheEntry>();
			}

			List<FriendActivityCacheEntry> activities = new List<FriendActivityCacheEntry>();
			foreach (string json in RedisManager.GetList(GetFriendActivityRedisKey(normalizedAccountName)))
			{
				FriendActivityCacheEntry activity = TryDeserializeFriendActivityEntry(json);
				if (activity != null)
				{
					activities.Add(activity);
				}
			}

			return activities;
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
			// _v2 because this moved from a plain list (no expiry) to a sorted set keyed by
			// timestamp; reusing the old key would hit a Redis WRONGTYPE error on existing data.
			return $"{NormalizeAccountName(accountName)}_recommended_friends_v2";
		}

		private static List<string> LoadRecommendedFriendAccountNames(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				return new List<string>();
			}

			long minScore = DateTimeOffset.UtcNow.AddHours(-RecommendedFriendExpiryHours).ToUnixTimeMilliseconds();

			return RedisManager.GetSortedSetByScoreDescending(GetRecommendedFriendRedisKey(normalizedAccountName), minScore, MaxRecommendedFriends)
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
			FriendSqlCharsetInfo sqlCharset = FriendSqlCompatibility.Get();
			List<QueryParameter> parameters = new List<QueryParameter>
			{
				new QueryParameter("@accountName", accountName, typeof(string))
			};

            List<string> normalizedRecommendedAccountNames = NormalizeAccountNames(recommendedAccountNames);
			string recommendedInClause = BuildInClause(
				"@recommended",
				normalizedRecommendedAccountNames,
				parameters,
				"a.`Name`",
				sqlCharset.AccountName,
				sqlCharset.AccountNameCollation);
			string recommendedCharacterInClause = BuildInClause(
				"@recommendedCharacter",
				normalizedRecommendedAccountNames,
				parameters,
				"c.`AccountName`",
				sqlCharset.CoreCharacterAccountName,
				sqlCharset.CoreCharacterAccountNameCollation);

			List<string> activityAccountNames = new List<string>();
			HashSet<string> activityAccountNameSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (activityEntries != null)
			{
				for (int i = 0; i < activityEntries.Count; i++)
				{
					string activityAccountName = NormalizeAccountName(activityEntries[i]?.friendAccountName);
					if (!string.IsNullOrWhiteSpace(activityAccountName) && activityAccountNameSet.Add(activityAccountName))
					{
						activityAccountNames.Add(activityAccountName);
					}
				}
			}
			string activityInClause = BuildInClause(
				"@activity",
				activityAccountNames,
				parameters,
				"a.`Name`",
				sqlCharset.AccountName,
				sqlCharset.AccountNameCollation);

			List<string> sqlStatements = new List<string>(5)
			{
                $@"
SELECT
	a.`Name` AS AccountName,
	a.`DisplayName`,
	a.`FriendStatusText`,
	a.`FriendStatusUpdatedAt`,
	a.`FriendPrivacyMode`,
cp.`Value` AS CharacterPage,
	a.`Mail` AS AccountMail,
	pendingEmail.`Value` AS PendingEmail,
	verifiedEmail.`Value` AS VerifiedEmailAt
FROM `Account` a
LEFT JOIN `AccountXCustomParam` cp ON cp.`Name` = a.`Name` AND cp.`KeyName` = 'CharacterPage'
LEFT JOIN `AccountXCustomParam` pendingEmail ON pendingEmail.`Name` = a.`Name` AND pendingEmail.`KeyName` = 'bt_pending_email'
LEFT JOIN `AccountXCustomParam` verifiedEmail ON verifiedEmail.`Name` = a.`Name` AND verifiedEmail.`KeyName` = 'bt_email_verified_utc'
WHERE a.`Name` = {sqlCharset.ConvertExpression("@accountName", sqlCharset.AccountName, sqlCharset.AccountNameCollation)};",

				$@"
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
	lc.`Level` AS LatestCharacterLevel,
	lc.`LastPlayed` AS LatestCharacterLastPlayed
FROM `friend` f
JOIN `Account` fa ON fa.`Name` = {sqlCharset.ConvertExpression("f.`FriendAccountName`", sqlCharset.AccountName, sqlCharset.AccountNameCollation)}
LEFT JOIN (
	SELECT ranked.`AccountName`, ranked.`Name`, ranked.`Class`, ranked.`Level`, ranked.`LastPlayed`
	FROM (
		SELECT
			c.`AccountName`,
			c.`Name`,
			c.`Class`,
			c.`Level`,
			c.`LastPlayed`,
			ROW_NUMBER() OVER (
				PARTITION BY c.`AccountName`
				ORDER BY c.`LastPlayed` DESC, c.`Level` DESC, c.`DOLCharacters_ID` DESC
			) AS CharacterRank
		FROM `DOLCharacters` c
		INNER JOIN (
			SELECT DISTINCT {sqlCharset.ConvertExpression("friendFilter.`FriendAccountName`", sqlCharset.CoreCharacterAccountName, sqlCharset.CoreCharacterAccountNameCollation)} AS FriendAccountName
			FROM `friend` friendFilter
				WHERE friendFilter.`AccountName` = {sqlCharset.ConvertExpression("@accountName", sqlCharset.FriendOwnerAccountName, sqlCharset.FriendOwnerAccountNameCollation)}
		) friendFilter ON friendFilter.`FriendAccountName` = c.`AccountName`
	) ranked
	WHERE ranked.CharacterRank = 1
) lc ON lc.`AccountName` = {sqlCharset.ConvertExpression("f.`FriendAccountName`", sqlCharset.CoreCharacterAccountName, sqlCharset.CoreCharacterAccountNameCollation)}
WHERE f.`AccountName` = {sqlCharset.ConvertExpression("@accountName", sqlCharset.FriendOwnerAccountName, sqlCharset.FriendOwnerAccountNameCollation)};

SELECT
	r.`FromAccountName` AS RequestId,
	r.`FromAccountName` AS AccountName,
	r.`RequestCharacterName`,
	r.`CreatedAt`,
	ra.`DisplayName`
FROM `friend_request` r
JOIN `Account` ra ON ra.`Name` = {sqlCharset.ConvertExpression("r.`FromAccountName`", sqlCharset.AccountName, sqlCharset.AccountNameCollation)}
WHERE r.`ToAccountName` = {sqlCharset.ConvertExpression("@accountName", sqlCharset.FriendRequestToAccountName, sqlCharset.FriendRequestToAccountNameCollation)}
	AND (r.`AcceptedAt` IS NULL OR r.`AcceptedAt` <= '0001-01-01 00:00:00')
	AND (r.`DeclinedAt` IS NULL OR r.`DeclinedAt` <= '0001-01-01 00:00:00');"
			};

			if (normalizedRecommendedAccountNames.Count > 0)
			{
				sqlStatements.Add($@"
SELECT
	a.`Name` AS AccountName,
	a.`DisplayName`,
	a.`FriendStatusText`,
	a.`FriendStatusUpdatedAt`,
	a.`FriendPrivacyMode`,
	lc.`Name` AS LatestCharacterName,
	lc.`Class` AS LatestCharacterClass,
	lc.`Level` AS LatestCharacterLevel,
	lc.`LastPlayed` AS LatestCharacterLastPlayed
FROM `Account` a
LEFT JOIN (
	SELECT ranked.`AccountName`, ranked.`Name`, ranked.`Class`, ranked.`Level`, ranked.`LastPlayed`
	FROM (
		SELECT
			c.`AccountName`,
			c.`Name`,
			c.`Class`,
			c.`Level`,
			c.`LastPlayed`,
			ROW_NUMBER() OVER (
				PARTITION BY c.`AccountName`
				ORDER BY c.`LastPlayed` DESC, c.`Level` DESC, c.`DOLCharacters_ID` DESC
			) AS CharacterRank
		FROM `DOLCharacters` c
		WHERE {recommendedCharacterInClause}
	) ranked
	WHERE ranked.CharacterRank = 1
) lc ON lc.`AccountName` = a.`Name`
WHERE {recommendedInClause}
	AND a.`Name` <> {sqlCharset.ConvertExpression("@accountName", sqlCharset.AccountName, sqlCharset.AccountNameCollation)}
	AND NOT EXISTS (
		SELECT 1 FROM `friend` f
		WHERE f.`AccountName` = {sqlCharset.ConvertExpression("@accountName", sqlCharset.FriendOwnerAccountName, sqlCharset.FriendOwnerAccountNameCollation)}
			AND f.`FriendAccountName` = {sqlCharset.ConvertExpression("a.`Name`", sqlCharset.FriendAccountName, sqlCharset.FriendAccountNameCollation)}
	)
	AND NOT EXISTS (
		SELECT 1 FROM `friend_request` r
		WHERE ((r.`FromAccountName` = {sqlCharset.ConvertExpression("@accountName", sqlCharset.FriendRequestFromAccountName, sqlCharset.FriendRequestFromAccountNameCollation)}
				AND r.`ToAccountName` = {sqlCharset.ConvertExpression("a.`Name`", sqlCharset.FriendRequestToAccountName, sqlCharset.FriendRequestToAccountNameCollation)})
			OR (r.`ToAccountName` = {sqlCharset.ConvertExpression("@accountName", sqlCharset.FriendRequestToAccountName, sqlCharset.FriendRequestToAccountNameCollation)}
				AND r.`FromAccountName` = {sqlCharset.ConvertExpression("a.`Name`", sqlCharset.FriendRequestFromAccountName, sqlCharset.FriendRequestFromAccountNameCollation)}))
			AND (r.`AcceptedAt` IS NULL OR r.`AcceptedAt` <= '0001-01-01 00:00:00')
			AND (r.`DeclinedAt` IS NULL OR r.`DeclinedAt` <= '0001-01-01 00:00:00')
);");
			}

			if (activityAccountNames.Count > 0)
			{
				sqlStatements.Add($@"
SELECT
	a.`Name` AS AccountName,
	a.`DisplayName`,
	a.`FriendPrivacyMode`
FROM `Account` a
WHERE {activityInClause};");
			}

			string sql = string.Join("\n\n", sqlStatements);

			AccountHomeSqlData data = new AccountHomeSqlData();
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

				if (normalizedRecommendedAccountNames.Count > 0)
				{
					if (!reader.NextResult())
						return;

					while (reader.Read())
					{
						data.RecommendedAccounts.Add(ReadAccountProfile(reader));
					}
				}

				if (activityAccountNames.Count > 0)
				{
					if (!reader.NextResult())
						return;

					while (reader.Read())
					{
						AccountProfileSqlRow account = ReadAccountProfile(reader, false, false, true);
						if (!string.IsNullOrWhiteSpace(account.AccountName))
						{
							data.ActivityAccountsByName[account.AccountName] = account;
						}
					}
				}
			});

			data.QueryMs = MonotonicTime.NowMs - start;

			return data;
		}

		private static List<string> NormalizeAccountNames(IEnumerable<string> values)
		{
			List<string> normalizedValues = new List<string>();
			HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (values == null)
			{
				return normalizedValues;
			}

			foreach (string value in values)
			{
				string normalizedValue = NormalizeAccountName(value);
				if (!string.IsNullOrWhiteSpace(normalizedValue) && seen.Add(normalizedValue))
				{
					normalizedValues.Add(normalizedValue);
				}
			}

			return normalizedValues;
		}

		private static string BuildInClause(
			string parameterPrefix,
			List<string> values,
			List<QueryParameter> parameters,
			string columnExpression = "a.`Name`",
			string parameterCharacterSet = null,
			string parameterCollation = null)
		{
			List<string> normalizedValues = NormalizeAccountNames(values);

			if (normalizedValues.Count == 0)
			{
				return "1 = 0";
			}

			List<string> parameterNames = new List<string>();
			for (int i = 0; i < normalizedValues.Count; i++)
			{
				string parameterName = $"{parameterPrefix}{i}";
				if (string.IsNullOrWhiteSpace(parameterCharacterSet))
				{
					parameterNames.Add(parameterName);
				}
				else
				{
					string convertedParameter = $"CONVERT({parameterName} USING {parameterCharacterSet})";
					parameterNames.Add(string.IsNullOrWhiteSpace(parameterCollation)
						? convertedParameter
						: $"{convertedParameter} COLLATE {parameterCollation}");
				}
				parameters.Add(new QueryParameter(parameterName, normalizedValues[i], typeof(string)));
			}

			return $"{columnExpression} IN ({string.Join(", ", parameterNames)})";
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
				Mail = ReadString(reader, "AccountMail"),
				PendingEmail = ReadString(reader, "PendingEmail"),
				VerifiedEmailAt = ReadString(reader, "VerifiedEmailAt"),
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
				Requester = ReadAccountProfile(reader, false, false, false)
			};

			return row;
		}

		private static AccountProfileSqlRow ReadAccountProfile(
			IDataRecord reader,
			bool includeLatestCharacter = true,
			bool includeStatus = true,
			bool includePrivacyMode = true)
		{
			AccountProfileSqlRow account = new AccountProfileSqlRow();
			CopyAccountProfile(reader, account, includeLatestCharacter, includeStatus, includePrivacyMode);
			return account;
		}

		private static void CopyAccountProfile(
			IDataRecord reader,
			AccountProfileSqlRow account,
			bool includeLatestCharacter = true,
			bool includeStatus = true,
			bool includePrivacyMode = true)
		{
			account.AccountName = NormalizeAccountName(ReadString(reader, "AccountName"));
			account.DisplayName = ReadString(reader, "DisplayName");
			if (includeStatus)
			{
				account.StatusText = ReadString(reader, "FriendStatusText");
				account.StatusUpdatedAt = ReadDateTime(reader, "FriendStatusUpdatedAt");
			}
			if (includePrivacyMode)
			{
				account.PrivacyMode = ReadBool(reader, "FriendPrivacyMode");
			}
			if (!includeLatestCharacter)
			{
				return;
			}

			account.LatestCharacterName = ReadString(reader, "LatestCharacterName");
			account.LatestCharacterClass = ReadInt(reader, "LatestCharacterClass");
			account.LatestCharacterLevel = ReadInt(reader, "LatestCharacterLevel");
			account.LatestCharacterLastPlayed = ReadDateTime(reader, "LatestCharacterLastPlayed");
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

			DbAccount account = null;

            var client = ClientService.Instance.GetClientFromAccountName(accountName);
			if (client != null && client.Account != null)
            {
                account = client.Account;
                _accountLookupScope?[normalizedAccountName] = account;
                return account;
            }

			account = GameServer.Database.FindObjectByKey<DbAccount>(normalizedAccountName, true);
			_accountLookupScope?[normalizedAccountName] = account;
			return account;
        }

		private static DbAccount GetAccountForFriendMutation(string accountName)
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

			GameClient client = ClientService.Instance.GetClientFromAccountName(normalizedAccountName);
			if (client?.Account != null)
			{
				_accountLookupScope?[normalizedAccountName] = client.Account;
				return client.Account;
			}

			string escapedAccountName = GameServer.Database.Escape(normalizedAccountName);
			DbAccount account = GameServer.Database
				.SelectObjectsRaw<DbAccount>($"Name = '{escapedAccountName}'")
				.FirstOrDefault();
			_accountLookupScope?[normalizedAccountName] = account;
			return account;
		}
		private static DbAccount GetAccountCached(string accountName)
        {
            string normalizedAccountName = NormalizeAccountName(accountName);
			DbAccount account = BTCache.GetOrUpdate<DbAccount>($"account_{normalizedAccountName}", () =>
			{
				if (string.IsNullOrWhiteSpace(normalizedAccountName))
				{
					return null;
				}
                var client = ClientService.Instance.GetClientFromAccountName(accountName);
                if (client != null && client.Account != null)
                {
                    DbAccount account = client.Account;
                    return account;
                }
                return GameServer.Database.FindObjectByKey<DbAccount>(normalizedAccountName, true);
			}, 300);
			_accountLookupScope?[normalizedAccountName] = account;
			return account;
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

			return string.IsNullOrWhiteSpace(account.Name) ? "Unknown player" : account.Name;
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

			return string.IsNullOrWhiteSpace(account.AccountName) ? "Unknown player" : account.AccountName;
		}

		public static void NotifyFriendPresenceChanged(
			string accountName,
			GamePlayer knownPlayer = null,
			bool? onlineOverride = null)
		{
			using (BeginAccountLookupScope())
			{
				string normalizedAccountName = NormalizeAccountName(accountName);
				if (string.IsNullOrWhiteSpace(normalizedAccountName))
				{
					return;
				}

				BTPlayer onlinePlayer = GetOnlinePlayerForAccount(normalizedAccountName);
				GamePlayer presencePlayer = onlinePlayer ?? knownPlayer;
				bool isOnline = onlineOverride ?? (onlinePlayer != null ||
					(knownPlayer?.Client?.ClientState == GameClient.eClientState.Playing &&
					 knownPlayer.ObjectState == GameObject.eObjectState.Active));
				DbAccount account = presencePlayer?.Client?.Account ?? GetAccount(normalizedAccountName);
				if (account == null)
				{
					return;
				}

				UpdateSocialFriendSnapshot(
					normalizedAccountName,
					account,
					onlinePlayer ?? presencePlayer as BTPlayer);

				FriendPresenceUpdateMessage update = BuildFriendPresenceUpdate(
					normalizedAccountName,
					account,
					presencePlayer,
					isOnline);

				DbFriend[] friendRows = account.Friends ?? Array.Empty<DbFriend>();
				foreach (DbFriend row in friendRows)
				{
					// Keep later non-launcher reads correct without pushing a full
					// account-home payload to the launcher's connection.
					InvalidateAccountHome(row.FriendAccountName);
					BlackthornWebSocket.PushFriendPresenceUpdate(row.FriendAccountName, update);
					if (knownPlayer != null || onlineOverride.HasValue)
					{
						RefreshFriendSocialWindowForPresence(
							row.FriendAccountName,
							normalizedAccountName,
							account,
							presencePlayer,
							isOnline);
					}
					else
					{
						// Profile/privacy changes still need to update the legacy game
						// social window's offline label.
						RefreshFriendSocialWindowFull(row.FriendAccountName);
					}
				}

				InvalidateAccountHome(normalizedAccountName);
			}
		}

		private static FriendPresenceUpdateMessage BuildFriendPresenceUpdate(
			string accountName,
			DbAccount account,
			GamePlayer player,
			bool isOnline)
		{
			DbCoreCharacter latestCharacter = player?.DBCharacter ?? (!isOnline ? GetLatestCharacter(account) : null);
			string characterName = player?.Name ?? latestCharacter?.Name ?? string.Empty;
			int classId = player?.CharacterClass?.ID ?? latestCharacter?.Class ?? 0;
			int level = player?.Level ?? latestCharacter?.Level ?? 0;
			string className = player?.CharacterClass?.Name ?? GetClassName(classId);
			string zoneName = isOnline ? GetLauncherZoneName(player?.CurrentZone) : string.Empty;
			bool privacyMode = IsPrivacyModeEnabled(account);

			if (privacyMode)
			{
				characterName = string.Empty;
				zoneName = string.Empty;
				className = string.Empty;
				classId = 0;
				level = 0;
			}

			string cardSubtitle;
			if (privacyMode)
			{
				cardSubtitle = isOnline ? "Online" : "Offline";
			}
			else if (isOnline)
			{
				cardSubtitle = $"{characterName} · {className} · {zoneName}";
			}
			else if (!string.IsNullOrWhiteSpace(characterName))
			{
				cardSubtitle = $"Last seen on {characterName} · {className}";
			}
			else
			{
				cardSubtitle = "No recent character information.";
			}

			return new FriendPresenceUpdateMessage
			{
				AccountName = accountName,
				DisplayName = GetEffectiveDisplayName(account),
				IsOnline = isOnline,
				PrivacyMode = privacyMode,
				CharacterName = characterName,
				ZoneName = zoneName,
				ClassName = className,
				ClassId = classId,
				Level = level,
				CardSubtitle = cardSubtitle,
				Status = new FriendPresenceStatusMessage
				{
					Text = NormalizeStatusText(account.FriendStatusText),
					UpdatedAt = account.FriendStatusUpdatedAt,
				}
			};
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
		public DateTime lastPlayed { get; set; }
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
		public List<AccountProfileSqlRow> RecommendedAccounts { get; } = new List<AccountProfileSqlRow>();
		public Dictionary<string, AccountProfileSqlRow> ActivityAccountsByName { get; } = new Dictionary<string, AccountProfileSqlRow>(StringComparer.OrdinalIgnoreCase);
	}

	internal sealed class FriendSocialWindowState
	{
		public readonly object SyncRoot = new object();
		public volatile bool IsWatching;
		public bool HasOnlineState;
		public string[] LastOnlineLabels = Array.Empty<string>();
		public string[] LastOnlineAccounts = Array.Empty<string>();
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
		public DateTime LatestCharacterLastPlayed { get; set; }
	}

	internal sealed class AccountHomeSqlRow : AccountProfileSqlRow
	{
		public string Mail { get; set; }
		public string PendingEmail { get; set; }
		public string VerifiedEmailAt { get; set; }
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

	internal sealed class SocialFriendEntry
	{
		public string AccountName { get; set; }
		public string DisplayName { get; set; }
		public string CharacterName { get; set; }
		public string Label { get; set; }
		public string ZoneName { get; set; }
		public int Level { get; set; }
		public int ClassId { get; set; }
		public DateTime LastPlayed { get; set; }
		public bool IsOnline { get; set; }
		public bool RequiresManualOnlineMessage { get; set; }
	}

	internal sealed class SocialFriendSnapshotCacheEntry
	{
		public SocialFriendEntry Entry { get; set; }
		public long ExpiresAtMs { get; set; }
	}

	internal sealed class FriendOperationResult
	{
		public bool Success { get; private set; }
		public string Message { get; private set; }
		public FriendGraphUpdateMessage FriendUpdate { get; set; }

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
