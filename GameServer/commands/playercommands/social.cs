using System;
using System.Linq;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
	[CmdAttribute(
		"&social",
		ePrivLevel.Player,
		"Manage your account social profile and find similar players.",
		"/social",
		"/social recommend",
		"/social discover on|off",
		"/social tags <tag, tag, tag>",
		"/social bio <text>")]
	public class SocialCommandHandler : AbstractCommandHandler, ICommandHandler
	{
		public void OnCommand(GameClient client, string[] args)
		{
			GamePlayer player = client.Player;
			if (player?.Client?.Account == null)
			{
				DisplayMessage(client, "You must be logged in to use social profiles.");
				return;
			}

			string accountName = player.Client.Account.Name;
			SocialProfileDto profile = AccountSocialProfileService.GetProfile(accountName);

			if (args.Length < 2)
			{
				SendProfileOverview(client, profile);
				return;
			}

			string action = args[1].ToLowerInvariant();
			if (action == "recommend")
			{
				SendRecommendations(client, accountName);
				return;
			}

			if (action == "discover")
			{
				if (args.Length < 3 || !TryParseToggle(args[2], out bool discoverable))
				{
					DisplayMessage(client, "Usage: /social discover on|off");
					return;
				}

				profile.isDiscoverable = discoverable;
				SaveAndReport(client, accountName, profile, discoverable ? "Social discovery enabled." : "Social discovery disabled.");
				return;
			}

			if (action == "tags")
			{
				if (args.Length < 3)
				{
					DisplayMessage(client, "Usage: /social tags <tag, tag, tag>");
					return;
				}

				profile.playStyleTags = string.Join(" ", args, 2, args.Length - 2)
					.Split(',')
					.Select(tag => tag.Trim())
					.Where(tag => !string.IsNullOrWhiteSpace(tag))
					.Take(8)
					.ToList();
				SaveAndReport(client, accountName, profile, "Social tags updated.");
				return;
			}

			if (action == "bio")
			{
				string bio = args.Length < 3 ? string.Empty : string.Join(" ", args, 2, args.Length - 2);
				profile.bio = bio;
				SaveAndReport(client, accountName, profile, "Social bio updated.");
				return;
			}

			DisplayMessage(client, "Usage: /social, /social recommend, /social discover on|off, /social tags <tags>, /social bio <text>");
		}

		private void SendProfileOverview(GameClient client, SocialProfileDto profile)
		{
			string[] lines =
			{
				$"Discoverable: {(profile.isDiscoverable ? "Yes" : "No")}",
				$"Bio: {(string.IsNullOrWhiteSpace(profile.bio) ? "(none)" : profile.bio)}",
				$"Tags: {(profile.playStyleTags.Count == 0 ? "(none)" : string.Join(", ", profile.playStyleTags))}",
				"Use /social discover on to appear in similar-player recommendations.",
				"Use /social recommend to view similar players."
			};

			client.Out.SendCustomTextWindow("Social Profile", lines);
		}

		private void SendRecommendations(GameClient client, string accountName)
		{
			var recommendations = AccountSocialProfileService.GetRecommendations(accountName);
			if (recommendations.Count == 0)
			{
				DisplayMessage(client, "No similar players found yet. Try adding tags and enabling discovery.");
				return;
			}

			string[] lines = recommendations
				.Select(recommendation =>
				{
					string reasons = recommendation.reasons.Count == 0 ? "similar profile" : string.Join(", ", recommendation.reasons);
					string character = string.IsNullOrWhiteSpace(recommendation.latestCharacterName)
						? string.Empty
						: $" - {recommendation.latestCharacterName} {recommendation.latestCharacterLevel} {recommendation.latestCharacterClassName}";
					return $"{recommendation.displayName}{character}: {reasons}";
				})
				.ToArray();

			client.Out.SendCustomTextWindow("Similar Players", lines);
		}

		private void SaveAndReport(GameClient client, string accountName, SocialProfileDto profile, string successMessage)
		{
			if (AccountSocialProfileService.TrySaveProfile(accountName, profile, out string error))
			{
				DisplayMessage(client, successMessage);
				client.Out.SendMessage(successMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			DisplayMessage(client, error);
		}

		private static bool TryParseToggle(string value, out bool enabled)
		{
			if (string.Equals(value, "on", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
			{
				enabled = true;
				return true;
			}

			if (string.Equals(value, "off", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
			{
				enabled = false;
				return true;
			}

			enabled = false;
			return false;
		}
	}
}
