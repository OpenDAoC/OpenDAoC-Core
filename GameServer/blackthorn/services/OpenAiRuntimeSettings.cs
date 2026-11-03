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

        /// <summary>
        /// Model used for quest narrative generation. Falls back to gpt-4o when unset so an
        /// existing serverconfig.xml without the key still gets the better model.
        /// </summary>
        public static string QuestModel
        {
            get
            {
                string model = GameServer.Instance?.Configuration?.OpenAIQuestModel ?? string.Empty;
                model = model.Trim();
                return string.IsNullOrEmpty(model) ? "gpt-4o" : model;
            }
        }
    }
}
