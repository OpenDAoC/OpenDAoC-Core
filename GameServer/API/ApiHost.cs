using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Dynamic;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.Database.Diagnostics;
using DOL.GS.API.Realtime;
using DOL.GS.API.RateLimiting;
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
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

            services.AddSignalR()
                .AddMessagePackProtocol(options =>
                {
                    options.SerializerOptions = MessagePack.MessagePackSerializerOptions.Standard
                        .WithResolver(MessagePack.Resolvers.ContractlessStandardResolver.Instance)
                        .WithSecurity(MessagePack.MessagePackSecurity.UntrustedData);
                });
        }
        static RSA privRSA = null;
        static RSA pubRSA = null;
        public static RS256Algorithm algorithm = null;

        public ApiHost()

        {
            DatabaseDiagnostics.ConfigureGlobalAggregation(
                static () => Volatile.Read(ref Properties.DATABASE_DIAGNOSTICS_ENABLED));

            privRSA = RSA.Create();
            privRSA.ImportFromEncryptedPem("-----BEGIN ENCRYPTED PRIVATE KEY-----\r\nMIIFNTBfBgkqhkiG9w0BBQ0wUjAxBgkqhkiG9w0BBQwwJAQQI8vNjiiIoO2bu50q\r\nHgo+1QICCAAwDAYIKoZIhvcNAgkFADAdBglghkgBZQMEASoEEBkB+AVirGKp2vSq\r\neXp6P0QEggTQhUAIAawwOXnodGHOfRNSfV0rLsJea9ZcGLW3ERBYkkLP7ACt0AW9\r\nZNE+jLynUlXsX/vLpey/3ZXLknLU/KkSV2cWWFneaQzMhxvBMX4KI03SbPBtFqPu\r\n9sz/DmGu16fjIvtQEOTsOEcRdq/RZwK7B89MnSuE9TWlCuw8RFzePf7AWX+zstt5\r\nlDl3dHmwEH2o7kRoRm6QUAZH/Akl7LhnluBldMg6XROYqA0rqGeE1uef7gKaFU/D\r\nH98Vxi1/j+jY9fca9BfGNuzbXemUR3BgGL+UlV21jBswnyetw2SJDvyjpE9JQWON\r\nBi2ME5iKrRy1MzgARFN677FppMSWBVGUYjUYv1jRy+Sxcd+q8n/IoqYYoNEhg5ub\r\nRi0BHJPIMkdNxTEsBn/9vSBPc61rJNd/fLC/s/huDERUjFBjfscQ+Ca7CuDAysib\r\njiiV0c7uBBNMs6280DNtt8epDJY5daQ/WhhBuDwmRUiJS8tMN0abdHmJVt4wbb5v\r\nMxuqyErgeuqEQ/rGk9QYmD1P46jc9y83eo3EQsSkGKw7MMoWtnIrTJmhM9Ei+fPs\r\nA1s1D8FUs+r4nSfrdppMEMtR450NP5CQnMkGvxxTZkqMLBYf4kICzqE8cHu7JyeT\r\nEhwON0YK+bqPsdIDCKpslIil8/B5U9SySjvYiGEVRfizZilBy9hcNz5IUKaorDmp\r\nEHGzBQjE2byLxp1D8e6nQYB5gnUQDup9suf1KA6wBYOxoAjFN7V8M+mAaLyhRre8\r\nMeCHWgUZBgsjn4xrZfOKQhS3rVz0SYdnDNmfGPO7O/PIzRWhwsM50tD3PJZD0lpr\r\n89CgbzwIgXVzdqfbjsVtAGCQkp4yz7Z4MKrekNf0plaRMnkp8c/nkLLVXOKXNmvu\r\n6XOI/7UNwTDAbvABbhr7P5irh7qRxyMAiXfQWTSY3wWEDTFG7hkJmKCLByINFgqf\r\nlrKaPRBRu3hNQnTgtVolXkHYa8XYZE16Wv9aV4soHMvT5Uj0s2WKQeNVbKYDM1oe\r\n+F1EHYfC+Z/R0oDdflZ6duOPZysV34w869wmWnAZ5OzuD7L6EOowP/vpmEh5Jd85\r\nMfWjyl2KNPLOsETmYFhJEl9IXW+E+SXg4cuVD7m/AJwMOW5DhAj3L+xlinEBxp+2\r\njU3YOnO4KdgrM5buN2tsi4mp3q2M3ndNIaatSZ7Q5OG7StTxCLVfEOXZ+qbp9Vn8\r\nMpWkgrsntgq/L7S1du0HmRB+zLTyU5mijxO1A7whwrvFgCnTKZUnoegbMcuZYLGb\r\neWYRDo5esQ13DuZA3ap2o6iK+qXCWIwlHVzit2rK0U6eU1D7jOCYsNOGIpmFNyQx\r\nBGmYSI54WpiZ9i6ncIkJT7V70uZpYj2VU7DPYHvdepUhUWqovyS4WLVwWa/5dqjC\r\noETe+Vsf20m2Mt1rNmJSe/4jY5wblSYtuCgJi1ixyTwTban+EUAEw7YrVcktdMSu\r\nvijd/j5yXa++DOCkT2xI/jdsL2J2DzZb/z5um/heQWFeBy/pQXxbyokM/IT1kKnj\r\nNT0/DPhWJPqdEF6pp2ioS1/jCS0R08jeBxGmtj8TL9PBjqmJKcOB4a96EJPxtBxg\r\n5zt1b3QqArAYwV/dgrgxZI7SJIfgf3WllglPyH9fjnngmgW7msHMzDM=\r\n-----END ENCRYPTED PRIVATE KEY-----\r\n", "blackthorn");

            pubRSA = RSA.Create();
            pubRSA.ImportFromPem("-----BEGIN PUBLIC KEY-----\r\nMIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAlGlQsfCnBpQMOrRlqtDS\r\nyWKXJX7zAz3cE2sIT/gplJxZP8B7ClGEdY92897IxvB+g02fitpgvyodeNF9FTRu\r\nzDwdeoQ6ARhOg+/wVkNhVZb7stSlOBFJ6pHsJWJaGuNeAJX4NPvvlKfsEHrzgCsl\r\nx/o8wnApkJZEVreO6ELqc44XsCgL4687huJ/4bVn1y4runmozqgBZsDUFIyyEs2r\r\n03IBk+S5El/8Odq0hUqS/zZMakhRZkf9oev8k5pg6MGCBt0en16ytrwSmQ8Ce9SL\r\naZb0z4eBssr6m+/tI2V18VFNw7fBSix566CCWbJ7FpQ+rnWM/tGvCZbotgxrkMAd\r\nIwIDAQAB\r\n-----END PUBLIC KEY-----\r\n");
            algorithm = new RS256Algorithm(pubRSA, privRSA);

            #region Config

            var builder = WebApplication.CreateBuilder();
            
            // Configure logging to disable ASP.NET Core request logging
            builder.Logging.ClearProviders();
            //builder.Logging.AddConsole();
            builder.Logging.SetMinimumLevel(LogLevel.Warning); // Only show warnings and errors
            builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning); // Suppress ASP.NET Core info/debug logs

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

            builder.Services.AddControllers();
            builder.Services.AddSignalR()
                .AddMessagePackProtocol(options =>
                {
                    options.SerializerOptions = MessagePack.MessagePackSerializerOptions.Standard
                        .WithResolver(MessagePack.Resolvers.ContractlessStandardResolver.Instance)
                        .WithSecurity(MessagePack.MessagePackSecurity.UntrustedData);
                });

            // The public HTTPS endpoint is terminated by an ingress before
            // Kestrel. Only accept X-Forwarded-For from explicitly configured
            // ingress peers; trusting this header from arbitrary clients would
            // let them spoof the rate-limit and LastLoginIP identity.
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
                    | ForwardedHeaders.XForwardedProto;
                options.ForwardLimit = 1;
                options.KnownNetworks.Clear();
                options.KnownProxies.Clear();

                string configuredProxyIps = Environment.GetEnvironmentVariable("BLACKTHORN_TRUSTED_PROXY_IPS");
                if (string.IsNullOrWhiteSpace(configuredProxyIps))
                {
                    return;
                }

                foreach (string value in configuredProxyIps.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (IPAddress.TryParse(value, out IPAddress proxyIp))
                    {
                        options.KnownProxies.Add(proxyIp);
                    }
                    else
                    {
                        log.Warn($"Ignoring invalid BLACKTHORN_TRUSTED_PROXY_IPS entry '{value}'.");
                    }
                }
            });

            //builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(9874));
            builder.WebHost.UseUrls("http://0.0.0.0:5000/");
            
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
                options.ExcludedPaths.Add("/launchererrors/report");
                options.ExcludedPaths.Add("/launcherhub");
                options.ExcludedPaths.Add("/map/request-dynamic");

                // Configure endpoint-specific limits
                // The native bridge validates visible opaque chat references.
                options.EndpointLimits["/chat/links"] = new EndpointRateLimit(600, 60);
                options.EndpointLimits["/chat/links/create"] = new EndpointRateLimit(60, 60);
                options.EndpointLimits["/market"] = new EndpointRateLimit(30, 60); // 30 requests per minute
                options.EndpointLimits["/searchmarket"] = new EndpointRateLimit(10, 30); // 10 requests per 30 seconds
                options.EndpointLimits["/delveItem"] = new EndpointRateLimit(20, 30); // 20 requests per 30 seconds
                options.EndpointLimits["/backpackItems"] = new EndpointRateLimit(20, 30); // 20 requests per 30 seconds
                options.EndpointLimits["/player-info"] = new EndpointRateLimit(30, 60); // 30 requests per minute
                options.EndpointLimits["/enhance"] = new EndpointRateLimit(10, 30); // 10 requests per 30 seconds
                // The Craft window checks for incoming offers every two seconds.
                options.EndpointLimits["/enhance/requests"] = new EndpointRateLimit(30, 30);
                options.EndpointLimits["/craft"] = new EndpointRateLimit(20, 60); // 20 requests per minute
                options.EndpointLimits["/craft/order/place"] = new EndpointRateLimit(20, 60); // 20 requests per minute
                options.EndpointLimits["/quests"] = new EndpointRateLimit(20, 60); // 20 requests per minute
                options.EndpointLimits["/wiki"] = new EndpointRateLimit(180, 60); // Debounced cached search, article navigation and indexing progress
                options.EndpointLimits["/map"] = new EndpointRateLimit(10, 30); // 10 requests per 30 seconds
                options.EndpointLimits["/mail"] = new EndpointRateLimit(20, 60); // 20 requests per minute
                options.EndpointLimits["/login"] = new EndpointRateLimit(20, 60); // 20 requests per minute
                options.EndpointLimits["/account/quick-play"] = new EndpointRateLimit(30, 60); // 30 requests per minute (the browser client's server may relay many players)
                options.EndpointLimits["/account/create"] = new EndpointRateLimit(10, 60); // 10 requests per minute
                options.EndpointLimits["/internal/session/validate"] = new EndpointRateLimit(120, 60); // Homepage session checks are bounded, but not password-login traffic
                options.EndpointLimits["/internal/account-info"] = new EndpointRateLimit(60, 60); // Internal enrichment is server-to-server
                options.EndpointLimits["/internal"] = new EndpointRateLimit(60, 60); // Safe default for other internal routes
                options.EndpointLimits["/patterns"] = new EndpointRateLimit(30, 60); // Pattern preview/apply windows make several related requests
                options.EndpointLimits["/db/items/search"] = new EndpointRateLimit(30, 60); // 20 requests per minute
                options.EndpointLimits["/forgot-password/request"] = new EndpointRateLimit(5, 60);
                options.EndpointLimits["/forgot-password/confirm"] = new EndpointRateLimit(8, 60);
                options.EndpointLimits["/account/email/start-verification"] = new EndpointRateLimit(5, 60);
                options.EndpointLimits["/account/email/confirm-verification"] = new EndpointRateLimit(8, 60);
                options.EndpointLimits["/sort-inventory"] = new EndpointRateLimit(1, 10); // 1 request per 10 seconds
                options.EndpointLimits["/move-item-from-inventory"] = new EndpointRateLimit(50, 30); // 50 request per 30 seconds
                // Gearing up a fresh character double-clicks a full bag in a burst, and each equip refetches the equipped gear.
                options.EndpointLimits["/equip-item"] = new EndpointRateLimit(20, 30);
                options.EndpointLimits["/inventory/equipped"] = new EndpointRateLimit(20, 30);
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

            // This must run before the rate limiter so launcher requests use
            // the original address restored by the trusted ingress.
            api.UseForwardedHeaders();
            api.UseCors("AllowAll");
            
            // Collect bounded, route-template based endpoint cost metrics.
            api.Use(ApiEndpointProfiler.MeasureApiRequest());
            
            // Add rate limiting middleware
            api.UseRateLimiting();

            LauncherSignalRNotifier.Configure(api.Services.GetRequiredService<IHubContext<LauncherHub, ILauncherHubClient>>());

            // Load and register all API routes using the attribute-based system
            APIRouteMgr.LoadAPIRoutes();
            APIRouteMgr.RegisterRoutes(api);
            
            if (log.IsInfoEnabled)
                log.Info("API routes registered successfully");
             
            // Market routes moved to handlers
             

            // Player-info route moved to handler
            
            // Player gold-sources route moved to handler

            // Market list route moved to handler


            // ItemsForSale route moved to handler
             
            api.MapGet("/bugs/user", async c => await GetUserBugs.Handle(c));
            api.MapGet("/bugs/agent/pending", async c => await GetAgentBugQueue.Handle(c));
            api.MapPost("/bugs/report", async c => await ReportBug.Handle(c));
            api.MapPost("/bugs/validate-report", async c => await ValidateBugReport.Handle(c));
            api.MapPost("/bugs/find-related", async c => await FindRelated.Handle(c)); 
            api.MapPost("/bugs/{ticketId}/vote", async c => await VoteOnTicket.Handle(c));
            api.MapPost("/bugs/{bugId}/edit", async c => await EditBug.Handle(c));
            api.MapPost("/feedback/report", async c => await ReportFeedback.Handle(c));
            api.MapHub<LauncherHub>("/launcherhub");
            
            // Discord webhook endpoint for thread messages
            // Discord webhook endpoint removed - now using Discord Gateway API instead
            
            api.MapGet("/admin/gameloop", async c =>
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    tick = GameLoop.ActiveService
                });

            });
 

            // Utils/discordstatus route moved to handler
            // Utils/query_clients route moved to handler

            api.MapGet("/stats/uptime", async c =>
                await c.Response.WriteAsJsonAsync(_utils.GetUptime(GameServer.Instance.StartupTime)));
             
            #region Player
            // Player routes moved to handlers
            #endregion

            #region Guild
            // Guild routes moved to handlers
            #endregion

            #region Realm
            // Realm routes moved to handlers
            #endregion

            #region Relic
            // Relic routes moved to handlers
            #endregion

            #region News
            // News routes moved to handlers
            #endregion

            #region Misc

            // Bread route moved to handler
            
            // Discord status route moved to handler
            
            // Max cap route moved to handler

            // Utils/query_clients route moved to handler
            
            // Utils/shutdown route moved to handler
            
            // Utils/discordrequired route moved to handler
            
            // Metrics/test route moved to handler
            
            // Admin/rate-limit-metrics route moved to handler
            #endregion
            

            // Create middleware to route all requests through the gameloop
            api.Use(async (context, next) => {
                if (context.Request.Path == "/" ||
                    context.Request.Path == "")
                {
                    await next();
                    return;
                }
                await next();
                /*
                // Process the request through the gameloop
                

                await ApiService.EnqueueRequest(context, async (ctx) => {
                    await next();
                });*/
            });
            
            // Start the API server. Run() blocks until the web host shuts down, which would stall the rest of
            // GameServer.Start(); StartAsync only blocks until Kestrel is listening.
            api.StartAsync().GetAwaiter().GetResult();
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
    public class AppQuestRewardItemDto
    {
        public string id_nb { get; set; }
        public int slot { get; set; }
        public string name { get; set; }
        public double utility { get; set; }
        public int model { get; set; }
        public string objectId { get; set; }
        public int object_type { get; set; }
        public int item_type { get; set; }
        public int hand { get; set; }
        public bool canUseInLeftHand { get; set; }
        public int price { get; set; }
        public int sellPrice { get; set; }
        public long secondsSinceList { get; set; }
        public int count { get; set; }
        public int level { get; set; }
        public bool isTradable { get; set; }
        public bool isTrash { get; set; }

        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus1 { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus2 { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus3 { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus4 { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus5 { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus6 { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus7 { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus8 { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus9 { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus10 { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus1Type { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus2Type { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus3Type { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus4Type { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus5Type { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus6Type { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus7Type { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus8Type { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus9Type { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int bonus10Type { get; set; }

        public int damage_type { get; set; }
        public int dps_af { get; set; }
        public int spd_abs { get; set; }
        public int condition { get; set; }
        public int maxCondition { get; set; }
        public int conditionPercent { get; set; }
        public int quality { get; set; }
        public int enhancePointsNeeded { get; set; }
        public int ownerLot { get; set; }
        public string procType { get; set; }
        public int procValue { get; set; }
        public string chargeType { get; set; }
        public int chargeValue { get; set; }
    }

    public static class AppInventoryItemDtoCache
    {
        private static readonly ConcurrentDictionary<string, AppInventoryItemTemplateSnapshot> TemplateSnapshots = new(StringComparer.OrdinalIgnoreCase);
        private static long _templateVersion = 1;

        public static void InvalidateAll()
        {
            Interlocked.Increment(ref _templateVersion);
            TemplateSnapshots.Clear();
        }

        /// <summary>
        /// Drops one template's snapshot after something changed it in place, such as an item's proc or
        /// stats growing as its enhancements awaken.
        /// </summary>
        public static void Invalidate(DbItemTemplate template)
        {
            if (template?.Id_nb == null)
                return;

            TemplateSnapshots.TryRemove($"{Volatile.Read(ref _templateVersion)}:{template.Id_nb}", out _);
        }

        public static void ApplyTemplate(AppInventoryItem target, DbItemTemplate template)
        {
            if (target == null || template == null)
            {
                return;
            }

            GetTemplateSnapshot(template).CopyTo(target);
        }

        public static AppQuestRewardItemDto CreateQuestRewardItem(DbItemTemplate template)
        {
            return template == null ? null : GetTemplateSnapshot(template).CreateQuestRewardItem();
        }

        public static long TemplateVersion => Volatile.Read(ref _templateVersion);

        internal static AppInventoryItemTemplateSnapshot GetTemplateSnapshot(DbItemTemplate template)
        {
            // Unique templates belong to one physical item and receive a new ID for every item.
            // Caching them in the process-wide dictionary retains every generated item forever.
            if (template is DbItemUnique)
                return new AppInventoryItemTemplateSnapshot(template);

            long version = Volatile.Read(ref _templateVersion);
            string key = $"{version}:{template.Id_nb}";
            return TemplateSnapshots.GetOrAdd(key, _ => new AppInventoryItemTemplateSnapshot(template));
        }
    }

    internal sealed class AppInventoryItemTemplateSnapshot
    {
        private readonly string _idNb;
        private readonly string _name;
        private readonly double _utility;
        private readonly int _model;
        private readonly int _objectType;
        private readonly int _itemType;
        private readonly int _hand;
        private readonly bool _canUseInLeftHand;
        private readonly int _price;
        private readonly int _count;
        private readonly int _level;
        private readonly bool _isTradable;
        private readonly bool _stackable;

        /// <summary>
        /// Whether the template is a random generated drop, and whether a keep forge made it. Both are fixed
        /// when a unique template is made, so they are worked out once per template. They describe a player's
        /// own copy only, so they are read where the item is known to be one rather than copied onto every DTO.
        /// </summary>
        public bool Generated { get; }
        public bool KeepForged { get; }
        private readonly bool _isTrash;
        private readonly int _bonus1;
        private readonly int _bonus2;
        private readonly int _bonus3;
        private readonly int _bonus4;
        private readonly int _bonus5;
        private readonly int _bonus6;
        private readonly int _bonus7;
        private readonly int _bonus8;
        private readonly int _bonus9;
        private readonly int _bonus10;
        private readonly int _bonus1Type;
        private readonly int _bonus2Type;
        private readonly int _bonus3Type;
        private readonly int _bonus4Type;
        private readonly int _bonus5Type;
        private readonly int _bonus6Type;
        private readonly int _bonus7Type;
        private readonly int _bonus8Type;
        private readonly int _bonus9Type;
        private readonly int _bonus10Type;
        private readonly int _damageType;
        private readonly int _dpsAf;
        private readonly int _spdAbs;
        private readonly int _condition;
        private readonly int _maxCondition;
        private readonly int _conditionPercent;
        private readonly int _quality;
        private readonly int _enhancePointsNeeded;
        private readonly string _procType;
        private readonly int _procValue;
        private readonly string _chargeType;
        private readonly int _chargeValue;
        private AppQuestRewardItemDto _questRewardItem;

        public AppInventoryItemTemplateSnapshot(DbItemTemplate template)
        {
            _idNb = template.Id_nb;
            _name = template.Name;
            _utility = template.Utility > 0 ? template.Utility : ItemUtilityCalculator.GetTotalUtility(template);
            _model = template.Model;
            _objectType = template.Object_Type;
            _itemType = template.Item_Type;
            _hand = template.Hand;
            _canUseInLeftHand = template.Hand != 1;
            _price = AppInventoryItem.CalculateDisplayPrice(template.Price, template.PackSize, template.PackSize);
            _count = template.PackSize;
            _level = template.Level;
            _isTradable = template.IsTradable;
            _stackable = template.IsStackable;
            Generated = GeneratedUniqueItem.IsGenerated(template: template);
            KeepForged = KeepReforgeService.IsKeepReforged(template: template);
            _isTrash = template.PackageID?.Contains("trashloot") == true;
            _bonus1 = template.Bonus1;
            _bonus2 = template.Bonus2;
            _bonus3 = template.Bonus3;
            _bonus4 = template.Bonus4;
            _bonus5 = template.Bonus5;
            _bonus6 = template.Bonus6;
            _bonus7 = template.Bonus7;
            _bonus8 = template.Bonus8;
            _bonus9 = template.Bonus9;
            _bonus10 = template.Bonus10;
            _bonus1Type = template.Bonus1Type;
            _bonus2Type = template.Bonus2Type;
            _bonus3Type = template.Bonus3Type;
            _bonus4Type = template.Bonus4Type;
            _bonus5Type = template.Bonus5Type;
            _bonus6Type = template.Bonus6Type;
            _bonus7Type = template.Bonus7Type;
            _bonus8Type = template.Bonus8Type;
            _bonus9Type = template.Bonus9Type;
            _bonus10Type = template.Bonus10Type;
            _damageType = template.Type_Damage;
            _dpsAf = template.DPS_AF;
            _spdAbs = template.SPD_ABS;
            _condition = template.MaxCondition;
            _maxCondition = template.MaxCondition;
            _conditionPercent = template.MaxCondition <= 0 ? 0 : 100;
            _quality = template.Quality;
            _enhancePointsNeeded = QualityAssessmentService.GetItemThresholds(template.Level).pointsNeeded;

            AppInventoryItem.GetSpellDisplay(template.ProcSpellID, out string procType, out int procValue);
            _procType = procType;
            _procValue = procValue;

            AppInventoryItem.GetSpellDisplay(template.SpellID, out string chargeType, out int chargeValue);
            _chargeType = chargeType;
            _chargeValue = chargeValue;
        }

        public void CopyTo(AppInventoryItem target)
        {
            target.id_nb = _idNb;
            target.name = _name;
            target.utility = _utility;
            target.model = _model;
            target.object_type = _objectType;
            target.item_type = _itemType;
            target.hand = _hand;
            target.canUseInLeftHand = _canUseInLeftHand;
            target.price = _price;
            target.sellPrice = 0;
            target.secondsSinceList = -1;
            target.count = _count;
            target.level = _level;
            target.isTradable = _isTradable;
            target.stackable = _stackable;
            target.isTrash = _isTrash;
            target.bonus1 = _bonus1;
            target.bonus2 = _bonus2;
            target.bonus3 = _bonus3;
            target.bonus4 = _bonus4;
            target.bonus5 = _bonus5;
            target.bonus6 = _bonus6;
            target.bonus7 = _bonus7;
            target.bonus8 = _bonus8;
            target.bonus9 = _bonus9;
            target.bonus10 = _bonus10;
            target.bonus1Type = _bonus1Type;
            target.bonus2Type = _bonus2Type;
            target.bonus3Type = _bonus3Type;
            target.bonus4Type = _bonus4Type;
            target.bonus5Type = _bonus5Type;
            target.bonus6Type = _bonus6Type;
            target.bonus7Type = _bonus7Type;
            target.bonus8Type = _bonus8Type;
            target.bonus9Type = _bonus9Type;
            target.bonus10Type = _bonus10Type;
            target.damage_type = _damageType;
            target.dps_af = _dpsAf;
            target.spd_abs = _spdAbs;
            target.condition = _condition;
            target.maxCondition = _maxCondition;
            target.conditionPercent = _conditionPercent;
            target.quality = _quality;
            target.enhancePointsNeeded = _enhancePointsNeeded;
            target.ownerLot = 0;
            target.procType = _procType;
            target.procValue = _procValue;
            target.chargeType = _chargeType;
            target.chargeValue = _chargeValue;
        }

        public AppQuestRewardItemDto CreateQuestRewardItem()
        {
            return LazyInitializer.EnsureInitialized(ref _questRewardItem, CreateQuestRewardItemCore);
        }

        private AppQuestRewardItemDto CreateQuestRewardItemCore()
        {
            return new AppQuestRewardItemDto
            {
                id_nb = _idNb,
                slot = 0,
                name = _name,
                utility = _utility,
                model = _model,
                objectId = null,
                object_type = _objectType,
                item_type = _itemType,
                hand = _hand,
                canUseInLeftHand = _canUseInLeftHand,
                price = _price,
                sellPrice = 0,
                secondsSinceList = -1,
                count = _count,
                level = _level,
                isTradable = _isTradable,
                isTrash = _isTrash,
                bonus1 = _bonus1,
                bonus2 = _bonus2,
                bonus3 = _bonus3,
                bonus4 = _bonus4,
                bonus5 = _bonus5,
                bonus6 = _bonus6,
                bonus7 = _bonus7,
                bonus8 = _bonus8,
                bonus9 = _bonus9,
                bonus10 = _bonus10,
                bonus1Type = _bonus1Type,
                bonus2Type = _bonus2Type,
                bonus3Type = _bonus3Type,
                bonus4Type = _bonus4Type,
                bonus5Type = _bonus5Type,
                bonus6Type = _bonus6Type,
                bonus7Type = _bonus7Type,
                bonus8Type = _bonus8Type,
                bonus9Type = _bonus9Type,
                bonus10Type = _bonus10Type,
                damage_type = _damageType,
                dps_af = _dpsAf,
                spd_abs = _spdAbs,
                condition = _condition,
                maxCondition = _maxCondition,
                conditionPercent = _conditionPercent,
                quality = _quality,
                enhancePointsNeeded = _enhancePointsNeeded,
                ownerLot = 0,
                procType = _procType,
                procValue = _procValue,
                chargeType = _chargeType,
                chargeValue = _chargeValue
            };
        }
    }
    public class AppInventoryItem
    {
        public AppInventoryItem()
        {
        }

        public string id_nb
        {
            get;
            set;
        }
        public int slot
        {
            get;set;
        }
        public string name
        {
            get;
            set;
        }
        public double utility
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
        public bool canUseInLeftHand
        {
            get;
            set;
        }
        public int price
        {
            get;
            set;
        }
        public int sellPrice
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
        public bool isLocked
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
        public int condition
        {
            get;
            set;
        }
        public int maxCondition
        {
            get;
            set;
        }
        public int conditionPercent
        {
            get;
            set;
        }
        // How the item looks worn (InventoryUpdate): the dye or colour, the guild emblem and the Catacombs cut.
        // The Character window's doll figure dresses from these as soon as an equip slot changes.
        public int color { get; set; }
        public int emblem { get; set; }
        public int extension { get; set; }

        public int quality
        {
            get;
            set;
        }
        public string enhancedBy
        {
            get;
            set;
        }
        public int enchancementType
        {
            get;
            set;
        }
        public string craftedBy {
            get;
            set;
        }
        public bool reforged
        {
            get;
            set;
        }
        public bool unique
        {
            get;
            set;
        }
        public bool stackable
        {
            get;
            set;
        }
        public string craftedIn
        {
            get;
            set;
        }
        public int enhancePointsNeeded
        {
            get;
            set;
        }
        public AppInventoryItemSalvageReturn salvage { get; set; }

        [System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool isVaultItem
        {
            get;
            set;
        }

        public IReadOnlyList<ItemQuestRewardSource> QuestRewards { get; set; }
        public List<MobThatDropItem> MobsThatDrop
        {
            get;
            set;
        }
        public bool locked
        {
            get;
            set;
        }
        public string unlockMessage
        {
            get;
            set;
        }
        public int ownerLot
        {
            get;
            set;
        }
        public string procType
        {
            get;
            set;
        }
        public int procValue
        {
            get;
            set;
        }
        public string chargeType
        {
            get;
            set;
        }
        public int chargeValue
        {
            get;
            set;
        }
        public static int CalculateDisplayPrice(long itemPrice, int count, int packSize)
        {
            int itemCount = Math.Max(1, count);
            int normalizedPackSize = Math.Max(1, packSize);
            long val = itemPrice * itemCount / normalizedPackSize * ServerProperties.Properties.ITEM_SELL_RATIO / 100;

            if (itemPrice == 1 && val == 0)
                val = itemPrice * itemCount / normalizedPackSize;

            return (int)val;
        }

        public static void GetSpellDisplay(int spellId, out string type, out int value)
        {
            type = null;
            value = 0;

            if (spellId <= 0)
            {
                return;
            }

            Spell spell = SkillBase.GetSpellByID(spellId);
            if (spell == null)
            {
                return;
            }

            type = SpellTypeFriendlyName(spell.SpellType.ToString());
            value = spell.Damage != 0 ? (int)spell.Damage : (int)spell.Value;
        }

        public AppInventoryItem(DbInventoryItem item)
        {
            DbItemTemplate template = item.Template;
            AppInventoryItemTemplateSnapshot snapshot = template == null ? null : AppInventoryItemDtoCache.GetTemplateSnapshot(template: template);
            snapshot?.CopyTo(target: this);

            this.id_nb = item.Id_nb;
            this.slot = item.SlotPosition;
            this.name = item.Name;
            // Generated drops and keep-forged items are always stored as their own copy, so only those
            // need either check.
            bool ownCopy = !string.IsNullOrEmpty(item.UTemplate_Id);
            this.unique = ownCopy && snapshot?.Generated == true;
            this.reforged = ownCopy && (snapshot?.KeepForged == true || KeepReforgeService.HasKeepReforgeMarks(item: item));
            if (template == null)
            {
                this.utility = item.Utility > 0 ? item.Utility : 0;
            }
            this.model = item.Model;
            this.objectId = item.ObjectId;
            this.object_type = item.Object_Type;
            this.item_type = item.Item_Type;
            this.hand = item.Hand;
            this.canUseInLeftHand = item.Hand != 1;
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
            this.condition = item.Condition;
            this.maxCondition = item.MaxCondition;
            this.conditionPercent = item.ConditionPercent;
            this.quality = item.Quality;
            this.color = item.Color;
            this.emblem = item.Emblem;
            this.extension = item.Extension;

            // Listed market items carry the seller's ask in SellPrice; show that as the pre-tax price
            // (sellPrice below is the same ask plus the market fee). Unlisted inventory items have no
            // ask, so fall back to the vendor buyback value.
            this.price = item.SellPrice > 0
                ? item.SellPrice
                : CalculateDisplayPrice(item.Price, item.Count, item.PackSize);
            sellPrice = (int)Math.Min(int.MaxValue,
                Money.GetMarketPurchasePrice(item.SellPrice, ServerProperties.Properties.MARKET_FEE_PERCENT));
            if (item.ListedTime > 0)
            {
                this.secondsSinceList = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - item.ListedTime;
            } else
            {
                this.secondsSinceList = -1;
            }
            this.count = item.Count;
            this.level = item.Level;
            this.isTradable = item.IsTradable;
            this.isTrash = item.PackageID?.Contains("trashloot") == true;
            this.isLocked = item.IsLocked;

            DbItemData itemData = item.ItemData;
            if (itemData != null)
            {
                this.enhancedBy = QualityAssessmentService.GetEnhancerDisplayText(itemData);
                this.enchancementType = itemData.BaseEnhancementType;
                // note: not currently recording the account enhanced by or account crafted by here - unsure if needed
                this.craftedBy = itemData.CraftedBy;
                this.craftedIn = itemData.CraftedInTown;
                this.enhancePointsNeeded = QualityAssessmentService.GetItemThresholds(itemData.ItemLevelPreEnhancement).pointsNeeded;

            }
            else if (template == null)
            {
                this.enhancePointsNeeded = QualityAssessmentService.GetItemThresholds(item.Level).pointsNeeded;
            }
            this.ownerLot = item.OwnerLot;

            if (template == null || item.ProcSpellID != template.ProcSpellID)
            {
                GetSpellDisplay(item.ProcSpellID, out string procSpellType, out int procSpellValue);
                this.procType = procSpellType;
                this.procValue = procSpellValue;
            }
            if (template == null || item.SpellID != template.SpellID)
            {
                GetSpellDisplay(item.SpellID, out string chargeSpellType, out int chargeSpellValue);
                this.chargeType = chargeSpellType;
                this.chargeValue = chargeSpellValue;
            }
        }

        private static string SpellTypeFriendlyName(string typeName)
        {
            return typeName switch
            {
                "AblativeArmor" => "Ablative",
                "DamageAdd" => "Damage Add",
                "DamageOverTime" => "DoT",
                "DirectDamage" => "DD",
                "PowerHeal" => "Power Heal",
                _ => typeName
            };
        }

        public AppInventoryItem(DbItemTemplate template)
        {
            AppInventoryItemDtoCache.ApplyTemplate(this, template);
        }
        public AppInventoryItem(ItemDatabaseItem template, IReadOnlySet<ushort> unlockedZoneIds,
            IReadOnlySet<string> discoveredSpecies = null) : this((DbItemTemplate)template)
        {
            List<MobThatDropItem> drops = template.MobsThatDrop ?? new List<MobThatDropItem>();
            if (!template.IsUnlocked(unlockedZoneIds, discoveredSpecies))
            {
                if (drops.Count == 0)
                {
                    unlockMessage = "Unlock";
                } else
                {
                    unlockMessage = $"Requires Tome of {drops[0].ZoneName}";
                }
                this.locked = true;
                this.name = "?";
                this.level = -1;
                this.MobsThatDrop = new List<MobThatDropItem>();
                this.bonus1 = 0;
                this.bonus2 = 0;
                this.bonus3 = 0;
                this.bonus4 = 0;
                this.bonus5 = 0;
                this.bonus6 = 0;
                this.bonus7 = 0;
                this.bonus8 = 0;
                this.bonus9 = 0;
                this.bonus10 = 0;

                this.bonus1Type = 0;
                this.bonus2Type = 0;
                this.bonus3Type = 0;
                this.bonus4Type = 0;
                this.bonus5Type = 0;
                this.bonus6Type = 0;
                this.bonus7Type = 0;
                this.bonus8Type = 0;
                this.bonus9Type = 0;
                this.bonus10Type = 0;
                this.dps_af = 0;
                this.procType = null;
                this.procValue = 0;
                this.chargeType = null;
                this.chargeValue = 0;
            } else
            {
                // Only list the monsters the player knows: every monster of a zone whose tome they hold,
                // and elsewhere only the species they dug up themselves.
                MobsThatDrop = new List<MobThatDropItem>(drops.Count);
                foreach (MobThatDropItem drop in drops)
                {
                    if (ExplorationProgressService.IsKnownDrop(drop, unlockedZoneIds, discoveredSpecies))
                        MobsThatDrop.Add(new MobThatDropItem(drop));
                }

                QuestRewards = template.QuestRewards;
                this.procType = template.ProcType;
                this.chargeType = template.ChargeType;
            }

        }
    }
    public class AppEnhancementData
    {

    }
}
