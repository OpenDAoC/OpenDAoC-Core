using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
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
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }
            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(
                    new { success = false, error = "no player found" }
                );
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
                var metadata = new DBTicketMetadata(player);
                
                // Create the DBTicket object
                var dbTicket = new DBTicket
                {
                    ID = ticketId,
                    OwnerID = player.InternalID,
                    OwnerName = player.Name,
                    OwnerType = "game",
                    Title = bugReport.title,
                    Description = bugReport.description,
                    Type = 1,
                    Status = "Unset",
                    CreatedAt = DateTime.UtcNow,
                    Metadata = JsonConvert.SerializeObject(metadata),
                    Category = bugReport.category
                };

                // Convert the ticket to a Typesense document using the generic method
                var document = TypesenseService.ConvertTicketToTypesenseDocument(dbTicket, player);

                // Insert document into Typesense
                await TypesenseService.CreateDocument("bugreports", document);
                log.Info($"Bug report '{bugReport.title}' inserted into Typesense");

                // Get the Discord thread ID for the ticket
                string threadId = await DiscordService.CreateThreadForTicket(dbTicket);
                dbTicket.DiscordThreadID = threadId;
                bool inserted = GameServer.Database.AddObject(dbTicket);
                
                // Clone the character and their inventory for bug investigation
              //  CloneCharacterForBugReport(player, ticketId);
                log.Info($"Bug report '{bugReport.title}' inserted into DBTicket table "  + inserted.ToString());

            

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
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
    }

}
