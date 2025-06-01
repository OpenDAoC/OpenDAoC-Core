using System;
using System.Collections.Generic;
using System.Dynamic;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API.RateLimiting;
using DOL.GS.Metrics.Meters;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.SalvageCalc;
using DOL.GS.ServerProperties;
using JWT;
using JWT.Algorithms;
using JWT.Builder;
using log4net;
using log4net.Core;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static DOL.GS.API.ApiHost;

namespace DOL.GS.API
{
    internal class ApiHost
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void ConfigureServices(IServiceCollection services)
        {  
            services.AddCors(options =>
            {
                options.AddDefaultPolicy(
                    builder =>
                    {
                        builder.AllowAnyOrigin()
                                     .AllowAnyMethod()
                                     .AllowAnyHeader()
                                     .AllowCredentials();
                    });
            });

            services.AddControllers();
        }
        static RSA privRSA = null;
        static RSA pubRSA = null;
        public static RS256Algorithm algorithm = null;

        public ApiHost()

        {
            privRSA = RSA.Create();
            privRSA.ImportFromEncryptedPem("-----BEGIN ENCRYPTED PRIVATE KEY-----\r\nMIIFNTBfBgkqhkiG9w0BBQ0wUjAxBgkqhkiG9w0BBQwwJAQQI8vNjiiIoO2bu50q\r\nHgo+1QICCAAwDAYIKoZIhvcNAgkFADAdBglghkgBZQMEASoEEBkB+AVirGKp2vSq\r\neXp6P0QEggTQhUAIAawwOXnodGHOfRNSfV0rLsJea9ZcGLW3ERBYkkLP7ACt0AW9\r\nZNE+jLynUlXsX/vLpey/3ZXLknLU/KkSV2cWWFneaQzMhxvBMX4KI03SbPBtFqPu\r\n9sz/DmGu16fjIvtQEOTsOEcRdq/RZwK7B89MnSuE9TWlCuw8RFzePf7AWX+zstt5\r\nlDl3dHmwEH2o7kRoRm6QUAZH/Akl7LhnluBldMg6XROYqA0rqGeE1uef7gKaFU/D\r\nH98Vxi1/j+jY9fca9BfGNuzbXemUR3BgGL+UlV21jBswnyetw2SJDvyjpE9JQWON\r\nBi2ME5iKrRy1MzgARFN677FppMSWBVGUYjUYv1jRy+Sxcd+q8n/IoqYYoNEhg5ub\r\nRi0BHJPIMkdNxTEsBn/9vSBPc61rJNd/fLC/s/huDERUjFBjfscQ+Ca7CuDAysib\r\njiiV0c7uBBNMs6280DNtt8epDJY5daQ/WhhBuDwmRUiJS8tMN0abdHmJVt4wbb5v\r\nMxuqyErgeuqEQ/rGk9QYmD1P46jc9y83eo3EQsSkGKw7MMoWtnIrTJmhM9Ei+fPs\r\nA1s1D8FUs+r4nSfrdppMEMtR450NP5CQnMkGvxxTZkqMLBYf4kICzqE8cHu7JyeT\r\nEhwON0YK+bqPsdIDCKpslIil8/B5U9SySjvYiGEVRfizZilBy9hcNz5IUKaorDmp\r\nEHGzBQjE2byLxp1D8e6nQYB5gnUQDup9suf1KA6wBYOxoAjFN7V8M+mAaLyhRre8\r\nMeCHWgUZBgsjn4xrZfOKQhS3rVz0SYdnDNmfGPO7O/PIzRWhwsM50tD3PJZD0lpr\r\n89CgbzwIgXVzdqfbjsVtAGCQkp4yz7Z4MKrekNf0plaRMnkp8c/nkLLVXOKXNmvu\r\n6XOI/7UNwTDAbvABbhr7P5irh7qRxyMAiXfQWTSY3wWEDTFG7hkJmKCLByINFgqf\r\nlrKaPRBRu3hNQnTgtVolXkHYa8XYZE16Wv9aV4soHMvT5Uj0s2WKQeNVbKYDM1oe\r\n+F1EHYfC+Z/R0oDdflZ6duOPZysV34w869wmWnAZ5OzuD7L6EOowP/vpmEh5Jd85\r\nMfWjyl2KNPLOsETmYFhJEl9IXW+E+SXg4cuVD7m/AJwMOW5DhAj3L+xlinEBxp+2\r\njU3YOnO4KdgrM5buN2tsi4mp3q2M3ndNIaatSZ7Q5OG7StTxCLVfEOXZ+qbp9Vn8\r\nMpWkgrsntgq/L7S1du0HmRB+zLTyU5mijxO1A7whwrvFgCnTKZUnoegbMcuZYLGb\r\neWYRDo5esQ13DuZA3ap2o6iK+qXCWIwlHVzit2rK0U6eU1D7jOCYsNOGIpmFNyQx\r\nBGmYSI54WpiZ9i6ncIkJT7V70uZpYj2VU7DPYHvdepUhUWqovyS4WLVwWa/5dqjC\r\noETe+Vsf20m2Mt1rNmJSe/4jY5wblSYtuCgJi1ixyTwTban+EUAEw7YrVcktdMSu\r\nvijd/j5yXa++DOCkT2xI/jdsL2J2DzZb/z5um/heQWFeBy/pQXxbyokM/IT1kKnj\r\nNT0/DPhWJPqdEF6pp2ioS1/jCS0R08jeBxGmtj8TL9PBjqmJKcOB4a96EJPxtBxg\r\n5zt1b3QqArAYwV/dgrgxZI7SJIfgf3WllglPyH9fjnngmgW7msHMzDM=\r\n-----END ENCRYPTED PRIVATE KEY-----\r\n", "blackthorn");

            pubRSA = RSA.Create();
            pubRSA.ImportFromPem("-----BEGIN PUBLIC KEY-----\r\nMIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAlGlQsfCnBpQMOrRlqtDS\r\nyWKXJX7zAz3cE2sIT/gplJxZP8B7ClGEdY92897IxvB+g02fitpgvyodeNF9FTRu\r\nzDwdeoQ6ARhOg+/wVkNhVZb7stSlOBFJ6pHsJWJaGuNeAJX4NPvvlKfsEHrzgCsl\r\nx/o8wnApkJZEVreO6ELqc44XsCgL4687huJ/4bVn1y4runmozqgBZsDUFIyyEs2r\r\n03IBk+S5El/8Odq0hUqS/zZMakhRZkf9oev8k5pg6MGCBt0en16ytrwSmQ8Ce9SL\r\naZb0z4eBssr6m+/tI2V18VFNw7fBSix566CCWbJ7FpQ+rnWM/tGvCZbotgxrkMAd\r\nIwIDAQAB\r\n-----END PUBLIC KEY-----\r\n");
            algorithm = new RS256Algorithm(pubRSA, privRSA);

            #region Config

            var builder = WebApplication.CreateBuilder();

            var contentRoot = Directory.GetCurrentDirectory();
            builder.Services.AddCors(options =>
            {
                options.AddPolicy("AllowAll",
                    builder =>
                    {
                        builder
                        .AllowAnyOrigin()
                        .AllowAnyMethod()
                        .AllowAnyHeader();
                    });
            });
            //builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(9874));
            builder.WebHost.UseUrls("http://0.0.0.0:5000/");

            var webRoot = Path.Combine(contentRoot, "wwwroot", "docs");

            builder.Services.AddSpaStaticFiles(configuration => { configuration.RootPath = webRoot; });
            
            // Configure rate limiting
            builder.Services.AddRateLimiting(options =>
            {
                // Default limits: 60 requests per minute
                options.DefaultLimit = 10;
                options.DefaultTimeWindowSeconds = 60;
                
                // Exclude certain paths from rate limiting
                options.ExcludedPaths.Add("/stats");
                options.ExcludedPaths.Add("/realm");
                options.ExcludedPaths.Add("/guild");
                options.ExcludedPaths.Add("/admin");

                // Configure endpoint-specific limits
                options.EndpointLimits["/map/request-dynamic"] = new EndpointRateLimit(60, 60); // 30 requests per minute
                options.EndpointLimits["/market"] = new EndpointRateLimit(30, 60); // 30 requests per minute
                options.EndpointLimits["/searchmarket"] = new EndpointRateLimit(10, 30); // 10 requests per 30 seconds
                options.EndpointLimits["/delveItem"] = new EndpointRateLimit(20, 30); // 20 requests per 30 seconds
                options.EndpointLimits["/backpackItems"] = new EndpointRateLimit(20, 30); // 20 requests per 30 seconds
                options.EndpointLimits["/player-info"] = new EndpointRateLimit(30, 60); // 30 requests per minute
                options.EndpointLimits["/enhance"] = new EndpointRateLimit(10, 30); // 10 requests per 30 seconds
                options.EndpointLimits["/craft"] = new EndpointRateLimit(20, 60); // 20 requests per minute
                options.EndpointLimits["/quests"] = new EndpointRateLimit(20, 60); // 20 requests per minute
                options.EndpointLimits["/map"] = new EndpointRateLimit(10, 30); // 10 requests per 30 seconds
                options.EndpointLimits["/mail"] = new EndpointRateLimit(20, 60); // 20 requests per minute
            });

            var api = builder.Build();
            var _player = new Player();
            var _guild = new Guild();
            var _utils = new Utils();
            var _realm = new Realm();
            var _shutdown = new Shutdown();
            var _news = new News();
            var _passwordVerification = new PasswordVerification();
            #endregion

            #region API Docs

            api.UseCors("AllowAll");
            
            // Add API metrics middleware to measure response times
            api.Use(ApiResponseMeterProvider.MeasureApiResponseTime());
            
            // Add rate limiting middleware
            api.UseRateLimiting();
            
            api.UseStaticFiles();

            api.UseStaticFiles(new StaticFileOptions()
            {
                FileProvider = new PhysicalFileProvider(
                    webRoot),
                RequestPath = new PathString("/docs")
            });
            api.Map("/docs", spaApp =>
            {
                spaApp.UseSpa(spa =>
                {
                    spa.Options.SourcePath = webRoot; // source path
                });
            });

            api.Map("/", async c => { c.Response.Redirect("/docs"); });

            #endregion

            api.MapPost("/login", async c =>
            {
                using var reader = new StreamReader(c.Request.Body);
                var body = await reader.ReadToEndAsync();

                // As well as a bound model
                dynamic request = JsonConvert.DeserializeObject<ExpandoObject>(body);
                string username = request.username;
                username = username.ToLower();
                string password = request.password;
                string version = "";


                bool creatingCharacter = false;
                try
                {
                    version = request.version;
                    creatingCharacter = request.creatingCharacter;

                }
                catch (Exception e)
                {

                }

                const int MINIMUM_VERSION = 45;
                Console.WriteLine($"creatingCharacter: {creatingCharacter}");
                if (string.IsNullOrEmpty(version))
                {
                    version = "0.0.0";
                }
                //0.3.8
                //38


                //1.2.3
                //123

                int numberVersion = int.Parse(version.Replace("0.", "").Replace(".", ""));
                if (numberVersion < MINIMUM_VERSION)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = $"You need the latest launcher, download it at https://blackthorn-daoc.com/launcher"
                    });
                    return;
                }
                 
                if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
                {
                    log.Info($"API Login Attempt - invalid fields {username}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Enter a username & password",
                    });
                    return;

                }
                if (password.Length > 20)
                {
                    log.Info($"API Login Attempt - password too long");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Your password is too long for the game to handle!",
                    });
                    return;
                }
                List<char> invalidCharacters = new List<char>()
                {
                    '@', '~', '%'
                };
                char invalidPasswordChar = password.ToCharArray().Where(a => invalidCharacters.Contains(a)).FirstOrDefault();
                if (invalidPasswordChar != default(char))
                {
                    log.Info($"API Login Attempt - invalid character {invalidPasswordChar}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = $"Your password contains an invalid character '{invalidPasswordChar}'"
                    });
                    return;
                }
                log.Info($"API Login Attempt from {username}");

                var token = JwtBuilder.Create()
                     .WithAlgorithm(algorithm)
                     .AddClaim("exp", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds())
                     .AddClaim("account", username)
                     .AddClaim("version", version)
                     .Encode();

                Launcher.UpdateAccountVersion(username, version);

                BlackthornWebSocket.AccountTokens.AddOrUpdate(username.ToLower(), token, (key, oldValue) => token);

                Random rand = new Random();
                int number = rand.Next(1000, 9999);

                BTCache.Set($"{username.ToLower()}_otp", () => number.ToString(), 60);

                DbAccount playerAccount = GameServer.Database.FindObjectByKey<DbAccount>(username);
                if (playerAccount == null)
                {
                    log.Info($"API Login Attempt - New account {username}");
                    await c.Response.WriteAsJsonAsync(new {
                        success = true,
                        newAcccount = true,
                        token
                    });
                    return;
                }
                else if (!LoginRequestHandler.CryptPassword(password).Equals(playerAccount.Password))
                {
                    log.Info($"API Login Attempt - Invalid password {username}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Your password is incorrect",
                    });
                    return;
                }

                DbCoreCharacter charCreationCharacter = null;
                if (creatingCharacter)
                {
                    Console.WriteLine("Creatnig fake character");
                    charCreationCharacter = new DbCoreCharacter()
                    {
                        Name = $"{System.Guid.NewGuid().ToString().Replace("-", "").Substring(0, 10)}",
                        AccountName = playerAccount.Name,
                        Realm = 1,
                        Race = (int)eRace.Briton,
                        CreationModel = 32,
                        CurrentModel = 32,
                        MaxSpeed =  0,
                        Dirty = true,
                        Level= 1,
                        AccountSlot = 100,
                        Gender = (int)eGender.Male,
                        CreationDate = DateTime.UtcNow,
                        Region = 1,
                        Xpos = 566021,
                        Ypos = 512041,
                        Zpos = 2337,
                    };
                    charCreationCharacter.AccountSlot = 0 + charCreationCharacter.Realm * 100;
                    Console.WriteLine(" ");
                    Console.WriteLine($"name: {charCreationCharacter.Name}");
                    Console.WriteLine(" ");
                    Console.WriteLine(" ");
                    Console.WriteLine(" ");
                    GameServer.Database.AddObject(charCreationCharacter);
                }
               
   
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    token,
                    createdCharacter = charCreationCharacter?.Name,
                    createdCharacterRealm = charCreationCharacter?.Realm,
                    otp = number
                });
            });
            api.MapPost("/searchmarket", async c =>
            {
                using var reader = new StreamReader(c.Request.Body);
                var body = await reader.ReadToEndAsync();

                // As well as a bound model
                MarketSearchDto request = JsonConvert.DeserializeObject<MarketSearchDto>(body);
                string searchTerm = request.searchTerm;
                string searchTypeStr = request.searchType;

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
                GamePlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
                if (player == null)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "no player"
                    });
                    return;

                }

                log.Info($"API search Attempt");
                try
                {
                    var dbItems = BlackthornMarketSearch.SearchMarket(player, request);
                    var items = dbItems.Select(A => new AppInventoryItem(A)).ToList();


                    if (player != null)
                    {
                        player.TempProperties.SetProperty("MARKET_SEARCH_RESULTS", dbItems);
                    }
                    log.Info($"Got {items.Count} items for market");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = true,
                        items
                    });
                }
                catch (Exception ex)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        items = new List<AppInventoryItem>()
                    });
                }
            });
            api.MapPost("/delveItem", async c =>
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

                // As well as a bound model
                DelveItemDto dto = JsonConvert.DeserializeObject<DelveItemDto>(body);

                log.Info($"API delve item");
                if (string.IsNullOrEmpty(dto.objectId))
                {
                    log.Info($"No dto objectId");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "no objectid"
                    });
                    return;
                }
                GamePlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
                if (player == null)
                {
                    log.Info($"No player");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "no player found"
                    });
                    return;
                }
                List<DbInventoryItem> items = player.TempProperties.GetProperty<List<DbInventoryItem>>("MARKET_SEARCH_RESULTS");
                if (items == null)
                {
                    log.Info($"No market search results");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "no market results"
                    });
                    return;
                }
                log.Info($"Got {items.Count} items for market");
                DbInventoryItem item = items.Where(A => A.ObjectId == dto.objectId).FirstOrDefault();
                if (item == null)
                {
                    log.Info($"No item");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "no item found"
                    });
                    return;
                }
                List<string> delveList = new List<string>();
                player.DelveItem(item, delveList);
                if (delveList.Count > 0)
                    player.Out.SendCustomTextWindow(item.Name, delveList);
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                });
            });

            api.MapPost("/choose-craft-skill", async c => await ChooseCraftSkill.Handle(c));
            api.MapPost("/merchant/buy-ingredients", async c => await BuyCraftIngredients.Handle(c));
            api.MapPost("/craft-item", async c => await CraftItem.Handle(c));
            api.MapPost("/salvage-items", async c => await SalvageItems.Handle(c));

            api.MapGet("/player-info", async c => await PlayerInfo.Handle(c));

            api.MapPost("/market/buy", async c => await BuyItem.Handle(c));
            api.MapPost("/market/unlist", async c => await UnlistItem.Handle(c));
            api.MapGet("/market/sold-items", async c => await SoldItems.Handle(c));
            api.MapPost("/mail/claim", async c => await ClaimMail.Handle(c));
            api.MapPost("/mail/claim-all", async c => await ClaimAllMail.Handle(c));

            api.MapGet("/enhance/get-players", async c => await EnhanceGetPlayers.Handle(c));
            api.MapPost("/enhance/preview", async c => await EnhancePreview.Handle(c));
            api.MapPost("/enhance/complete", async c => await EnhanceComplete.Handle(c));

            api.MapPost("/craft/recipes", async c => await GetRecipes.Handle(c));

            api.MapPost("/map/request-dynamic", async c => await RequestDynamicMapPositions.Handle(c));
   
            api.MapGet("/quests/get", async c => await GetQuests.Handle(c));
            api.MapPost("/quests/finish", async c => await FinishQuest.Handle(c));
            api.MapPost("/quests/abandon", async c => await AbandonQuest.Handle(c));
            api.MapPost("/quests/share", async c => await ShareQuest.Handle(c));
            
            api.MapGet("/player/entity-influences", async c => await EntityInfluence.Handle(c));
             
            api.MapGet("/player/{name}/gold-sources", async c =>
            {

                string name = c.Request.RouteValues["name"].ToString();
                GamePlayer player = ClientService.GetPlayerByExactName(name);
                if (player == null)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        error = "player not found"
                    });
                    return;
                }
                await c.Response.WriteAsJsonAsync(new
                {
                    events = player.GoldEvents
                });
            });

            api.MapPost("/market/list", async c =>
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

                // As well as a bound model
                ListItemForSaleDto dto = JsonConvert.DeserializeObject<ListItemForSaleDto>(body);

                log.Info($"API list item {dto.objectId} for {dto.price}");
                if (string.IsNullOrEmpty(dto.objectId) || dto.price <= 0)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "no objectid"
                    });
                    return;
                }
                GamePlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
                if (player == null)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "no player found"
                    });
                    return;
                }
                Console.WriteLine("Trying to buy " + dto.objectId);

                DbInventoryItem item = player.Inventory.AllItems.Where(a => a.ObjectId == dto.objectId).FirstOrDefault();
                if (item == null)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = $"Item not found",
                    });
                    return;
                }
                if (!item.IsTradable)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = $"This is not sellable",
                    });
                    return;
                }
                if (item.OwnerID != player.ObjectId)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = $"This is not your item",
                    });
                    return;
                }
                
                if (!player.Inventory.RemoveItemWithoutDbDeletion(item))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = $"Something went werong"
                    });
                    return;
                }
                item.SlotPosition = (int)eInventorySlot.Consignment_First;
                item.OwnerID = player.ObjectId + "-forsale";
                item.ListedTime =DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                item.Dirty = true;
                item.SellPrice = dto.price;
                Console.WriteLine($"Listed item for sale {item.ObjectId}");

                MarketCache.AddItem(item);
                player.Inventory.SaveIntoDatabase(player.InternalID);

                item.Dirty = true;
                GameServer.Database.SaveObject(item);
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                });
            });


            api.MapGet("/itemsForSale", async c =>
            {
                using var reader = new StreamReader(c.Request.Body);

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


                log.Info($"items for sale");
                GamePlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
                if (player == null)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "no player found"
                    });
                    return;
                }
                Console.WriteLine("MarketCache.Items " + MarketCache.Items.Count);
         
                List<AppInventoryItem> items = MarketCache.Items.Where(A => A.OwnerID == player.ObjectId + "-forsale").Select(A => new AppInventoryItem(A)).OrderBy(a => a.secondsSinceList).ToList();
                


                log.Info($"Got {items.Count} items for sale by player");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    items
                });
            });

            api.MapGet("/backpackItems", async c =>
            {
                using var reader = new StreamReader(c.Request.Body);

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
                GamePlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
                if (player == null)
                {
                    Console.WriteLine($"BlackthornWebSocket.AccountTokens {BlackthornWebSocket.AccountTokens.Count}");
                    foreach (var token in BlackthornWebSocket.AccountTokens)
                    {
                        Console.WriteLine($"{token.Key}");
                        Console.WriteLine($"        {token.Value}");
                    }
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "no player found"
                    });
                    return;
                }
                SalvageCalculator calc = new SalvageCalculator();
                TrashLootSalvageCalculator trashCalc = new TrashLootSalvageCalculator();
                List<AppInventoryItem> items = new List<AppInventoryItem>();
                foreach (var item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    AppInventoryItem appItem = new AppInventoryItem(item);

                    var salvageReturn = calc.GetSalvage(player, item, false);
                    if (appItem.isTrash)
                    {
                        salvageReturn = trashCalc.GetSalvage(player, item);
                    }
                    if (!string.IsNullOrEmpty(salvageReturn.ID) && salvageReturn.Count >= 1)
                    {
                        DbItemTemplate materialItem = GameServer.Database.FindObjectByKey < DbItemTemplate>(salvageReturn.ID);
                        if (materialItem == null) continue;
                        appItem.salvage = new AppInventoryItemSalvageReturn()
                        {
                            count = salvageReturn.Count,
                            id_nb = salvageReturn.ID,
                            model = materialItem.Model,
                            name = materialItem.Name,
                            craftSkill = CraftingMgr.GetSkillFriendlyName(TrashLootSalvageCalculator.GetCraftSkillForLoot(item))
                        };
                    }
                    items.Add(appItem);
                }
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    items
                });
            });


            api.MapGet("/macros/get", async c => await GetRecipes.Handle(c));
            api.MapPost("/macros/create", async c => await CreateMacro.Handle(c));
            api.MapPost("/admin/searchdb", async c => await SearchDB.Handle(c));
            api.MapGet("/admin/zoneitems", async c => await ZoneItems.Handle(c));
            api.MapPost("/admin/giveitem", async c => await AdminGiveItem.Handle(c));


            api.MapGet("/bugs/{bugId}", async c => await GetBug.Handle(c));
            api.MapGet("/bugs/user", async c => await GetUserBugs.Handle(c));
            api.MapPost("/bugs/report", async c => await ReportBug.Handle(c));
            api.MapPost("/bugs/find-related", async c => await FindRelated.Handle(c));
            api.MapPost("/bugs/recreate-collection", async c => await RecreateCollection.Handle(c));
            api.MapPost("/bugs/{ticketId}/vote", async c => await VoteOnTicket.Handle(c));
            api.MapPost("/bugs/{ticketId}/comment", async c => await CommentOnTicket.Handle(c));
            api.MapPost("/bugs/{bugId}/edit", async c => await EditBug.Handle(c));
            
            // Discord webhook endpoint for thread messages
            // Discord webhook endpoint removed - now using Discord Gateway API instead
            
            api.MapGet("/admin/gameloop", async c =>
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    tick = GameLoop.CurrentServiceTick
                });

            });


            api.MapGet("/internal_gen_rog/{realm}/{level}/{class}", async c => {
                Console.WriteLine($"gen rog level    {c.Request.RouteValues["level"].ToString()}");
                Console.WriteLine($"gen rog class {c.Request.RouteValues["class"].ToString()}");
                Console.WriteLine($"gen rog realm    {c.Request.RouteValues["realm"].ToString()}");
                eRealm realm = (eRealm)Enum.Parse(typeof(eRealm), c.Request.RouteValues["realm"].ToString());

                sbyte level = sbyte.Parse(c.Request.RouteValues["level"].ToString());
                
                if (level < 1)
                {
                    level = 1;
                }
                int classid = int.Parse(c.Request.RouteValues["class"].ToString());
                Console.WriteLine($"level {level}");
                await c.Response.WriteAsJsonAsync(AtlasROGManager.GetROG(false, (byte)level, realm, (eCharacterClass)classid));
            });


 
            #region Stats

            api.MapGet("/stats", async c =>
                await c.Response.WriteAsync(_utils.GetPlayerCount()));
            api.MapGet("/stats/rp", (string guildName) =>
            {
                var TopRpPlayers = _utils.GetTopRP();

                return TopRpPlayers == null ? Results.NotFound() : Results.Ok(TopRpPlayers);
            });
            api.MapGet("/stats/uptime", async c =>
                await c.Response.WriteAsJsonAsync(_utils.GetUptime(GameServer.Instance.StartupTime)));

            #endregion

            #region Player

            api.MapGet("/player", () => "Usage /player/{playerName}");
            api.MapGet("/player/{playerName}", (string playerName) =>
            {
                var playerInfo = _player.GetPlayerInfo(playerName);

                return playerInfo == null ? Results.NotFound("Not found") : Results.Ok(playerInfo);
            });
            api.MapGet("/player/{playerName}/specs", async c => await c.Response.WriteAsJsonAsync(_player.GetPlayerSpec(c.Request.RouteValues["playerName"].ToString())));

            api.MapGet("/player/{playerName}/tradeskills", async c => await c.Response.WriteAsJsonAsync(_player.GetPlayerTradeSkills(c.Request.RouteValues["playerName"].ToString())));

            api.MapGet("/player/getAll", async c => await c.Response.WriteAsJsonAsync(_player.GetAllPlayers()));

            #endregion

            #region Guild

            api.MapGet("/guild", () => "Usage /guild/{guildName}");
            api.MapGet("/guild/{guildName}", (string guildName) =>
            {
                var guildInfo = _guild.GetGuildInfo(guildName);

                if (guildInfo == null)
                {
                    return Results.NotFound($"Guild {guildName} not found");
                }

                return Results.Ok(guildInfo);
            });
            api.MapGet("/guild/{guildName}/members", (string guildName) =>
            {
                var guildMembers = _player.GetPlayersByGuild(guildName);

                return guildMembers == null ? Results.NotFound() : Results.Ok(guildMembers);
            });
            api.MapGet("/guild/getAll", async c => await c.Response.WriteAsJsonAsync(_guild.GetAllGuilds()));
            api.MapGet("/guild/topRP", async c => await c.Response.WriteAsJsonAsync(_guild.GetTopRPGuilds()));

            #endregion

            #region Realm

            api.MapGet("/realm", () => "Usage /realm/{realmName}");
            api.MapGet("/realm/df", async c =>
                await c.Response.WriteAsJsonAsync(_realm.GetDFOwner()));
            api.MapGet("/realm/bg", async c =>
                await c.Response.WriteAsJsonAsync(_realm.GetBGStatus()));
            api.MapGet("/realm/{realmName}", (string realmName) =>
            {
                if (realmName == null)
                {
                    return Results.NotFound();
                }

                eRealm realm = eRealm.None;
                switch (realmName.ToLower())
                {
                    case "alb":
                    case "albion":
                        realm = eRealm.Albion;
                        break;
                    case "mid":
                    case "midgard":
                        realm = eRealm.Midgard;
                        break;
                    case "hib":
                    case "hibernia":
                        realm = eRealm.Hibernia;
                        break;
                }

                List<Realm.KeepInfo> realmInfo = _realm.GetKeepsByRealm(realm);

                return realmInfo == null ? Results.NotFound($"Realm {realmName} not found") : Results.Ok(realmInfo);
            });

            #endregion

            #region Relic
            api.MapGet("/relic", async c =>
                await c.Response.WriteAsJsonAsync(_realm.GetAllRelics()));
            #endregion

            #region News
            api.MapGet("/news/all", async c => await c.Response.WriteAsJsonAsync(_news.GetAllNews()));

            api.MapGet("/news/realm/{realm}", (string realm) =>
            {
                var realmNews = _news.GetRealmNews(realm);
                return Results.Ok(realmNews);
            });

            api.MapGet("/news/type/{type}", (string type) =>
            {
                var typeNews = _news.GetTypeNews(type);
                return Results.Ok(typeNews);
            });

            #endregion

            #region Misc

            api.MapGet("/bread", () => Properties.BREAD);

            api.MapGet("/utils/discordstatus/{accountName}", (string accountName) =>
            {
                var discordStatus = Player.GetDiscord(accountName);
                return Results.Ok(discordStatus);
            });

            api.MapGet("/utils/query_max_cap", () =>
            {
                var dict = new Dictionary<string, int>()
                {
                    { "max_players", Properties.MAX_PLAYERS }
                };
                return Results.Ok(dict);
            });

            api.MapGet("/utils/query_clients/{password}", (string password) =>
            {
                if (!_passwordVerification.VerifyAPIPassword(password))
                {
                    return Results.Problem("No bread for you!", null, 401);
                }
                var activePlayers = _utils.GetAllClientStatuses();
                return Results.Ok(activePlayers);
            });

            api.MapGet("/utils/shutdown/{password}", (string password) =>
            {
                if (!_passwordVerification.VerifyAPIPassword(password))
                {
                    return Results.Problem("No bread for you!", null, 401);
                }
                var shutdownStatus = _shutdown.ShutdownServer();
                return Results.Ok(shutdownStatus);
            });
            
            api.MapGet("/utils/discordrequired", async c =>
                await c.Response.WriteAsync(_utils.IsDiscordRequired()));
            
            // Test endpoint for API metrics
            api.MapGet("/metrics/test", async c =>
            {
                // Simulate some processing time
                int delay = 0;
                if (c.Request.Query.TryGetValue("delay", out var delayValue) && int.TryParse(delayValue, out delay))
                {
                    // Allow simulating different response times
                    await Task.Delay(delay);
                }
                
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    message = "API metrics test endpoint",
                    timestamp = DateTime.UtcNow,
                    delay = delay
                });
            });
            
            // Endpoint to view rate limiting metrics
            api.MapGet("/admin/rate-limit-metrics", async c =>
            {
                string password = c.Request.Query["password"];
                if (!_passwordVerification.VerifyAPIPassword(password))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Unauthorized"
                    });
                    return;
                }
                
                var metrics = ApiRateLimitMeter.GetAllMetrics();
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    metrics = metrics.Values
                });
            });
            #endregion
            

            api.Run();
        } 
        public class DelveItemDto
        {
            public string objectId
            {
                get;
                set;
            }
        }
        public class ListItemForSaleDto
        {
            public string objectId
            {
                get;
                set;
            }
            public int price
            {
                get;
                set;
            }
        }
       
       
    }
    public class AppInventoryItemSalvageReturn
    {
        public string id_nb
        {
            get;
            set;
        }
        public string name
        {
            get;
            set;
        }
        public int model
        {
            get;
            set;
        }
        public int count
        {
            get; set;
        }
        public string craftSkill
        {
            get;
            set;
        }
    }
    public class AppInventoryItem
    {
        public string id_nb
        {
            get;
            set;
        }
        public string name
        {
            get;
            set;
        }
        public int model
        {
            get;
            set;
        }
        public string objectId
        {
            get;
            set;
        }
        public int object_type
        {
            get;
            set;
        }
        public int item_type
        {
            get;
            set;
        }
        public int hand
        {
            get;
            set;
        }
        public int price
        {
            get;
            set;
        }
        public long secondsSinceList
        {
            get;
            set;
        }
        public int count
        {
            get;
            set;
        }
        public int level
        {
            get;
            set;
        }
        public bool isTradable
        {
            get;
            set;
        }
        public bool isTrash
        {
            get;
            set;
        }


        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus1
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus2
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus3
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus4
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus5
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus6
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus7
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus8
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus9
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus10
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus1Type
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus2Type
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus3Type
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus4Type
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus5Type
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus6Type
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus7Type
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus8Type
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus9Type
        {
            get;
            set;
        }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus10Type
        {
            get;
            set;
        }
        public int damage_type
        {
            get;
            set;
        }
        public int dps_af
        {
            get;
            set;
        }
        public int spd_abs
        {
            get;
            set;
        }
        public AppInventoryItemSalvageReturn salvage { get; set; }

        public AppInventoryItem(DbInventoryItem item)
        {
            this.id_nb = item.Id_nb;
            this.name = item.Name;
            this.model = item.Model;
            this.objectId = item.ObjectId;
            this.object_type = item.Object_Type;
            this.item_type = item.Item_Type;
            this.hand = item.Hand;
            this.bonus1 = item.Bonus1;
            this.bonus2 = item.Bonus2;
            this.bonus3 = item.Bonus3;
            this.bonus4 = item.Bonus4;
            this.bonus5 = item.Bonus5;
            this.bonus6 = item.Bonus6;
            this.bonus7 = item.Bonus7;
            this.bonus8 = item.Bonus8;
            this.bonus9 = item.Bonus9;
            this.bonus10 = item.Bonus10;

            this.bonus1Type = item.Bonus1Type;
            this.bonus2Type = item.Bonus2Type;
            this.bonus3Type = item.Bonus3Type;
            this.bonus4Type = item.Bonus4Type;
            this.bonus5Type = item.Bonus5Type;
            this.bonus6Type = item.Bonus6Type;
            this.bonus7Type = item.Bonus7Type;
            this.bonus8Type = item.Bonus8Type;
            this.bonus9Type = item.Bonus9Type;
            this.bonus10Type = item.Bonus10Type;

            this.damage_type = item.Type_Damage;
            this.dps_af = item.DPS_AF;
            this.spd_abs = item.SPD_ABS;

            this.price = item.SellPrice;
            this.secondsSinceList = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - item.ListedTime;
            this.count = item.Count;
            this.level = item.Level;
            this.isTradable = item.IsTradable;
            this.isTrash = item.PackageID.Contains("trashloot");

            // this.secondsSinceList = (ulong)DateTime.Now.Subtract(DateTime.UnixEpoch).TotalSeconds;
        }
    }
}