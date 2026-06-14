using System;

namespace DOL.GS.Services
{
    public static class OpenAiRuntimeSettings
    {
        public static string ApiKey
        {
            get
            {
                string apiKey = GameServer.Instance?.Configuration?.OpenAIApiKey ?? string.Empty;
                apiKey = apiKey.Trim();
                return apiKey.Equals("fallback", StringComparison.OrdinalIgnoreCase) ? string.Empty : apiKey;
            }
        }

        public static bool QuestNarrativesEnabled =>
            GameServer.Instance?.Configuration?.OpenAIQuestNarrativesEnabled ?? false;
    }
}
