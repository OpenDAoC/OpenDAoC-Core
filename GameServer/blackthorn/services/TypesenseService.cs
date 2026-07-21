using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Net.Http;
using System.Text;
using log4net;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using Typesense;
using Typesense.Setup;
using DOL.Database;
using DOL.GS.Housing;

namespace DOL.GS.Services
{
    /// <summary>
    /// Service for interacting with Typesense search engine
    /// </summary>
    public class TypesenseService
    {

        //Probably should be more... private
        public static string API_KEY = "BIGB00BS4THEWIN99";

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public static readonly ITypesenseClient typesenseClient;
        private static readonly string TYPESENSE_URL;

        static TypesenseService()
        {
            log.Info("Initializing TypesenseService");

            // Get Typesense connection details from environment variables 
            var host = Environment.GetEnvironmentVariable("TYPESENSE_HOST") ?? "localhost";
            var port = Environment.GetEnvironmentVariable("TYPESENSE_PORT") ?? "8108";
            var protocol = Environment.GetEnvironmentVariable("TYPESENSE_PROTOCOL") ?? "http";

            TYPESENSE_URL = $"{protocol}://{host}:{port}";

            // Initialize Typesense client using the ServiceCollection approach
            var serviceProvider = new ServiceCollection()
                .AddTypesenseClient(config =>
                {
                    config.ApiKey = API_KEY;
                    config.Nodes = new List<Node>
                    {
                        new Node(host, port, protocol)
                    };
                })
                .BuildServiceProvider();

            typesenseClient = serviceProvider.GetService<ITypesenseClient>();
            log.Info("TypesenseService initialized successfully");
        }

        /// <summary>
        /// Gets the Typesense client instance
        /// </summary>
        public static ITypesenseClient Client => typesenseClient;

        /// <summary>
        /// Gets the Typesense URL
        /// </summary>
        public static string Url => TYPESENSE_URL;

        /// <summary>
        /// Ensures the bug reports collection exists in Typesense
        /// </summary>
        /// <param name="forceRecreate">Whether to force recreation of the collection</param>
        public static async Task EnsureBugReportsCollectionExists(bool forceRecreate = false)
        {
            try
            {
                // Check if collection exists
                if (forceRecreate)
                {
                    try
                    {
                        // Try to delete the collection if it exists
                        await typesenseClient.DeleteCollection("bugreports");
                        log.Info("Deleted existing bugreports collection in Typesense");
                    }
                    catch (Exception ex)
                    {
                        log.Info($"Collection may not exist or could not be deleted: {ex.Message}");
                    }
                    throw new Exception("Force recreation of collection");
                }
                else
                {
                    await typesenseClient.RetrieveCollection("bugreports");
                    log.Info("Bugreports collection already exists in Typesense");
                }
            }
            catch (Exception)
            {
                // Collection doesn't exist or needs to be recreated
                // Create schema with vector field for semantic search using raw JSON
                // This bypasses the client library limitations
                var schemaJson = new
                {
                    name = "bugreports",
                    fields = new object[]
                    {
                        new { name = "id", type = "string", index = true },
                        new { name = "title", type = "string", index = true },
                        new { name = "description", type = "string", index = true },
                        new { name = "timestamp", type = "int64" },
                        new { name = "user_id", type = "string" },
                        // Add vector field for semantic search
                        new {
                            name = "embedding",
                            type = "float[]",
                            num_dim = 384,  // Dimensions for sentence embeddings
                            embed = new { from = new[] { "title", "description" }, model_config = new { model_name = "ts/all-MiniLM-L12-v2" } }
                        }
                    },
                    default_sorting_field = "timestamp"
                };

                try
                {
                    // Use direct HTTP API call to create collection with vector field
                    var apiKey = TypesenseService.API_KEY;

                    var httpClient = new HttpClient();
                    var url = $"{TYPESENSE_URL}/collections";

                    var content = new StringContent(System.Text.Json.JsonSerializer.Serialize(schemaJson), Encoding.UTF8, "application/json");
                    httpClient.DefaultRequestHeaders.Add("X-TYPESENSE-API-KEY", apiKey);

                    var response = await httpClient.PostAsync(url, content);
                    var responseBody = await response.Content.ReadAsStringAsync();

                    if (response.IsSuccessStatusCode)
                    {
                        log.Info("Created bugreports collection in Typesense with vector support");
                    }
                    else
                    {
                        log.Warn($"Failed to create collection: {responseBody}");
                        // Fall back to standard schema if vector field creation fails
                        await typesenseClient.CreateCollection(new Schema
                        {
                            Name = "bugreports",
                            Fields = new List<Field>
                            {
                                new Field("title", FieldType.String) { Index = true },
                                new Field("description", FieldType.String) { Index = true },
                                new Field("timestamp", FieldType.Int64),
                                new Field("user_id", FieldType.String)
                            },
                            DefaultSortingField = "timestamp"
                        });
                        log.Info("Created bugreports collection in Typesense with standard fields");
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"Failed to create bugreports collection: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Ensures the ticket comments collection exists in Typesense
        /// </summary>
        public static async Task EnsureTicketCommentsCollectionExists()
        {
            try
            {
                // Check if collection exists
                try
                {
                    await typesenseClient.RetrieveCollection("ticketcomments");
                    log.Info("Ticketcomments collection already exists in Typesense");
                }
                catch (Exception)
                {
                    log.Info("Creating ticketcomments collection in Typesense");

                    // Create the collection
                    await typesenseClient.CreateCollection(new Schema
                    {
                        Name = "ticketcomments",
                        Fields = new List<Field>
                        {
                            new Field("id", "string", false),
                            new Field("ticket_id", "string", false),
                            new Field("owner_id", "string", false),
                            new Field("owner_name", "string", false),
                            new Field("owner_type", "string", false),
                            new Field("text", "string", false),
                            new Field("created_at", "int64", false)
                        },
                        DefaultSortingField = "created_at"
                    });

                    log.Info("Created ticketcomments collection in Typesense");
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error ensuring ticketcomments collection exists: {ex.Message}");
            }
        }

        /// <summary>
        /// Creates a document in the specified collection
        /// </summary>
        /// <param name="collectionName">Name of the collection</param>
        /// <param name="document">Document to create</param>
        public static async Task CreateDocument(string collectionName, Dictionary<string, object> document)
        {
            try
            {
                await typesenseClient.CreateDocument(collectionName, document);
                log.Info($"Document created in {collectionName} collection");
            }
            catch (Exception ex)
            {
                log.Error($"Error creating document in {collectionName}: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Retrieves comments for a ticket from Typesense
        /// </summary>
        /// <param name="ticketId">ID of the ticket</param>
        /// <returns>List of comments</returns>
        public static async Task<List<CommentData>> GetCommentsForTicket(string ticketId)
        {
            var comments = new List<CommentData>();

            try
            {
                // Get Typesense connection details
                var apiKey = TypesenseService.API_KEY;

                // Create HTTP client
                using (var httpClient = new HttpClient())
                {
                    // Set up the request
                    var url = $"{TYPESENSE_URL}/collections/ticketcomments/documents/search?q=*&filter_by=ticket_id:={ticketId}&sort_by=created_at:desc&per_page=100";
                    httpClient.DefaultRequestHeaders.Add("X-TYPESENSE-API-KEY", apiKey);

                    // Send the request
                    var response = await httpClient.GetAsync(url);
                    var responseBody = await response.Content.ReadAsStringAsync();

                    if (response.IsSuccessStatusCode)
                    {
                        // Parse the response
                        var searchResponse = JsonConvert.DeserializeObject<TypesenseCommentsResponse>(responseBody);

                        if (searchResponse?.Hits != null)
                        {
                            foreach (var hit in searchResponse.Hits)
                            {
                                var document = hit.Document;
                                comments.Add(new CommentData
                                {
                                    Id = document.Id,
                                    TicketId = document.TicketId,
                                    OwnerId = document.OwnerId,
                                    OwnerName = document.OwnerName,
                                    OwnerType = document.OwnerType,
                                    Text = document.Text,
                                    CreatedAt = document.CreatedAt
                                });
                            }
                        }
                    }
                    else
                    {
                        log.Error($"Error fetching comments from Typesense: {responseBody}");
                    }
                }
            }
            catch (Exception ex)
            {
                log.Error($"Exception fetching comments from Typesense: {ex.Message}");
            }

            return comments;
        }

        /// <summary>
        /// Retrieves all comments for a ticket from the database.
        /// The database is the source of truth; Typesense is only an index.
        /// </summary>
        public static List<CommentData> GetCommentsFromDatabase(string ticketId)
        {
            var comments = new List<CommentData>();
            if (string.IsNullOrWhiteSpace(ticketId))
                return comments;

            var storedComments = GameServer.Database.SelectObjects<DBTicketComment>(
                DB.Column("TicketID").IsEqualTo(ticketId));

            foreach (DBTicketComment comment in storedComments.OrderByDescending(comment => comment.CreatedAt))
            {
                comments.Add(new CommentData
                {
                    Id = comment.ObjectId,
                    TicketId = comment.TicketID,
                    OwnerId = comment.OwnerID,
                    OwnerName = comment.OwnerName,
                    OwnerType = comment.OwnerType,
                    Text = comment.Text,
                    CreatedAt = new DateTimeOffset(comment.CreatedAt).ToUnixTimeSeconds()
                });
            }

            return comments;
        }

        /// <summary>
        /// Converts a DBTicket to a Typesense document
        /// </summary>
        /// <param name="ticket">The ticket to convert</param>
        /// <param name="player">Optional player object to include additional player data</param>
        /// <returns>A dictionary representing the Typesense document</returns>
        public static Dictionary<string, object> ConvertTicketToTypesenseDocument(DBTicket ticket, BTPlayer player = null)
        {
            var document = new Dictionary<string, object>
        {
            { "id", ticket.ID },
            { "title", ticket.Title },
            { "description", ticket.Description },
            { "timestamp", ((DateTimeOffset)ticket.CreatedAt).ToUnixTimeSeconds() },
            { "user_id", ticket.OwnerID },
            { "category", ticket.Category }
        };

            // Add player-specific data if available
            if (player != null)
            {
                document["player_name"] = player.Name;
                document["class_id"] = player.CharacterClass?.ID ?? 0;
                document["realm_id"] = (int)player.Realm;
                document["level"] = player.Level;

                int houseNumber = HouseMgr.GetHouseNumberByPlayer(player);
                if (houseNumber > 0)
                    document["house_number"] = houseNumber;
            }

            // Add metadata fields if available
            if (!string.IsNullOrEmpty(ticket.Metadata))
            {
                try
                {
                    var metadata = DBTicketMetadata.FromJson(ticket.Metadata);
                    if (metadata != null)
                    {
                        // Add relevant metadata fields to the document if not already set by player
                        if (!document.ContainsKey("player_name") && !string.IsNullOrWhiteSpace(metadata.Name))
                            document["player_name"] = metadata.Name;

                        if (metadata.HouseNumber.HasValue)
                            document["house_number"] = metadata.HouseNumber.Value;

                        if (!document.ContainsKey("class_id"))
                            document["class_id"] = metadata.ClassID;

                        if (!document.ContainsKey("realm_id"))
                            document["realm_id"] = metadata.RealmID;

                        if (!document.ContainsKey("level"))
                            document["level"] = metadata.Level;
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"Error parsing ticket metadata: {ex.Message}");
                }
            }

            // Add category if available
            document["category"] = ticket.Category;

            // Add owner name if available
            if (!string.IsNullOrEmpty(ticket.OwnerName))
            {
                document["owner_name"] = ticket.OwnerName;
            }

            return document;
        }

        /// <summary>
        /// Updates a bug in the Typesense collection
        /// </summary>
        /// <param name="ticket">The ticket to update</param>
        /// <param name="player">Optional player object to include additional player data</param>
        public static async Task UpdateBugInTypesense(DBTicket ticket, BTPlayer player = null)
        {
            try
            {
                // Check if the bugreports collection exists
                try
                {
                    await typesenseClient.RetrieveCollection("bugreports");
                }
                catch (Exception)
                {
                    log.Error("Bugreports collection doesn't exist in Typesense");
                    return;
                }

                // Convert the ticket to a Typesense document
                var document = ConvertTicketToTypesenseDocument(ticket, player);

                try
                {
                    // Use upsert to update the document if it exists or create it if it doesn't
                    await typesenseClient.UpsertDocument("bugreports", document);
                    log.Info($"Updated bug {ticket.ID} in Typesense");
                }
                catch (Exception ex)
                {
                    log.Error($"Error updating bug in Typesense: {ex.Message}");

                    // Try to create the document if update fails
                    try
                    {
                        await typesenseClient.CreateDocument("bugreports", document);
                        log.Info($"Created bug {ticket.ID} in Typesense after update failed");
                    }
                    catch (Exception innerEx)
                    {
                        log.Error($"Error creating bug in Typesense after update failed: {innerEx.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error in UpdateBugInTypesense: {ex.Message}");
            }
        }
    }

}
