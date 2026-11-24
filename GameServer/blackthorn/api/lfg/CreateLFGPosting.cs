using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/lfg/create-posting", "Create a new LFG posting")]
    public class CreateLFGPosting : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override bool RequiresPlayerInGame => false;
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource); 

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            CreateLFGPostingDto dto;
            try
            {
                dto = JsonConvert.DeserializeObject<CreateLFGPostingDto>(body);
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize CreateLFGPostingDto: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid request data"
                });
                taskCompletionSource.SetResult();
                return;
            }

            if (dto == null ||  string.IsNullOrEmpty(dto.characterId))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Missing request data"
                });
                taskCompletionSource.SetResult();
                return;
            }

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, responseCompletionSource, dto) = state;

                try
                {
                    var account = GameServer.Database.FindObjectByKey<DbAccount>(accountName);
                    if (account == null)
                    {
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            error = "Account not found"
                        });
                        return;
                    }

                    if (dto.ActivityType == eLFGActivityType.ServerEvent && account.PrivLevel < (uint)ePrivLevel.Admin)
                    {
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            error = "Only admins can create server event LFG postings"
                        });
                        return;
                    }

                    // Get the character data
                    var character = BTUtils.GetPlayer(dto.characterId);
                    if (character == null)
                    {
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            error = "Character data not found " + dto.characterId
                        });
                        return;
                    }
                    if (!string.Equals(character.AccountName, accountName, StringComparison.OrdinalIgnoreCase))
                    {
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            error = "Character data not found " + dto.characterId
                        });
                        return;
                    }

                    // Check if player already has a posting
                    /*
                    var existingPosting = LFGPostingService.Instance.GetPlayerPosting(player);
                    if (existingPosting != null)
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = "You already have an active posting"
                        });
                        taskCompletionSource.SetResult();
                        return;
                    }
                    */
                    string groupingMode = string.IsNullOrEmpty(dto.GroupingMode)
                        ? "roles"
                        : dto.GroupingMode;

                    // Build config from DTO
                    var normalizedNeededRoles = new List<CreateLFGPostingNeededRoleDto>();

                    // Handle different grouping modes
                    if (groupingMode == "roles")
                    {
                        // Specific roles mode: use provided roles
                        normalizedNeededRoles = (dto.NeededRoles ?? new List<CreateLFGPostingNeededRoleDto>())
                            .Where(role => role != null && role.countNeeded > 0)
                            .ToList();

                        if (normalizedNeededRoles.Count == 0)
                        {
                            normalizedNeededRoles = new List<CreateLFGPostingNeededRoleDto>
                            {
                                new CreateLFGPostingNeededRoleDto
                                {
                                    role = eLFGClassRole.Any,
                                    countNeeded = 9999
                                }
                            };
                        }
                    }
                    else if (groupingMode == "open" || groupingMode == "open-approval")
                    {
                        var requestedMaxSize = dto.MaxGroupSize > 0 ? dto.MaxGroupSize : 8;
                        var openSlotCount = Math.Max(0, requestedMaxSize - 1);

                        // Open to all modes: use Any role with maxGroupSize
                        normalizedNeededRoles = new List<CreateLFGPostingNeededRoleDto>
                        {
                            new CreateLFGPostingNeededRoleDto
                            {
                                role = eLFGClassRole.Any,
                                countNeeded = openSlotCount
                            }
                        };
                    }

                    string visibilityProblem = LfgVisibilityRules.Validate(dto.Visibility, character, false, out string visibilityGuildId);
                    if (visibilityProblem != null)
                    {
                        responseCompletionSource.SetResult(new { success = false, error = visibilityProblem });
                        return;
                    }

                    // "Now" can omit startTime from the payload; normalize defaults to current UTC.
                    var normalizedStartTime = dto.startTime <= DateTime.UnixEpoch
                        ? DateTime.UtcNow
                        : dto.startTime.ToUniversalTime();

                    var config = new LFGPostingConfig
                    {
                        ActivityType = dto.ActivityType, 
                        TimeType = dto.TimeType,
                        Objective = dto.Objective,
                        NeededRoles = normalizedNeededRoles,
                        MinLevel = dto.MinLevel,
                        MaxLevel = dto.MaxLevel,
                        AutosplitCoins = dto.AutosplitCoins,
                        AutosplitLoot = dto.AutosplitLoot, 
                        GroupingMode = groupingMode,
                        StartTime = normalizedStartTime,
                        Visibility = dto.Visibility,
                        VisibilityGuildId = visibilityGuildId,
                    };

                    // Create the posting
                    var posting = LFGPostingService.Instance.CreatePosting(character, config);

                    if (posting == null)
                    {
                        responseCompletionSource.SetResult(new
                        {
                            success = false,
                            error = "Failed to create posting. Please check your settings and try again."
                        });
                        return;
                    }

                    // Return success with posting details
                    responseCompletionSource.SetResult(new
                    {
                        success = true,
                        posting = new
                        {
                            postingId = posting.DBPosting.ObjectId,
                            creatorName = posting.DBPosting.CreatorName,
                            activityType = posting.ActivityType.ToString(), 
                            timeType = posting.TimeType.ToString(),
                            objective = posting.DBPosting.Objective,
                            neededRoles = posting.Roles,
                            minLevel = posting.DBPosting.MinLevel,
                            maxLevel = posting.DBPosting.MaxLevel,
                            autosplitCoins = posting.DBPosting.AutosplitCoins,
                            autosplitLoot = posting.DBPosting.AutosplitLoot,
                            groupingMode = posting.DBPosting.GroupingMode,
                            createdAt = LfgPostingApiMapper.AsUtcTimestamp(posting.DBPosting.CreatedAt),
                            expiresAt = LfgPostingApiMapper.AsUtcTimestamp(posting.DBPosting.ExpiresAt),
                            startTime = LfgPostingApiMapper.AsUtcTimestamp(posting.DBPosting.StartTime),
                            currentSize = posting.CurrentSize, 
                            minutesUntilExpiration = posting.MinutesUntilExpiration
                        }
                    });

                    log.Info($"[API] Created LFG posting for   {posting.ActivityType} ({posting.DBPosting.ObjectId})");
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error creating LFG posting: {ex.Message}", ex);
                    responseCompletionSource.SetResult(new
                    {
                        success = false,
                        error = "An error occurred while creating the posting"
                    });
                }

            }, (AccountName, responseCompletionSource, dto));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
            await taskCompletionSource.Task;
        }
    }

    public class CreateLFGPostingDto
    {
        public string characterId
        {
            get;
            set;
        }
        public eLFGActivityType ActivityType { get; set; } 
        public eLFGTimeType TimeType { get; set; }
        public string Objective { get; set; }
        public List<CreateLFGPostingNeededRoleDto> NeededRoles { get; set; }
        public int MinLevel { get; set; }
        public int MaxLevel { get; set; }
        public bool AutosplitCoins { get; set; }
        public bool AutosplitLoot { get; set; }
        public bool EnrollInAutogroup { get; set; }
        public DateTime startTime
        {
            get;
            set;
        }
        public string GroupingMode { get; set; } // "open", "open-approval", "roles"
        public int MaxGroupSize { get; set; }
        // LfgVisibility flags; 0 lists the group for everyone.
        public int Visibility { get; set; }
    }
    public class CreateLFGPostingNeededRoleDto
    {
        public string id
        {
            get;
            set;
        }
        public eLFGClassRole role
        {
            get;
            set;
        }
        public int countNeeded
        {
            get;
            set;
        }
    }
}


