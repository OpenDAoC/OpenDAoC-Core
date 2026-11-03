using System.Collections.Generic;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/mail/claim-all", "Claim all mail items")]
    public class ClaimAllMail : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource completion)
        {
            await base.HandleRequest(c, completion);
            if (Player == null) return;
            if (!CharacterModeRules.CanUseSharedEconomy(Player, true))
            { await c.Response.WriteAsJsonAsync(new { success = false, error = "Character cannot claim mail" }); return; }
            // Account state is read on the API thread; each claim revalidates ownership and its
            // persisted claimed flag on the game loop, so overlapping requests cannot pay twice.
            IList<DBMail> mail = GameServer.Database.SelectObjects<DBMail>(DB.Column("OwnerID").IsEqualTo(Player.InternalID)
                .And(DB.Column("IsClaimed").IsEqualTo(false)));
            TaskCompletionSource<object> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
            GameLoopService.Instance.Post(static state =>
            {
                var (player, mail, result) = state;
                try
                {
                    int claimed = 0;
                    string error = null;
                    try
                    {
                        foreach (DBMail entry in mail)
                        {
                            if (!PlayerMarketService.Claim(player, entry, out error, save: false))
                                break;
                            claimed++;
                        }
                    }
                    finally
                    {
                        // One save for the lot, also when a later mail failed or threw.
                        if (claimed > 0)
                            PlayerMarketService.SaveAfterClaims(player);
                    }
                    result.SetResult(error == null ? (object) new { success = true, claimed } : new { success = false, claimed, error });
                }
                catch (System.Exception ex) { result.SetException(ex); }
            }, (Player, mail, result));
            await c.Response.WriteAsJsonAsync(await result.Task);
            completion.TrySetResult();
        }
    }
}
