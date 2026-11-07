using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    // The BTUI Character window reads this when it shows and every 15 s while it stays shown. Each read holds the
    // pushes on for a while (PlayerWebSocket.BuildCharacterSheetForWindow): a fresh sheet
    // (BTWebSocketMessageType.CharacterSheet) whenever the classic stats, resists or armour packets go out.
    [APIRoute(APIMethod.GET, "/character-sheet", "Get the player's attributes, resists and combat summary")]
    public class GetCharacterSheet : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);

            BTPlayer player = Player;
            if (player == null)
                return;

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, completionSource) = state;

                try
                {
                    CharacterSheetDto sheet = player.WebSocket?.BuildCharacterSheetForWindow() ?? CharacterSheet.Build(player);
                    completionSource.SetResult(new { success = true, sheet });
                }
                catch
                {
                    completionSource.SetResult(new { success = false, error = "Failed to read the character sheet" });
                }
            }, (player, completionSource));

            object response = await completionSource.Task;
            await c.Response.WriteAsJsonAsync(response);
            taskCompletionSource.SetResult();
        }
    }
}
