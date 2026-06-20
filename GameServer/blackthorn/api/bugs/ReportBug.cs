using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using BlackthornLauncher;
using DOL.Database;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System.Text.Json.Serialization;
using DOL.GS.Services;
using Discord.Rest;

// Classes to deserialize Typesense API responses
public class TypesenseSearchResponse
{
    [JsonPropertyName("results")]
    public List<TypesenseSearchItem> Results { get; set; }
}
public class TypesenseSearchItem
{
    [JsonPropertyName("found")]
    public int Found { get; set; }

    [JsonPropertyName("hits")]
    public List<TypesenseHit> Hits { get; set; }

    [JsonPropertyName("page")]
    public int Page { get; set; }

    [JsonPropertyName("request_params")]
    public Dictionary<string, object> RequestParams { get; set; }
}
public class TypesenseHit
{
    [JsonPropertyName("document")]
    public Dictionary<string, object> Document { get; set; }
    
    [JsonPropertyName("highlights")]
    public List<Dictionary<string, object>> Highlights { get; set; }
    
    [JsonPropertyName("text_match")]
    public double TextMatch { get; set; }
    
    [JsonPropertyName("vector_distance")]
    public double? VectorDistance { get; set; }
}

namespace DOL.GS
{
    public class ReportBug
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const int MaxScreenshotsPerTicket = 4;
        private const int MaxScreenshotDataUrlLength = 7_500_000;
        private const int MaxScreenshotBytes = 5 * 1024 * 1024;

        static ReportBug()
        {
            Console.WriteLine($"Handle ReportBug");
            log.Error($"REportBug create");
            log.Error($"REportBug done");
        }

        public static async Task EnsureBugReportsCollectionExists(bool forceRecreate = false)
        {
            await TypesenseService.EnsureBugReportsCollectionExists(forceRecreate);
        }

        /// <summary>
        /// Clones a character and their inventory items to the database with the ticket ID as the name
        /// </summary>
        /// <param name="player">The player to clone</param>
        /// <param name="ticketId">The ticket ID to use as the character name</param>
        private static void CloneCharacterForBugReport(BTPlayer player, string ticketId)
        {
            try
            {
                // 1. Clone the character
                DbCoreCharacter originalCharacter = player.DBCharacter;
                DbCoreCharacter clonedCharacter = new DbCoreCharacter
                {
                    // Use ticketId as the character name
                    Name = ticketId,
                    AccountName = originalCharacter.AccountName,
                    AccountSlot = 99, // Use a high slot number to avoid conflicts
                    CreationDate = DateTime.UtcNow,
                    LastPlayed = DateTime.UtcNow,
                    
                    // Clone character attributes
                    Race = originalCharacter.Race,
                    Gender = originalCharacter.Gender,
                    Level = originalCharacter.Level,
                    Class = originalCharacter.Class,
                    Realm = originalCharacter.Realm,
                    CreationModel = originalCharacter.CreationModel,
                    Region = originalCharacter.Region,
                    MaxEndurance = originalCharacter.MaxEndurance,
                    Health = originalCharacter.Health,
                    Mana = originalCharacter.Mana,
                    Concentration = originalCharacter.Concentration,
                    Endurance = originalCharacter.Endurance,
                    Experience = originalCharacter.Experience,
                    RealmPoints = originalCharacter.RealmPoints,
                    RealmLevel = originalCharacter.RealmLevel,
                    
                    // Stats
                    Constitution = originalCharacter.Constitution,
                    Dexterity = originalCharacter.Dexterity,
                    Strength = originalCharacter.Strength,
                    Quickness = originalCharacter.Quickness,
                    Intelligence = originalCharacter.Intelligence,
                    Piety = originalCharacter.Piety,
                    Empathy = originalCharacter.Empathy,
                    Charisma = originalCharacter.Charisma,
                    
                    // Position
                    Xpos = originalCharacter.Xpos,
                    Ypos = originalCharacter.Ypos,
                    Zpos = originalCharacter.Zpos,
                    Direction = originalCharacter.Direction,
                    
                    // Skills and abilities
                    SerializedAbilities = originalCharacter.SerializedAbilities,
                    SerializedSpecs = originalCharacter.SerializedSpecs,
                    SerializedRealmAbilities = originalCharacter.SerializedRealmAbilities,
                    SerializedCraftingSkills = originalCharacter.SerializedCraftingSkills,
                    CraftingPrimarySkill = originalCharacter.CraftingPrimarySkill,
                    
                    // Add a note to indicate this is a bug report clone
                    GuildNote = "Bug Report Clone - " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss")
                };
                
                // Save the cloned character to the database
                GameServer.Database.AddObject(clonedCharacter);
                
                // 2. Clone the inventory items
                // Get all inventory items for the original character
                var items = DOLDB<DbInventoryItem>.SelectObjects(DB.Column("OwnerID").IsEqualTo(originalCharacter.ObjectId));
                
                foreach (DbInventoryItem originalItem in items)
                {
                    // Skip items that aren't in the player's inventory (e.g., vault items)
                    if (originalItem.SlotPosition > (int)eInventorySlot.LastBackpack || 
                        originalItem.SlotPosition < (int)eInventorySlot.FirstBackpack)
                    {
                        continue;
                    }
                    
                    // Create a new inventory item with the same properties
                    DbInventoryItem clonedItem = new DbInventoryItem
                    {
                        OwnerID = clonedCharacter.ObjectId, // Set owner to the cloned character
                        OwnerLot = originalItem.OwnerLot,
                        ITemplate_Id = originalItem.ITemplate_Id,
                        UTemplate_Id = originalItem.UTemplate_Id,
                        IsCrafted = originalItem.IsCrafted,
                        IsROG = originalItem.IsROG,
                        Creator = originalItem.Creator,
                        SlotPosition = originalItem.SlotPosition,
                        Count = originalItem.Count,
                        SellPrice = originalItem.SellPrice,
                        Experience = originalItem.Experience,
                        Color = originalItem.Color,
                        Emblem = originalItem.Emblem,
                        Extension = originalItem.Extension,
                        Condition = originalItem.Condition,
                        Durability = originalItem.Durability,
                        PoisonSpellID = originalItem.PoisonSpellID,
                        PoisonMaxCharges = originalItem.PoisonMaxCharges,
                        PoisonCharges = originalItem.PoisonCharges,
                        Charges = originalItem.Charges,
                        Charges1 = originalItem.Charges1,
                        Name = originalItem.Name,
                        Object_Type = originalItem.Object_Type,
                        Model = originalItem.Model,
                        Effect = originalItem.Effect,
                        DPS_AF = originalItem.DPS_AF,
                        SPD_ABS = originalItem.SPD_ABS,
                        Hand = originalItem.Hand,
                        Type_Damage = originalItem.Type_Damage,
                        Item_Type = originalItem.Item_Type,
                        Quality = originalItem.Quality,
                        Weight = originalItem.Weight,
                        Bonus = originalItem.Bonus,
                        Level = originalItem.Level,
                        MaxCount = originalItem.MaxCount,
                        PackSize = originalItem.PackSize,
                        IsPickable = originalItem.IsPickable,
                        IsDropable = originalItem.IsDropable,
                        CanDropAsLoot = originalItem.CanDropAsLoot,
                        ClassType = originalItem.ClassType
                    };
                    
                    // Save the cloned item to the database
                    GameServer.Database.AddObject(clonedItem);
                }
                
                log.Info($"Successfully cloned character and inventory for bug report {ticketId}");
            }
            catch (Exception ex)
            {
                log.Error($"Error cloning character for bug report: {ex.Message}", ex);
            }
        }

        public static async Task Handle(HttpContext c)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            Console.WriteLine($"Handle requesteeesse");   

            string btToken = c.Request.Headers["BT"];
            string btApiKey = c.Request.Headers["BTAPI_KEY"];
            BTPlayer player = null;
            bool isAgentRequest = string.IsNullOrEmpty(btToken);

            if (!string.IsNullOrEmpty(btToken))
            {
                player = BlackthornWebSocket.GetPlayerFromToken(btToken);
                if (player == null)
                {
                    await c.Response.WriteAsJsonAsync(
                        new { success = false, error = "no player found" }
                    );
                    return;
                }
            }
            else if (string.IsNullOrEmpty(btApiKey) || btApiKey != ServerProperties.Properties.BTAPI_KEY)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            await EnsureBugReportsCollectionExists();

            try
            {
                // Deserialize the request body to ReportBugDto
                var bugReport = JsonConvert.DeserializeObject<ReportBugDto>(body);
                if (bugReport == null)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Invalid request format"
                    });
                    return;
                }
                Console.WriteLine($"Handle request 2");


                string ticketId = Guid.NewGuid().ToString().Replace("-", "");

                // Create metadata with player information
                var metadata = player != null
                    ? new DBTicketMetadata(player)
                    : new DBTicketMetadata { Name = Safe(bugReport.reporterName, "Discord") };
                metadata.Screenshots = await StoreScreenshotsAsync(bugReport.screenshots, ticketId);
                
                // Create the DBTicket object
                var dbTicket = new DBTicket
                {
                    ID = ticketId,
                    OwnerID = player?.InternalID ?? Safe(bugReport.reporterId, "discord-agent"),
                    OwnerName = player?.Name ?? Safe(bugReport.reporterName, "Discord"),
                    OwnerType = player != null ? "game" : "discord",
                    Title = bugReport.title,
                    Description = bugReport.description,
                    Type = 1,
                    Status = "Unset",
                    CreatedAt = DateTime.UtcNow,
                    Metadata = JsonConvert.SerializeObject(metadata),
                    Category = bugReport.category,
                    Priority = Math.Clamp(bugReport.priority, 0, 3),
                    DiscordThreadID = string.IsNullOrWhiteSpace(bugReport.discordThreadId)
                        ? null
                        : bugReport.discordThreadId.Trim()
                };

                // Convert the ticket to a Typesense document using the generic method
                var document = TypesenseService.ConvertTicketToTypesenseDocument(dbTicket, player);

                // Insert document into Typesense
                await TypesenseService.CreateDocument("bugreports", document);
                log.Info($"Bug report '{bugReport.title}' inserted into Typesense");

                // Get the Discord thread ID for the ticket
                if (string.IsNullOrWhiteSpace(dbTicket.DiscordThreadID))
                {
                    string threadId = await DiscordService.CreateThreadForTicket(dbTicket);
                    dbTicket.DiscordThreadID = threadId;
                }
                else if (isAgentRequest)
                {
                    await DiscordService.SendMessageToThread(
                        dbTicket.DiscordThreadID,
                        $"**Bug ticket created**\n**Title:** {dbTicket.Title}\n**ID:** {dbTicket.ID}"
                    );
                }

                bool inserted = GameServer.Database.AddObject(dbTicket);
                await TicketNotificationService.NotifyCreated(dbTicket);
                
                // Clone the character and their inventory for bug investigation
              //  CloneCharacterForBugReport(player, ticketId);
                log.Info($"Bug report '{bugReport.title}' inserted into DBTicket table "  + inserted.ToString());

            

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    bug = new
                    {
                        id = dbTicket.ID,
                        title = dbTicket.Title,
                        description = dbTicket.Description,
                        priority = dbTicket.Priority,
                        discordThreadId = dbTicket.DiscordThreadID,
                        createdAt = new DateTimeOffset(dbTicket.CreatedAt).ToUnixTimeSeconds()
                    }
                });
            }
            catch (Exception ex)
            {
                log.Error($"Error inserting bug report: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Failed to process bug report"
                });
            }
        }

        private static string Safe(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }

        private static async Task<List<string>> StoreScreenshotsAsync(List<string> screenshots, string ticketId)
        {
            var sanitized = SanitizeScreenshots(screenshots);
            if (sanitized.Count == 0)
            {
                return sanitized;
            }

            var bunnyConfig = LoadBunnyConfig();
            if (bunnyConfig == null)
            {
                return sanitized;
            }

            var storedUrls = new List<string>();
            int index = 0;
            foreach (var screenshot in sanitized)
            {
                if (!TryDecodeImageDataUrl(screenshot, out var mimeType, out var imageBytes))
                {
                    continue;
                }

                if (imageBytes.Length > MaxScreenshotBytes)
                {
                    continue;
                }

                string extension = GetExtensionFromMimeType(mimeType);
                string fileName = $"{ticketId}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{index}{extension}";
                string objectPath = $"bugs/screenshots/{DateTime.UtcNow:yyyy/MM}/{fileName}";
                index++;

                var uploadedUrl = await TryUploadToBunnyAsync(bunnyConfig, objectPath, mimeType, imageBytes);
                if (!string.IsNullOrWhiteSpace(uploadedUrl))
                {
                    storedUrls.Add(uploadedUrl);
                }
            }

            // If uploads failed for any reason, retain sanitized data URLs.
            return storedUrls.Count > 0 ? storedUrls : sanitized;
        }

        private static List<string> SanitizeScreenshots(List<string> screenshots)
        {
            if (screenshots == null || screenshots.Count == 0)
            {
                return new List<string>();
            }

            var sanitized = screenshots
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Where(s => s.Length <= MaxScreenshotDataUrlLength)
                .Where(IsAllowedImageDataUrl)
                .Distinct()
                .Take(MaxScreenshotsPerTicket)
                .ToList();

            return sanitized;
        }

        private static bool IsAllowedImageDataUrl(string value)
        {
            return Regex.IsMatch(
                value,
                @"^data:image\/(png|jpeg|jpg|webp);base64,[a-zA-Z0-9+/=]+$",
                RegexOptions.IgnoreCase
            );
        }

        private static bool TryDecodeImageDataUrl(string value, out string mimeType, out byte[] imageBytes)
        {
            mimeType = string.Empty;
            imageBytes = Array.Empty<byte>();

            var match = Regex.Match(
                value,
                @"^data:(image\/(png|jpeg|jpg|webp));base64,([a-zA-Z0-9+/=]+)$",
                RegexOptions.IgnoreCase
            );
            if (!match.Success)
            {
                return false;
            }

            mimeType = match.Groups[1].Value.ToLowerInvariant();
            string base64Data = match.Groups[4].Value;

            try
            {
                imageBytes = Convert.FromBase64String(base64Data);
                return imageBytes.Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static string GetExtensionFromMimeType(string mimeType)
        {
            return mimeType switch
            {
                "image/png" => ".png",
                "image/webp" => ".webp",
                "image/jpeg" => ".jpg",
                "image/jpg" => ".jpg",
                _ => ".img"
            };
        }

        private static BunnyStorageConfig LoadBunnyConfig()
        {
            string storageZone = Environment.GetEnvironmentVariable("BUNNY_STORAGE_ZONE");
            string storageApiKey = Environment.GetEnvironmentVariable("BUNNY_STORAGE_API_KEY");
            string cdnBaseUrl = Environment.GetEnvironmentVariable("BUNNY_CDN_BASE_URL");
            string storageRegion = Environment.GetEnvironmentVariable("BUNNY_STORAGE_REGION") ?? string.Empty;

            if (string.IsNullOrWhiteSpace(storageZone) ||
                string.IsNullOrWhiteSpace(storageApiKey) ||
                string.IsNullOrWhiteSpace(cdnBaseUrl))
            {
                return null;
            }

            return new BunnyStorageConfig
            {
                StorageZone = storageZone.Trim(),
                StorageApiKey = storageApiKey.Trim(),
                CdnBaseUrl = cdnBaseUrl.TrimEnd('/'),
                StorageRegion = storageRegion.Trim().ToLowerInvariant(),
            };
        }

        private static async Task<string> TryUploadToBunnyAsync(
            BunnyStorageConfig config,
            string objectPath,
            string mimeType,
            byte[] imageBytes
        )
        {
            try
            {
                using var httpClient = new HttpClient();
                string host = string.IsNullOrWhiteSpace(config.StorageRegion)
                    ? "storage.bunnycdn.com"
                    : $"{config.StorageRegion}.storage.bunnycdn.com";
                string uploadUrl = $"https://{host}/{config.StorageZone}/{objectPath}";

                using var req = new HttpRequestMessage(HttpMethod.Put, uploadUrl)
                {
                    Content = new ByteArrayContent(imageBytes)
                };
                req.Headers.Add("AccessKey", config.StorageApiKey);
                req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mimeType);

                var res = await httpClient.SendAsync(req);
                if (!res.IsSuccessStatusCode)
                {
                    string body = await res.Content.ReadAsStringAsync();
                    log.Warn($"Bunny screenshot upload failed ({res.StatusCode}): {body}");
                    return null;
                }

                return $"{config.CdnBaseUrl}/{objectPath}";
            }
            catch (Exception ex)
            {
                log.Warn($"Failed to upload screenshot to BunnyCDN: {ex.Message}");
                return null;
            }
        }

        private class BunnyStorageConfig
        {
            public string StorageZone { get; set; }
            public string StorageApiKey { get; set; }
            public string StorageRegion { get; set; }
            public string CdnBaseUrl { get; set; }
        }
    }

    public class RecreateCollection
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        public static async Task Handle(HttpContext c)
        {
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }
            
            try
            {
                // Force recreation of the bugreports collection with the improved schema
                await ReportBug.EnsureBugReportsCollectionExists(true);
                
                await c.Response.WriteAsJsonAsync(new { success = true, message = "Bug reports collection recreated successfully" });
            }
            catch (Exception ex)
            {
                log.Error($"Error recreating bug reports collection: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Failed to recreate bug reports collection" });
            }
        }
    }
    


    public class ReportBugDto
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
        public int category
        {
            get;
            set;
        }

        public int priority
        {
            get;
            set;
        }

        public string reporterId
        {
            get;
            set;
        }

        public string reporterName
        {
            get;
            set;
        }

        public string discordThreadId
        {
            get;
            set;
        }

        public List<string> screenshots
        {
            get;
            set;
        } = new();
    }

}
