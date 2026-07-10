using System.Collections.Generic;

namespace DOL.GS
{
	internal sealed class AccountApiResult
	{
		public bool Success { get; set; }
		public string Message { get; set; }
		public string Error { get; set; } = string.Empty;
		public AccountHomeDto AccountHome { get; set; }
		public int CharacterPage { get; set; }
		public SocialProfileDto SocialProfile { get; set; }
		public List<SocialRecommendationDto> SocialRecommendations { get; set; }
	}
}
