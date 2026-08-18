using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DOL.GS.Services
{
    public static class BugReportQualityService
    {
        private const string OpenAiApiUrl = "https://api.openai.com/v1/chat/completions";
        private static readonly HttpClient HttpClient = new HttpClient();
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static async Task<BugReportQualityResult> ValidateAsync(BugReportQualityRequest request)
        {
            request ??= new BugReportQualityRequest();

            string apiKey = OpenAiRuntimeSettings.ApiKey;
            if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Equals("fallback", StringComparison.OrdinalIgnoreCase))
            {
                return BuildHeuristicResult(request, "LLM review is not configured, so this was checked locally.");
            }

            try
            {
                return await ValidateWithOpenAiAsync(request, apiKey);
            }
            catch (Exception ex)
            {
                Log.Warn($"Bug report LLM validation failed, using local fallback: {ex.Message}");
                return BuildHeuristicResult(request, "LLM review is temporarily unavailable, so this was checked locally.");
            }
        }

        private static async Task<BugReportQualityResult> ValidateWithOpenAiAsync(BugReportQualityRequest request, string apiKey)
        {
            var requestBody = new
            {
                model = "gpt-4o-mini",
                messages = new[]
                {
                    new
                    {
                        role = "system",
                        content = "You review MMORPG bug reports before developers receive them. Return only JSON with hasEnoughInfo:boolean, feedback:string, missingInfo:string[], suggestions:string[]. Be concise and player-facing. Be moderately permissive: accept the report if a developer can understand the basic issue and has at least one useful clue to investigate. Only reject reports that are vague, empty, impossible to interpret, or missing both what happened and any reproduction/context clue. Treat missing screenshots, exact expected behavior, logs, or perfect step lists as suggestions, not blockers."
                    },
                    new
                    {
                        role = "user",
                        content = BuildPrompt(request)
                    }
                },
                max_tokens = 300,
                temperature = 0.1
            };

            using var message = new HttpRequestMessage(HttpMethod.Post, OpenAiApiUrl)
            {
                Content = new StringContent(JsonConvert.SerializeObject(requestBody), Encoding.UTF8, "application/json")
            };
            message.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

            LogOpenAiCall();
            using var response = await HttpClient.SendAsync(message);
            string responseContent = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"OpenAI API error: {response.StatusCode} - {responseContent}");
            }

            JObject apiResponse = JObject.Parse(responseContent);
            string content = apiResponse["choices"]?[0]?["message"]?["content"]?.ToString() ?? string.Empty;
            return ParseModelResult(content, request);
        }

        private static void LogOpenAiCall([CallerMemberName] string caller = null)
        {
            Log.Info($"OpenAI API call from {nameof(BugReportQualityService)}.{caller}");
        }

        private static string BuildPrompt(BugReportQualityRequest request)
        {
            var prompt = new StringBuilder();
            prompt.AppendLine("Evaluate whether this bug report has enough actionable information to submit.");
            prompt.AppendLine("Return JSON only.");
            prompt.AppendLine();
            prompt.AppendLine($"Title: {Limit(request.title, 300)}");
            prompt.AppendLine($"Category: {request.category}");
            prompt.AppendLine($"Screenshot count: {Math.Max(0, request.screenshotCount)}");
            prompt.AppendLine("Description:");
            prompt.AppendLine(Limit(request.description, 5000));
            return prompt.ToString();
        }

        private static BugReportQualityResult ParseModelResult(string content, BugReportQualityRequest request)
        {
            string json = ExtractJson(content);
            JObject result = JObject.Parse(json);

            bool hasEnoughInfo = result.Value<bool?>("hasEnoughInfo") ??
                                 result.Value<bool?>("hasEnoughInformation") ??
                                 result.Value<bool?>("isActionable") ??
                                 result.Value<bool?>("approved") ??
                                 false;

            var parsed = new BugReportQualityResult
            {
                hasEnoughInfo = hasEnoughInfo,
                feedback = result.Value<string>("feedback") ??
                           result.Value<string>("message") ??
                           result.Value<string>("reason") ??
                           (hasEnoughInfo
                               ? "This report has enough information to submit."
                               : "Please add a little more information before submitting."),
                missingInfo = ReadStringArray(result, "missingInfo", "missingInformation"),
                suggestions = ReadStringArray(result, "suggestions", "improvements")
            };

            if (!parsed.hasEnoughInfo && parsed.missingInfo.Count == 0 && parsed.suggestions.Count == 0)
            {
                return BuildHeuristicResult(request, parsed.feedback);
            }

            return parsed;
        }

        private static BugReportQualityResult BuildHeuristicResult(BugReportQualityRequest request, string prefix = null)
        {
            var missing = new List<string>();
            var suggestions = new List<string>();
            string title = request.title?.Trim() ?? string.Empty;
            string description = request.description?.Trim() ?? string.Empty;

            if (title.Length < 8)
            {
                missing.Add("A clear title that names the broken feature or behavior.");
            }

            if (description.Length < 40)
            {
                missing.Add("More detail about what happened and what you were doing at the time.");
            }

            bool hasReproductionHint = ContainsSection(description, "Reproduction Steps") ||
                                       CountNumberedSteps(description) >= 1 ||
                                       ContainsAny(description, "when i", "when you", "after", "while", "then", "steps", "repro", "happens when");
            bool hasContextHint = ContainsAny(description, "zone", "loc", "location", "npc", "mob", "item", "spell", "class", "quest", "character", "level", "realm", "launcher", "client");
            bool hasExpectedHint = ContainsSection(description, "Correct / Intended Behavior") ||
                                   ContainsAny(description, "should", "expected", "intended", "instead", "supposed");

            if (!hasReproductionHint && !hasContextHint)
            {
                missing.Add("At least one reproduction step or context clue, such as where it happened or what character/item/spell was involved.");
            }

            if (!hasExpectedHint)
            {
                suggestions.Add("Add what should have happened instead if it is not obvious.");
            }

            if (!hasContextHint)
            {
                suggestions.Add("Add relevant character, class, location, NPC, item, spell, or quest names if they apply.");
            }

            if (request.screenshotCount <= 0)
            {
                suggestions.Add("Attach a screenshot or log if it would make the issue easier to verify.");
            }

            bool hasEnoughInfo = missing.Count == 0;
            return new BugReportQualityResult
            {
                hasEnoughInfo = hasEnoughInfo,
                feedback = hasEnoughInfo
                    ? "This report has enough information to submit."
                    : string.IsNullOrWhiteSpace(prefix)
                        ? "Please improve the report before submitting."
                        : prefix,
                missingInfo = missing,
                suggestions = hasEnoughInfo ? suggestions.Take(2).ToList() : suggestions
            };
        }

        private static bool ContainsSection(string value, string sectionName)
        {
            return value?.IndexOf(sectionName, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool ContainsAny(string value, params string[] terms)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            return terms.Any(term => value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static int CountNumberedSteps(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return 0;
            }

            return Regex.Matches(value, @"(^|\n)\s*\d+\.", RegexOptions.Multiline).Count;
        }

        private static List<string> ReadStringArray(JObject result, params string[] names)
        {
            foreach (string name in names)
            {
                if (result[name] is JArray array)
                {
                    return array
                        .Select(token => token?.ToString()?.Trim())
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .ToList();
                }
            }

            return new List<string>();
        }

        private static string ExtractJson(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new JsonException("Model returned an empty response.");
            }

            string trimmed = value.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                trimmed = Regex.Replace(trimmed, "^```(?:json)?\\s*", "", RegexOptions.IgnoreCase).Trim();
                trimmed = Regex.Replace(trimmed, "\\s*```$", "").Trim();
            }

            int start = trimmed.IndexOf('{');
            int end = trimmed.LastIndexOf('}');
            if (start >= 0 && end > start)
            {
                return trimmed.Substring(start, end - start + 1);
            }

            return trimmed;
        }

        private static string Limit(string value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            string trimmed = value.Trim();
            return trimmed.Length <= maxLength ? trimmed : trimmed.Substring(0, maxLength);
        }
    }

    public class BugReportQualityRequest
    {
        public string title { get; set; }
        public string description { get; set; }
        public int category { get; set; }
        public int screenshotCount { get; set; }
    }

    public class BugReportQualityResult
    {
        public bool hasEnoughInfo { get; set; }
        public string feedback { get; set; }
        public List<string> missingInfo { get; set; } = new();
        public List<string> suggestions { get; set; } = new();
    }
}
