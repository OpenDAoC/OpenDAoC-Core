using System;
using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/toggle-game-effect-icons", "Show or hide the player's game effect icons")]
    public class ToggleGameEffectIcons : InGameRouteHandler
    {
        public override bool RequiresPlayerInGame => false;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (c.Response.HasStarted || string.IsNullOrWhiteSpace(AccountName))
            {
                taskCompletionSource.SetResult();
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            string body = await reader.ReadToEndAsync();

            ToggleGameEffectIconsDto dto = JsonConvert.DeserializeObject<ToggleGameEffectIconsDto>(body);

            if (dto == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "hidden is required"
                });
                taskCompletionSource.SetResult();
                return;
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (accountName, dto, completionSource) = state;

                try
                {
                    bool hidden = dto.hidden;
                    bool success = TrySetGameEffectIconsHidden(accountName, hidden, out string error);

                    completionSource.SetResult(new
                    {
                        success,
                        hidden,
                        error
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (AccountName, dto, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        private static bool TrySetGameEffectIconsHidden(string accountName, bool hidden, out string error)
        {
            error = string.Empty;
            string normalizedAccountName = accountName?.Trim();

            if (string.IsNullOrWhiteSpace(normalizedAccountName))
            {
                error = "Account not found.";
                return false;
            }

            GameClient client = ClientService.Instance.GetClientFromAccountName(normalizedAccountName);
            GamePlayer player = client?.Player;

            if (player != null)
            {
                player.HideGameEffectIcons = hidden;
                GameServer.Database.SaveObject(client.Account);

                if (player.effectListComponent is PlayerEffectListComponent effects)
                {
                    // Going hidden clears whatever the client is showing; going visible re-sends everything it
                    // missed while suppressed.
                    if (hidden)
                        effects.ClearClientIcons();
                    else
                        effects.RefreshClientIcons();
                }

                return true;
            }

            DbAccount account = client?.Account ?? GameServer.Database.FindObjectByKey<DbAccount>(normalizedAccountName);

            if (account == null)
            {
                error = "Account not found.";
                return false;
            }

            account.HideGameEffectIcons = hidden;
            GameServer.Database.SaveObject(account);
            return true;
        }
    }

    public class ToggleGameEffectIconsDto
    {
        // true hides the game client's effect icons, false shows them.
        public bool hidden
        {
            get;
            set;
        }
    }
}
