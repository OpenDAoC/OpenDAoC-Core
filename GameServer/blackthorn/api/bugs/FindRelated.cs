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

                // Create search query based on title and description
                string searchQuery;
                
                // If both title and description are provided, use both to improve search relevance
                if (!string.IsNullOrEmpty(query.title) && !string.IsNullOrEmpty(query.description))
                {
                    searchQuery = query.title + " " + query.description;
                }
                else
                {
                    // Otherwise use whichever one is available
                    searchQuery = !string.IsNullOrEmpty(query.title) ? query.title : query.description;
                }
              //  searchQuery = query.description;
                log.Info($"Search queryeyyyyydfefaefweeee: {searchQuery} title: {query.title}");
                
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
                            query_by = "description,embedding",
                           // vector_query = $"embedding:([{searchQuery}])", // This tells Typesense to convert query to vector
                            prefix = false,
                            page = 1,
                            per_page = 250,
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
                    var apiKey = Environment.GetEnvironmentVariable("TYPESENSE_API_KEY") ?? "xyz";
                    var host = Environment.GetEnvironmentVariable("TYPESENSE_HOST") ?? "localhost";
                    var port = Environment.GetEnvironmentVariable("TYPESENSE_PORT") ?? "8108";
                    var protocol = Environment.GetEnvironmentVariable("TYPESENSE_PROTOCOL") ?? "http";
                    
                    // Create HTTP request for semantic search
                    var httpClient = new HttpClient();
                    var url = $"{protocol}://{host}:{port}/multi-search";
                    url = $"{TypesenseService.Url}/multi_search";
                    var content = new StringContent(System.Text.Json.JsonSerializer.Serialize(searchRequestJson), Encoding.UTF8, "application/json");
                    httpClient.DefaultRequestHeaders.Add("X-TYPESENSE-API-KEY", apiKey);
                    
                    // Execute the request
                    var response = await httpClient.PostAsync(url, content);
                    var responseBody = await response.Content.ReadAsStringAsync();
                    var coll = await TypesenseService.typesenseClient.RetrieveCollection("bugreports");    
                    log.Info($"Got collection {coll.Name}");
                    log.Info($"Typesense API responseeee: {responseBody}");
                    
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
                var results = new List<object>();
                
                // Define minimum similarity threshold (0.0 to 1.0) - extremely low for maximum results
                double minSimilarityThreshold = 0.01; // Set very low to include almost everything
                double baselineScore = 0.005; // Extremely low baseline to allow more results
                
                // Check if we have search results
                if (searchResponse?.Hits == null || !searchResponse.Hits.Any())
                {
                    // No results found
                    log.Info("No search results found");
                    await c.Response.WriteAsJsonAsync(new { success = true, results = new List<object>() });
                    return;
                }
                
                // Debug log the raw text match scores
                log.Info($"Raw text match scores: {string.Join(", ", searchResponse.Hits.Select(h => h.TextMatch))}");
                // Find the maximum and minimum text match scores for normalization
                double maxTextMatch = 0;
                double minTextMatch = double.MaxValue;
                
                if (searchResponse.Hits.Any())
                {
                    maxTextMatch = searchResponse.Hits.Max(h => h.TextMatch);
                    minTextMatch = searchResponse.Hits.Min(h => h.TextMatch);
                    log.Info($"Max text match: {maxTextMatch}, Min text match: {minTextMatch}");
                }
                log.Info($"Got {searchResponse.Hits.Count} hits .. {query.limit}");
                
                // Since Typesense is returning large identical scores, we need to use different factors
                // to calculate meaningful similarity scores 
                
                // Create a random number generator with a fixed seed for consistent results
                Random random = new Random(query.GetHashCode());
                
                // Track the order of results for ranking-based similarity
                int resultIndex = 0;
                int totalResults = searchResponse.Hits.Count;
                
                foreach (var hit in searchResponse.Hits)
                {
                    var document = hit.Document;
                    string hitId = document.GetValueOrDefault("id", "")?.ToString() ?? "";
                    string hitTitle = document.GetValueOrDefault("title", "")?.ToString() ?? "";
                    string hitDescription = document.GetValueOrDefault("description", "")?.ToString() ?? "";
                    
                    // Calculate similarity based on multiple factors
                    double normalizedSimilarity;
                    
                    // 1. Calculate text overlap between query and result
                    string queryLower = searchQuery.ToLowerInvariant();
                    string titleLower = hitTitle.ToLowerInvariant();
                    string descriptionLower = hitDescription.ToLowerInvariant();
                    
                    // Split query into words for matching
                    string[] queryWords = queryLower.Split(new[] { ' ', ',', '.', '!', '?', ':', ';', '-', '\n', '\r', '\t' }, 
                                                           StringSplitOptions.RemoveEmptyEntries);
                    
                    // Track matching words and give more weight to description matches
                    int titleMatchingWords = 0;
                    int descriptionMatchingWords = 0;
                    int totalValidWords = 0;
                    
                    foreach (string word in queryWords)
                    {
                        if (word.Length >= 1) // Consider all words, even single characters
                        {
                            totalValidWords++;
                            
                            // Check for word in title (exact word match)
                            if (titleLower.Contains(" " + word + " ") || 
                                titleLower.StartsWith(word + " ") || 
                                titleLower.EndsWith(" " + word) || 
                                titleLower.Equals(word))
                            {
                                titleMatchingWords++;
                            }
                            
                            // Check for word in description (more lenient matching)
                            if (descriptionLower.Contains(word))
                            {
                                descriptionMatchingWords++;
                            }
                        }
                    }
                    
                    // Log matching details for debugging
                    log.Info($"Match details - Title: {titleMatchingWords}/{totalValidWords}, Description: {descriptionMatchingWords}/{totalValidWords}");
                    
                    // Calculate weighted word overlap score
                    // Title matches get 1.5x weight, description matches get 1.0x weight
                    double wordOverlapScore = 0;
                    if (totalValidWords > 0)
                    {
                        double titleScore = (double)titleMatchingWords / totalValidWords * 1.5;
                        double descriptionScore = (double)descriptionMatchingWords / totalValidWords;
                        
                        // Take the better of the two scores to avoid penalizing matches that are only in one field
                        wordOverlapScore = Math.Max(titleScore, descriptionScore);
                        
                        // Cap at 1.0
                        wordOverlapScore = Math.Min(wordOverlapScore, 1.0);
                    }
                    
                    // 2. Factor in the position in results (earlier = more relevant)
                    double positionScore = totalResults > 1 ? 
                        1.0 - ((double)resultIndex / (totalResults - 1)) * 0.3 : 1.0; // Position affects up to 30%
                    
                    // 3. Add a small random factor to break ties (up to 10%)
                    double randomFactor = random.NextDouble() * 0.1;
                    
                    // Combine all factors with weights that favor word overlap more
                    normalizedSimilarity = (wordOverlapScore * 0.8) + (positionScore * 0.15) + (randomFactor * 0.05);
                    
                    // Ensure similarity is in the 0.05 to 0.95 range (lowered minimum)
                    normalizedSimilarity = 0.05 + (normalizedSimilarity * 0.9);
                    
                    // Increment result index for next iteration
                    resultIndex++;
                    
                    // Only include results above the threshold
                    if (normalizedSimilarity >= minSimilarityThreshold)
                    {
                        // Apply a much smaller penalty for very short matches
                        if (hitTitle.Length < 10 && hitDescription.Length < 20)
                        {
                            normalizedSimilarity *= 0.95; // Only 5% penalty for very short content
                        }
                        
                        // Only include if still above threshold after adjustments
                        if (normalizedSimilarity >= minSimilarityThreshold)
                        {
                            results.Add(new
                            {
                                id = hitId,
                                title = hitTitle,
                                description = hitDescription,
                                timestamp = document.GetValueOrDefault("timestamp", 0),
                                similarity = Math.Round(normalizedSimilarity, 2) // Round to 2 decimal places
                            });
                        }
                    }
                }

                log.Info($"Found {results.Count} related bug reports for query: {searchQuery}");

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    results = results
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
