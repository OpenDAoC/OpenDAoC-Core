using System;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using DOL.Database;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.ServerProperties;
using JWT.Algorithms;
using JWT.Builder;
using log4net;
using log4net.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Newtonsoft.Json;

namespace DOL.GS.API
{
    internal class ApiHost
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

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
        public ApiHost()

        {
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
                string password = request.password;

                if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
                {
                    log.Info($"API Login Attempt - invalid fields {username}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "invalid",
                    });
                    return;

                }
                log.Info($"API Login Attempt from {username}");
                System.Diagnostics.Debug.WriteLine($"{request.username} logged in with password {request.password}");

                DbAccount playerAccount = GameServer.Database.FindObjectByKey<DbAccount>(username);
                if (playerAccount == null)
                {
                    log.Info($"API Login Attempt - New account {username}");
                    await c.Response.WriteAsJsonAsync(new {
                        success = true,
                        newAcccount = true
                    });
                    return;
                }
                else if (!LoginRequestHandler.CryptPassword(password).Equals(playerAccount.Password))
                {
                    log.Info($"API Login Attempt - Invalid password {username}");
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "wrong_password",
                    });
                    return;
                }
                var privRSA = RSA.Create();
                privRSA.ImportFromEncryptedPem("-----BEGIN ENCRYPTED PRIVATE KEY-----\r\nMIIFNTBfBgkqhkiG9w0BBQ0wUjAxBgkqhkiG9w0BBQwwJAQQI8vNjiiIoO2bu50q\r\nHgo+1QICCAAwDAYIKoZIhvcNAgkFADAdBglghkgBZQMEASoEEBkB+AVirGKp2vSq\r\neXp6P0QEggTQhUAIAawwOXnodGHOfRNSfV0rLsJea9ZcGLW3ERBYkkLP7ACt0AW9\r\nZNE+jLynUlXsX/vLpey/3ZXLknLU/KkSV2cWWFneaQzMhxvBMX4KI03SbPBtFqPu\r\n9sz/DmGu16fjIvtQEOTsOEcRdq/RZwK7B89MnSuE9TWlCuw8RFzePf7AWX+zstt5\r\nlDl3dHmwEH2o7kRoRm6QUAZH/Akl7LhnluBldMg6XROYqA0rqGeE1uef7gKaFU/D\r\nH98Vxi1/j+jY9fca9BfGNuzbXemUR3BgGL+UlV21jBswnyetw2SJDvyjpE9JQWON\r\nBi2ME5iKrRy1MzgARFN677FppMSWBVGUYjUYv1jRy+Sxcd+q8n/IoqYYoNEhg5ub\r\nRi0BHJPIMkdNxTEsBn/9vSBPc61rJNd/fLC/s/huDERUjFBjfscQ+Ca7CuDAysib\r\njiiV0c7uBBNMs6280DNtt8epDJY5daQ/WhhBuDwmRUiJS8tMN0abdHmJVt4wbb5v\r\nMxuqyErgeuqEQ/rGk9QYmD1P46jc9y83eo3EQsSkGKw7MMoWtnIrTJmhM9Ei+fPs\r\nA1s1D8FUs+r4nSfrdppMEMtR450NP5CQnMkGvxxTZkqMLBYf4kICzqE8cHu7JyeT\r\nEhwON0YK+bqPsdIDCKpslIil8/B5U9SySjvYiGEVRfizZilBy9hcNz5IUKaorDmp\r\nEHGzBQjE2byLxp1D8e6nQYB5gnUQDup9suf1KA6wBYOxoAjFN7V8M+mAaLyhRre8\r\nMeCHWgUZBgsjn4xrZfOKQhS3rVz0SYdnDNmfGPO7O/PIzRWhwsM50tD3PJZD0lpr\r\n89CgbzwIgXVzdqfbjsVtAGCQkp4yz7Z4MKrekNf0plaRMnkp8c/nkLLVXOKXNmvu\r\n6XOI/7UNwTDAbvABbhr7P5irh7qRxyMAiXfQWTSY3wWEDTFG7hkJmKCLByINFgqf\r\nlrKaPRBRu3hNQnTgtVolXkHYa8XYZE16Wv9aV4soHMvT5Uj0s2WKQeNVbKYDM1oe\r\n+F1EHYfC+Z/R0oDdflZ6duOPZysV34w869wmWnAZ5OzuD7L6EOowP/vpmEh5Jd85\r\nMfWjyl2KNPLOsETmYFhJEl9IXW+E+SXg4cuVD7m/AJwMOW5DhAj3L+xlinEBxp+2\r\njU3YOnO4KdgrM5buN2tsi4mp3q2M3ndNIaatSZ7Q5OG7StTxCLVfEOXZ+qbp9Vn8\r\nMpWkgrsntgq/L7S1du0HmRB+zLTyU5mijxO1A7whwrvFgCnTKZUnoegbMcuZYLGb\r\neWYRDo5esQ13DuZA3ap2o6iK+qXCWIwlHVzit2rK0U6eU1D7jOCYsNOGIpmFNyQx\r\nBGmYSI54WpiZ9i6ncIkJT7V70uZpYj2VU7DPYHvdepUhUWqovyS4WLVwWa/5dqjC\r\noETe+Vsf20m2Mt1rNmJSe/4jY5wblSYtuCgJi1ixyTwTban+EUAEw7YrVcktdMSu\r\nvijd/j5yXa++DOCkT2xI/jdsL2J2DzZb/z5um/heQWFeBy/pQXxbyokM/IT1kKnj\r\nNT0/DPhWJPqdEF6pp2ioS1/jCS0R08jeBxGmtj8TL9PBjqmJKcOB4a96EJPxtBxg\r\n5zt1b3QqArAYwV/dgrgxZI7SJIfgf3WllglPyH9fjnngmgW7msHMzDM=\r\n-----END ENCRYPTED PRIVATE KEY-----\r\n", "blackthorn");

                var pubRSA = RSA.Create();
                pubRSA.ImportFromPem("-----BEGIN PUBLIC KEY-----\r\nMIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAlGlQsfCnBpQMOrRlqtDS\r\nyWKXJX7zAz3cE2sIT/gplJxZP8B7ClGEdY92897IxvB+g02fitpgvyodeNF9FTRu\r\nzDwdeoQ6ARhOg+/wVkNhVZb7stSlOBFJ6pHsJWJaGuNeAJX4NPvvlKfsEHrzgCsl\r\nx/o8wnApkJZEVreO6ELqc44XsCgL4687huJ/4bVn1y4runmozqgBZsDUFIyyEs2r\r\n03IBk+S5El/8Odq0hUqS/zZMakhRZkf9oev8k5pg6MGCBt0en16ytrwSmQ8Ce9SL\r\naZb0z4eBssr6m+/tI2V18VFNw7fBSix566CCWbJ7FpQ+rnWM/tGvCZbotgxrkMAd\r\nIwIDAQAB\r\n-----END PUBLIC KEY-----\r\n");
                var token = JwtBuilder.Create()
                      .WithAlgorithm(new RS256Algorithm(pubRSA, privRSA))
                      .AddClaim("exp", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds())
                      .AddClaim("account", playerAccount.Name)
                      .AddClaim("claim2", "claim2-value")
                      .Encode();

                Console.WriteLine($"Generated token {token}");

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    token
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

       
                log.Info($"API search Attempt");
                eMarketSearchType searchType = (eMarketSearchType)Enum.Parse(typeof(eMarketSearchType), searchTypeStr, true);
                var items = MarketExplorer.SearchMarket(null, searchTerm, searchType);
                log.Info($"Got {items.Count} items for market");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    items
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
            #endregion
            

            api.Run();
        }
        public class MarketSearchDto
        {
            public string searchTerm
            {
                get;
                set;
            }
            public string searchType
            {
                get;
                set;
            }
        }
    }
}