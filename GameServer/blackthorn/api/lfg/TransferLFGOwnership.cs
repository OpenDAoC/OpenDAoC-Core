using System;
using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/lfg/transfer-ownership", "Transfer ownership of an LFG posting", runOnGameLoop: true)]
    public class TransferLFGOwnership : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override bool RequiresPlayerInGame => false;
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
            {
                taskCompletionSource.SetResult();
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            TransferOwnershipDto dto;
            try
            {
                dto = JsonConvert.DeserializeObject<TransferOwnershipDto>(body);
            }
            catch (Exception ex)
            {
                log.Error($"[API] Failed to deserialize TransferOwnershipDto: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Invalid request data"
                });
                taskCompletionSource.SetResult();
                return;
            }

            if (dto == null || string.IsNullOrEmpty(dto.PostingId) || string.IsNullOrEmpty(dto.NewOwnerCharacterId))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Missing request data"
                });
                taskCompletionSource.SetResult();
                return;
            }

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, player, taskCompletionSource, dto) = state;

                try
                {
                    if (LFGPostingService.Instance.TransferOwnership(player, dto.PostingId, dto.NewOwnerCharacterId, out var error))
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = true
                        });
                        log.Info($"[API] {player.Name} transferred LFG posting {dto.PostingId} to {dto.NewOwnerCharacterId}");
                    }
                    else
                    {
                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = false,
                            error = error
                        });
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"[API] Error transferring LFG posting ownership: {ex.Message}", ex);
                    await context.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "An error occurred while transferring ownership"
                    });
                }

                taskCompletionSource.SetResult();
            }, (context: c, Player, taskCompletionSource, dto));

            await taskCompletionSource.Task;
        }
    }

    public class TransferOwnershipDto
    {
        public string PostingId { get; set; }
        public string NewOwnerCharacterId { get; set; }
    }
}
