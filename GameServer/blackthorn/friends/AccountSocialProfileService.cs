using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.RegularExpressions;
using DOL.Database;
using DOL.Timing;
using Newtonsoft.Json;

namespace DOL.GS
{
	internal static class AccountSocialProfileService
	{
		private const int MaxTags = 8;
		private const int MaxRecommendations = 10;
		private const int MaxCandidateRows = 200;
		private static readonly Regex TagRegex = new Regex("^[A-Za-z0-9 +&/-]{2,32}$", RegexOptions.Compiled);
		private static readonly Regex BioRegex = new Regex("^[A-Za-z0-9 .,!?'+&()/-]{0,180}$", RegexOptions.Compiled);

		public static SocialProfileDto GetProfile(string accountName)
		{
			DbAccountSocialProfile profile = LoadProfile(NormalizeAccountName(accountName));
			return ToDto(profile);
		}

		public static bool TrySaveProfile(string accountName, SocialProfileDto dto, out string error)
		{
			error = string.Empty;
			string normalizedAccountName = NormalizeAccountName(accountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName))
			{
				error = "Account not found.";
				return false;
			}

			dto ??= new SocialProfileDto();
			List<string> playStyleTags = NormalizeTags(dto.playStyleTags, out error);
			if (!string.IsNullOrWhiteSpace(error))
				return false;

			List<string> activityTags = NormalizeTags(dto.activityTags, out error);
			if (!string.IsNullOrWhiteSpace(error))
				return false;

			List<string> lookingForTags = NormalizeTags(dto.lookingForTags, out error);
			if (!string.IsNullOrWhiteSpace(error))
				return false;

			List<int> preferredRealms = NormalizeRealms(dto.preferredRealms);
			List<SocialAvailabilitySlotDto> availability = NormalizeAvailability(dto.availability, out error);
			if (!string.IsNullOrWhiteSpace(error))
				return false;

			string bio = (dto.bio ?? string.Empty).Trim();
			if (!BioRegex.IsMatch(bio))
			{
				error = "Bio can only use letters, numbers, spaces, and simple punctuation.";
				return false;
			}

			DbAccountSocialProfile profile = LoadProfile(normalizedAccountName);
			bool isNewProfile = profile == null;
			profile ??= new DbAccountSocialProfile
			{
				AccountName = normalizedAccountName
			};

			profile.IsDiscoverable = dto.isDiscoverable;
			profile.TimezoneId = string.IsNullOrWhiteSpace(dto.timezoneId) ? "UTC" : dto.timezoneId.Trim();
			profile.Bio = bio;
			profile.PrimaryRealm = dto.primaryRealm is >= 1 and <= 3 ? dto.primaryRealm : 0;
			profile.PreferredRealmsJson = JsonConvert.SerializeObject(preferredRealms);
			profile.PlayStyleTagsJson = JsonConvert.SerializeObject(playStyleTags);
			profile.ActivityTagsJson = JsonConvert.SerializeObject(activityTags);
			profile.LookingForTagsJson = JsonConvert.SerializeObject(lookingForTags);
			profile.AvailabilityJson = JsonConvert.SerializeObject(availability);
			profile.UpdatedAt = DateTime.UtcNow;

			if (isNewProfile)
				GameServer.Database.AddObject(profile);
			else
				GameServer.Database.SaveObject(profile);

			//AccountFriendService.InvalidateAccountHomeForSocialProfile(normalizedAccountName);
			return true;
		}

		public static bool TryDismissRecommendation(string accountName, string dismissedAccountName, out string error)
		{
			error = string.Empty;
			string normalizedAccountName = NormalizeAccountName(accountName);
			string normalizedDismissed = NormalizeAccountName(dismissedAccountName);
			if (string.IsNullOrWhiteSpace(normalizedAccountName) || string.IsNullOrWhiteSpace(normalizedDismissed))
			{
				error = "Recommendation not found.";
				return false;
			}

			DbAccountSocialRecommendationDismissal existing = GameServer.Database.SelectObject<DbAccountSocialRecommendationDismissal>(
				DB.Column("AccountName").IsEqualTo(normalizedAccountName)
					.And(DB.Column("DismissedAccountName").IsEqualTo(normalizedDismissed)));

			if (existing == null)
			{
				GameServer.Database.AddObject(new DbAccountSocialRecommendationDismissal
				{
					AccountName = normalizedAccountName,
					DismissedAccountName = normalizedDismissed,
					DismissedAt = DateTime.UtcNow
				});
			}
			else
			{
				existing.DismissedAt = DateTime.UtcNow;
				GameServer.Database.SaveObject(existing);
			}

		//	AccountFriendService.InvalidateAccountHomeForSocialProfile(normalizedAccountName);
			return true;
		}

		public static List<SocialRecommendationDto> GetRecommendations(string accountName)
		{
			string normalizedAccountName = NormalizeAccountName(accountName);
			SocialProfileDto sourceProfile = GetProfile(normalizedAccountName);
			if (sourceProfile == null || !sourceProfile.isDiscoverable)
				return new List<SocialRecommendationDto>();

			long start = MonotonicTime.NowMs;
			SocialRecommendationSqlData data = LoadRecommendationSqlData(normalizedAccountName);
			HashSet<string> onlineAccounts = GetOnlineAccountNames();

			List<SocialRecommendationDto> recommendations = data.Candidates
				.Select(candidate => ScoreCandidate(sourceProfile, candidate, onlineAccounts.Contains(candidate.accountName)))
				.Where(candidate => candidate != null && candidate.matchScore > 0)
				.OrderByDescending(candidate => candidate.isOnline)
				.ThenByDescending(candidate => candidate.matchScore)
				.ThenBy(candidate => candidate.displayName, StringComparer.OrdinalIgnoreCase)
				.Take(MaxRecommendations)
				.ToList();


			return recommendations;
		}

		private static SocialRecommendationDto ScoreCandidate(SocialProfileDto source, SocialRecommendationCandidateDto candidate, bool isOnline)
		{
			int sharedPlayStyles = CountShared(source.playStyleTags, candidate.socialProfile.playStyleTags);
			int sharedActivities = CountShared(source.activityTags, candidate.socialProfile.activityTags);
			int sharedLookingFor = CountShared(source.lookingForTags, candidate.socialProfile.lookingForTags);
			int availabilityOverlap = CountAvailabilityOverlap(source.availability, candidate.socialProfile.availability);
			bool realmMatch = HasRealmOverlap(source, candidate.socialProfile);

			int score = Math.Min(35, availabilityOverlap * 7)
				+ Math.Min(20, sharedPlayStyles * 7)
				+ Math.Min(20, sharedActivities * 7)
				+ Math.Min(15, sharedLookingFor * 5)
				+ (realmMatch ? 5 : 0)
				+ (isOnline ? 5 : 0);

			if (score <= 0)
				return null;

			List<string> sharedTags = source.playStyleTags
				.Concat(source.activityTags)
				.Concat(source.lookingForTags)
				.Intersect(candidate.socialProfile.playStyleTags.Concat(candidate.socialProfile.activityTags).Concat(candidate.socialProfile.lookingForTags), StringComparer.OrdinalIgnoreCase)
				.Take(5)
				.ToList();

			List<string> reasons = new List<string>();
			if (availabilityOverlap > 0)
				reasons.Add("Similar play times");
			if (sharedPlayStyles > 0)
				reasons.Add($"{sharedPlayStyles} shared play style tag{(sharedPlayStyles == 1 ? string.Empty : "s")}");
			if (sharedActivities > 0)
				reasons.Add($"{sharedActivities} shared activity tag{(sharedActivities == 1 ? string.Empty : "s")}");
			if (sharedLookingFor > 0)
				reasons.Add("Looking for similar groups");
			if (realmMatch)
				reasons.Add("Compatible realm preference");

			return new SocialRecommendationDto
			{
				accountName = candidate.accountName,
				displayName = string.IsNullOrWhiteSpace(candidate.displayName) ? candidate.accountName : candidate.displayName,
				latestCharacterName = candidate.latestCharacterName,
				latestCharacterClassId = candidate.latestCharacterClassId,
				latestCharacterClassName = GetClassName(candidate.latestCharacterClassId),
				latestCharacterLevel = candidate.latestCharacterLevel,
				bio = candidate.socialProfile.bio,
				sharedTags = sharedTags,
				reasons = reasons,
				matchScore = score,
				isOnline = isOnline
			};
		}

		private static SocialRecommendationSqlData LoadRecommendationSqlData(string accountName)
		{
			FriendSqlCharsetInfo sqlCharset = FriendSqlCompatibility.Get();
			List<QueryParameter> parameters = new List<QueryParameter>
			{
				new QueryParameter("@accountName", accountName, typeof(string)),
				new QueryParameter("@dismissedAfter", DateTime.UtcNow.AddDays(-30), typeof(DateTime)),
				new QueryParameter("@limit", MaxCandidateRows, typeof(int))
			};

			string sql = $@"
SELECT
	a.`Name` AS AccountName,
	a.`DisplayName`,
	sp.`IsDiscoverable`,
	sp.`TimezoneId`,
	sp.`Bio`,
	sp.`PrimaryRealm`,
	sp.`PreferredRealmsJson`,
	sp.`PlayStyleTagsJson`,
	sp.`ActivityTagsJson`,
	sp.`LookingForTagsJson`,
	sp.`AvailabilityJson`,
	sp.`UpdatedAt`,
	lc.`Name` AS LatestCharacterName,
	lc.`Class` AS LatestCharacterClass,
	lc.`Level` AS LatestCharacterLevel
FROM `account_social_profile` sp
JOIN `Account` a ON a.`Name` = {sqlCharset.ConvertExpression("sp.`AccountName`", sqlCharset.AccountName, sqlCharset.AccountNameCollation)}
LEFT JOIN `DOLCharacters` lc ON lc.`DOLCharacters_ID` = (
	SELECT c.`DOLCharacters_ID`
	FROM `DOLCharacters` c
	WHERE c.`AccountName` = {sqlCharset.ConvertExpression("sp.`AccountName`", sqlCharset.CoreCharacterAccountName, sqlCharset.CoreCharacterAccountNameCollation)}
	ORDER BY c.`LastPlayed` DESC, c.`Level` DESC
	LIMIT 1
)
WHERE sp.`IsDiscoverable` = 1
	AND sp.`AccountName` <> {sqlCharset.ConvertExpression("@accountName", sqlCharset.SocialProfileAccountName, sqlCharset.SocialProfileAccountNameCollation)}
	AND NOT EXISTS (
		SELECT 1 FROM `friend` f
		WHERE f.`AccountName` = {sqlCharset.ConvertExpression("@accountName", sqlCharset.FriendOwnerAccountName, sqlCharset.FriendOwnerAccountNameCollation)}
			AND f.`FriendAccountName` = {sqlCharset.ConvertExpression("sp.`AccountName`", sqlCharset.FriendAccountName, sqlCharset.FriendAccountNameCollation)}
	)
	AND NOT EXISTS (
		SELECT 1 FROM `friend_request` r
		WHERE ((r.`FromAccountName` = {sqlCharset.ConvertExpression("@accountName", sqlCharset.FriendRequestFromAccountName, sqlCharset.FriendRequestFromAccountNameCollation)}
				AND r.`ToAccountName` = {sqlCharset.ConvertExpression("sp.`AccountName`", sqlCharset.FriendRequestToAccountName, sqlCharset.FriendRequestToAccountNameCollation)})
			OR (r.`ToAccountName` = {sqlCharset.ConvertExpression("@accountName", sqlCharset.FriendRequestToAccountName, sqlCharset.FriendRequestToAccountNameCollation)}
				AND r.`FromAccountName` = {sqlCharset.ConvertExpression("sp.`AccountName`", sqlCharset.FriendRequestFromAccountName, sqlCharset.FriendRequestFromAccountNameCollation)}))
			AND (r.`AcceptedAt` IS NULL OR r.`AcceptedAt` <= '0001-01-01 00:00:00')
			AND (r.`DeclinedAt` IS NULL OR r.`DeclinedAt` <= '0001-01-01 00:00:00')
	)
	AND NOT EXISTS (
		SELECT 1 FROM `account_social_recommendation_dismissal` d
		WHERE d.`AccountName` = {sqlCharset.ConvertExpression("@accountName", sqlCharset.SocialDismissalAccountName, sqlCharset.SocialDismissalAccountNameCollation)}
			AND d.`DismissedAccountName` = {sqlCharset.ConvertExpression("sp.`AccountName`", sqlCharset.SocialDismissedAccountName, sqlCharset.SocialDismissedAccountNameCollation)}
			AND d.`DismissedAt` >= @dismissedAfter
	)
ORDER BY sp.`UpdatedAt` DESC
LIMIT @limit;";

			SocialRecommendationSqlData data = new SocialRecommendationSqlData();
			GameServer.Database.ExecuteReader(sql, parameters, reader =>
			{
				while (reader.Read())
				{
					data.Candidates.Add(ReadCandidate(reader));
				}
			});

			return data;
		}

		private static SocialRecommendationCandidateDto ReadCandidate(IDataRecord reader)
		{
			return new SocialRecommendationCandidateDto
			{
				accountName = NormalizeAccountName(ReadString(reader, "AccountName")),
				displayName = ReadString(reader, "DisplayName"),
				latestCharacterName = ReadString(reader, "LatestCharacterName"),
				latestCharacterClassId = ReadInt(reader, "LatestCharacterClass"),
				latestCharacterLevel = ReadInt(reader, "LatestCharacterLevel"),
				socialProfile = ReadProfileDto(reader)
			};
		}

		private static DbAccountSocialProfile LoadProfile(string accountName)
		{
			if (string.IsNullOrWhiteSpace(accountName))
				return null;

			return GameServer.Database.SelectObject<DbAccountSocialProfile>(DB.Column("AccountName").IsEqualTo(accountName));
		}

		private static SocialProfileDto ToDto(DbAccountSocialProfile profile)
		{
			if (profile == null)
				return new SocialProfileDto();

			return new SocialProfileDto
			{
				isDiscoverable = profile.IsDiscoverable,
				timezoneId = string.IsNullOrWhiteSpace(profile.TimezoneId) ? "UTC" : profile.TimezoneId,
				bio = profile.Bio ?? string.Empty,
				primaryRealm = profile.PrimaryRealm,
				preferredRealms = Deserialize<List<int>>(profile.PreferredRealmsJson) ?? new List<int>(),
				playStyleTags = Deserialize<List<string>>(profile.PlayStyleTagsJson) ?? new List<string>(),
				activityTags = Deserialize<List<string>>(profile.ActivityTagsJson) ?? new List<string>(),
				lookingForTags = Deserialize<List<string>>(profile.LookingForTagsJson) ?? new List<string>(),
				availability = Deserialize<List<SocialAvailabilitySlotDto>>(profile.AvailabilityJson) ?? new List<SocialAvailabilitySlotDto>(),
				updatedAt = profile.UpdatedAt
			};
		}

		private static SocialProfileDto ReadProfileDto(IDataRecord reader)
		{
			return new SocialProfileDto
			{
				isDiscoverable = ReadBool(reader, "IsDiscoverable"),
				timezoneId = ReadString(reader, "TimezoneId"),
				bio = ReadString(reader, "Bio"),
				primaryRealm = ReadInt(reader, "PrimaryRealm"),
				preferredRealms = Deserialize<List<int>>(ReadString(reader, "PreferredRealmsJson")) ?? new List<int>(),
				playStyleTags = Deserialize<List<string>>(ReadString(reader, "PlayStyleTagsJson")) ?? new List<string>(),
				activityTags = Deserialize<List<string>>(ReadString(reader, "ActivityTagsJson")) ?? new List<string>(),
				lookingForTags = Deserialize<List<string>>(ReadString(reader, "LookingForTagsJson")) ?? new List<string>(),
				availability = Deserialize<List<SocialAvailabilitySlotDto>>(ReadString(reader, "AvailabilityJson")) ?? new List<SocialAvailabilitySlotDto>(),
				updatedAt = ReadDateTime(reader, "UpdatedAt")
			};
		}

		private static List<string> NormalizeTags(IEnumerable<string> tags, out string error)
		{
			error = string.Empty;
			List<string> normalized = (tags ?? Array.Empty<string>())
				.Select(tag => (tag ?? string.Empty).Trim())
				.Where(tag => !string.IsNullOrWhiteSpace(tag))
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.Take(MaxTags + 1)
				.ToList();

			if (normalized.Count > MaxTags)
			{
				error = $"Choose up to {MaxTags} tags per category.";
				return new List<string>();
			}

			if (normalized.Any(tag => !TagRegex.IsMatch(tag)))
			{
				error = "Tags can only use letters, numbers, spaces, and simple separators.";
				return new List<string>();
			}

			return normalized;
		}

		private static List<int> NormalizeRealms(IEnumerable<int> realms)
		{
			return (realms ?? Array.Empty<int>())
				.Where(realm => realm is >= 1 and <= 3)
				.Distinct()
				.ToList();
		}

		private static List<SocialAvailabilitySlotDto> NormalizeAvailability(IEnumerable<SocialAvailabilitySlotDto> slots, out string error)
		{
			error = string.Empty;
			List<SocialAvailabilitySlotDto> normalized = new List<SocialAvailabilitySlotDto>();
			foreach (SocialAvailabilitySlotDto slot in slots ?? Array.Empty<SocialAvailabilitySlotDto>())
			{
				if (slot.day < 0 || slot.day > 6 || slot.startMinute < 0 || slot.startMinute >= 1440 || slot.endMinute <= 0 || slot.endMinute > 1440 || slot.startMinute >= slot.endMinute)
				{
					error = "Play time slots must use a valid day and start/end time.";
					return new List<SocialAvailabilitySlotDto>();
				}

				normalized.Add(new SocialAvailabilitySlotDto
				{
					day = slot.day,
					startMinute = slot.startMinute,
					endMinute = slot.endMinute
				});
			}

			return normalized.Take(21).ToList();
		}

		private static int CountShared(IEnumerable<string> left, IEnumerable<string> right)
		{
			return (left ?? Array.Empty<string>()).Intersect(right ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase).Count();
		}

		private static int CountAvailabilityOverlap(IEnumerable<SocialAvailabilitySlotDto> left, IEnumerable<SocialAvailabilitySlotDto> right)
		{
			int overlap = 0;
			foreach (SocialAvailabilitySlotDto l in left ?? Array.Empty<SocialAvailabilitySlotDto>())
			{
				foreach (SocialAvailabilitySlotDto r in right ?? Array.Empty<SocialAvailabilitySlotDto>())
				{
					if (l.day == r.day && Math.Max(l.startMinute, r.startMinute) < Math.Min(l.endMinute, r.endMinute))
						overlap++;
				}
			}

			return overlap;
		}

		private static bool HasRealmOverlap(SocialProfileDto left, SocialProfileDto right)
		{
			List<int> leftRealms = (left.preferredRealms?.Count > 0 ? left.preferredRealms : new List<int> { left.primaryRealm }).Where(realm => realm > 0).ToList();
			List<int> rightRealms = (right.preferredRealms?.Count > 0 ? right.preferredRealms : new List<int> { right.primaryRealm }).Where(realm => realm > 0).ToList();
			return leftRealms.Count == 0 || rightRealms.Count == 0 || leftRealms.Intersect(rightRealms).Any();
		}

		private static HashSet<string> GetOnlineAccountNames()
		{
			return ClientService.Instance
				.GetPlayers()
				.OfType<BTPlayer>()
				.Where(player => player?.Client?.Account != null)
				.Select(player => NormalizeAccountName(player.Client.Account.Name))
				.Where(accountName => !string.IsNullOrWhiteSpace(accountName))
				.ToHashSet(StringComparer.OrdinalIgnoreCase);
		}

		private static T Deserialize<T>(string json)
		{
			if (string.IsNullOrWhiteSpace(json))
				return default(T);

			try
			{
				return JsonConvert.DeserializeObject<T>(json);
			}
			catch
			{
				return default(T);
			}
		}

		private static string NormalizeAccountName(string accountName)
		{
			return accountName?.Trim() ?? string.Empty;
		}

		private static string ReadString(IDataRecord reader, string name)
		{
			object value = reader[name];
			return value == null || value == DBNull.Value ? string.Empty : Convert.ToString(value);
		}

		private static int ReadInt(IDataRecord reader, string name)
		{
			object value = reader[name];
			return value == null || value == DBNull.Value ? 0 : Convert.ToInt32(value);
		}

		private static bool ReadBool(IDataRecord reader, string name)
		{
			object value = reader[name];
			return value != null && value != DBNull.Value && Convert.ToBoolean(value);
		}

		private static DateTime ReadDateTime(IDataRecord reader, string name)
		{
			object value = reader[name];
			return value == null || value == DBNull.Value ? default(DateTime) : Convert.ToDateTime(value);
		}

		private static string GetClassName(int classId)
		{
			return ScriptMgr.FindCharacterClass(classId)?.Name ?? string.Empty;
		}
	}

	internal sealed class SocialProfileDto
	{
		public bool isDiscoverable { get; set; }
		public string timezoneId { get; set; } = "UTC";
		public string bio { get; set; } = string.Empty;
		public int primaryRealm { get; set; }
		public List<int> preferredRealms { get; set; } = new List<int>();
		public List<string> playStyleTags { get; set; } = new List<string>();
		public List<string> activityTags { get; set; } = new List<string>();
		public List<string> lookingForTags { get; set; } = new List<string>();
		public List<SocialAvailabilitySlotDto> availability { get; set; } = new List<SocialAvailabilitySlotDto>();
		public DateTime updatedAt { get; set; }
	}

	internal sealed class SocialAvailabilitySlotDto
	{
		public int day { get; set; }
		public int startMinute { get; set; }
		public int endMinute { get; set; }
	}

	internal sealed class SocialRecommendationDto
	{
		public string accountName { get; set; }
		public string displayName { get; set; }
		public string latestCharacterName { get; set; }
		public int latestCharacterClassId { get; set; }
		public string latestCharacterClassName { get; set; }
		public int latestCharacterLevel { get; set; }
		public string bio { get; set; }
		public List<string> sharedTags { get; set; } = new List<string>();
		public List<string> reasons { get; set; } = new List<string>();
		public int matchScore { get; set; }
		public bool isOnline { get; set; }
	}

	internal sealed class SocialRecommendationCandidateDto
	{
		public string accountName { get; set; }
		public string displayName { get; set; }
		public string latestCharacterName { get; set; }
		public int latestCharacterClassId { get; set; }
		public int latestCharacterLevel { get; set; }
		public SocialProfileDto socialProfile { get; set; }
	}

	internal sealed class SocialRecommendationSqlData
	{
		public List<SocialRecommendationCandidateDto> Candidates { get; } = new List<SocialRecommendationCandidateDto>();
	}
}
