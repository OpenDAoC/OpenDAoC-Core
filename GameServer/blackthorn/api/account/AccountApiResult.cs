using System.Collections.Generic;
using DOL.GS.API.Realtime;

namespace DOL.GS
{
	internal sealed class AccountApiResult
	{
		public bool Success { get; set; }
		public string Message { get; set; }
		public string Error { get; set; } = string.Empty;
		public AccountHomeDto AccountHome { get; set; }
		public FriendGraphUpdateMessage FriendUpdate { get; set; }
		public int CharacterPage { get; set; }
		public SocialProfileDto SocialProfile { get; set; }
		public List<SocialRecommendationDto> SocialRecommendations { get; set; }
	}
}
