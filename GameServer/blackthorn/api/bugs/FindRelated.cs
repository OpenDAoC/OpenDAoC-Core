using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Typesense;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DOL.GS.Services;
using System.Text.RegularExpressions;



namespace DOL.GS
{
    public class FindRelated
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static async Task Handle(HttpContext c)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            try
            {

                // Deserialize the request body to FindRelatedDto
                var query = JsonConvert.DeserializeObject<FindRelatedDto>(body);
                if (query == null || (string.IsNullOrEmpty(query.title) && string.IsNullOrEmpty(query.description)))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Invalid request format or empty search query"
                    });
                    return;
                }

                string titleQuery = (query.title ?? string.Empty).Trim();
                string descriptionQuery = (query.description ?? string.Empty).Trim();
                string searchQuery = string.Join(" ", new[] { titleQuery, descriptionQuery })
                    .Trim();
                
                // Create semantic search query using direct HTTP API
                // This bypasses the client library limitations
                var searchRequestJson = new
                {
                    searches = new List<object>()
                    {
                        new
                        {
                            collection = "bugreports",
                            q = searchQuery,
                            query_by = "title,description,embedding",
                            query_by_weights = "8,4,2",
                            prefix = false,
                            page = 1,
                            per_page = Math.Clamp(query.limit * 8, 20, 80),
                            include_fields = "*",
                            exclude_fields = "embedding",
                        }
                    }
                    
                };

                // Execute semantic search using direct HTTP API
                TypesenseSearchResponse searchResponseWrapper = null;
                TypesenseSearchItem searchResponse = null;
                try
                {
                    // Get Typesense connection details 
                    var host = Environment.GetEnvironmentVariable("TYPESENSE_HOST") ?? "localhost";
                    var port = Environment.GetEnvironmentVariable("TYPESENSE_PORT") ?? "8108";
                    var protocol = Environment.GetEnvironmentVariable("TYPESENSE_PROTOCOL") ?? "http";
                    
                    // Create HTTP request for semantic search
                    var httpClient = new HttpClient();
                    var url = $"{protocol}://{host}:{port}/multi-search";
                    url = $"{TypesenseService.Url}/multi_search";
                    var content = new StringContent(System.Text.Json.JsonSerializer.Serialize(searchRequestJson), Encoding.UTF8, "application/json");
                    httpClient.DefaultRequestHeaders.Add("X-TYPESENSE-API-KEY", TypesenseService.API_KEY);
                    
                    // Execute the request
                    var response = await httpClient.PostAsync(url, content);
                    var responseBody = await response.Content.ReadAsStringAsync();
                    if (response.IsSuccessStatusCode)
                    {
                        log.Info("Successfully executed semantic search via direct API");
                        // Parse the response into our strongly-typed class
                        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                        searchResponseWrapper = System.Text.Json.JsonSerializer.Deserialize<TypesenseSearchResponse>(responseBody, options);
                        searchResponse = searchResponseWrapper.Results[0];
                        log.Info($"Found {searchResponse?.Hits?.Count ?? 0} results");
                    }
                    else
                    {
                        log.Warn($"Semantic search API call failed: {responseBody}");
                        throw new Exception("Semantic search API call failed");
                    }
                }
                catch (Exception ex)
                {
                    // If semantic search fails, fall back to traditional search
                    log.Warn($"Semantic search failed, falling back to traditional search: {ex.Message}"); 
                }

                // Extract and format the results
                var results = new List<RelatedSearchResult>();
                
                const double minSimilarityThreshold = 0.3;
                
                // Check if we have search results
                if (searchResponse?.Hits == null || !searchResponse.Hits.Any())
                {
                    // No results found
                    log.Info("No search results found");
                    await c.Response.WriteAsJsonAsync(new { success = true, results = new List<object>() });
                    return;
                }
                
                foreach (var hit in searchResponse.Hits)
                {
                    var document = hit.Document;
                    string hitId = document.GetValueOrDefault("id", "")?.ToString() ?? "";
                    string hitTitle = document.GetValueOrDefault("title", "")?.ToString() ?? "";
                    string hitDescription = document.GetValueOrDefault("description", "")?.ToString() ?? "";
                    
                    if (string.IsNullOrWhiteSpace(hitTitle) && string.IsNullOrWhiteSpace(hitDescription))
                    {
                        continue;
                    }

                    double similarity = CalculateSimilarityScore(
                        titleQuery,
                        descriptionQuery,
                        hitTitle,
                        hitDescription
                    );

                    if (similarity < minSimilarityThreshold)
                    {
                        continue;
                    }

                    results.Add(new RelatedSearchResult
                    {
                        Id = hitId,
                        Title = hitTitle,
                        Description = hitDescription,
                        Timestamp = document.GetValueOrDefault("timestamp", 0),
                        Similarity = Math.Round(similarity, 2)
                    });
                }

                var orderedResults = results
                    .OrderByDescending(r => r.Similarity)
                    .Take(Math.Clamp(query.limit, 1, 20))
                    .ToList();

                log.Info($"Found {orderedResults.Count} related bug reports for query: {searchQuery}");

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    results = orderedResults.Select(r => new
                    {
                        id = r.Id,
                        title = r.Title,
                        description = r.Description,
                        timestamp = r.Timestamp,
                        similarity = r.Similarity
                    })
                });
            }
            catch (Exception ex)
            {
                log.Error($"Error searching for related bug reports: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Failed to search for related bug reports"
                });
            }
        }

        private static double CalculateSimilarityScore(
            string queryTitle,
            string queryDescription,
            string candidateTitle,
            string candidateDescription
        )
        {
            var queryTitleTokens = Tokenize(queryTitle);
            var queryDescriptionTokens = Tokenize(queryDescription);
            var queryAllTokens = Tokenize($"{queryTitle} {queryDescription}");

            var candidateTitleTokens = Tokenize(candidateTitle);
            var candidateDescriptionTokens = Tokenize(candidateDescription);
            var candidateAllTokens = Tokenize($"{candidateTitle} {candidateDescription}");

            double titleScore = Jaccard(queryTitleTokens, candidateTitleTokens);
            double descriptionScore = Jaccard(queryDescriptionTokens, candidateDescriptionTokens);
            double overallScore = Jaccard(queryAllTokens, candidateAllTokens);

            string normalizedQueryTitle = NormalizeText(queryTitle);
            string normalizedCandidateTitle = NormalizeText(candidateTitle);
            bool titlePhraseMatch = normalizedQueryTitle.Length >= 6 &&
                normalizedCandidateTitle.Contains(normalizedQueryTitle, StringComparison.Ordinal);
            double titlePhraseBoost = titlePhraseMatch ? 0.15 : 0.0;

            double weightedScore =
                (titleScore * 0.45) +
                (descriptionScore * 0.30) +
                (overallScore * 0.25) +
                titlePhraseBoost;

            return Math.Clamp(weightedScore, 0.0, 1.0);
        }

        private static HashSet<string> Tokenize(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return new HashSet<string>();
            }

            var normalized = NormalizeText(value);
            var parts = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts
                .Where(p => p.Length >= 2)
                .ToHashSet(StringComparer.Ordinal);
        }

        private static string NormalizeText(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            string lower = value.ToLowerInvariant();
            return Regex.Replace(lower, "[^a-z0-9]+", " ").Trim();
        }

        private static double Jaccard(HashSet<string> left, HashSet<string> right)
        {
            if (left.Count == 0 || right.Count == 0)
            {
                return 0.0;
            }

            int intersection = left.Intersect(right).Count();
            int union = left.Union(right).Count();
            if (union == 0)
            {
                return 0.0;
            }

            return (double)intersection / union;
        }
    }

    public class RelatedSearchResult
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public object Timestamp { get; set; }
        public double Similarity { get; set; }
    }

    public class FindRelatedDto
    {
        public string title
        {
            get;
            set;
        }
        public string description
        {
            get;
            set;
        }
        public int limit
        {
            get;
            set;
        } = 5; // Default limit of 5 results
    }
}
