using System.IO;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS;

[APIRoute(APIMethod.POST, "/account/email/start-verification", "Start account email verification")]
public class StartEmailVerification : InGameRouteHandler
{
    public override bool RequiresPlayerInGame => false;

    public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
    {
        await base.HandleRequest(c, taskCompletionSource);
        using var reader = new StreamReader(c.Request.Body);
        StartEmailVerificationDto dto = JsonConvert.DeserializeObject<StartEmailVerificationDto>(await reader.ReadToEndAsync());

        GameLoopService.Instance.Post(async state =>
        {
            var (context, accountName, payload, tcs) = state;
            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(accountName);
            var result = await AccountRecoveryService.StartEmailVerificationAsync(account, payload?.email);
            await context.Response.WriteAsJsonAsync(new
            {
                success = result.Success,
                error = result.Error,
                cooldownSeconds = result.CooldownSeconds,
                maskedEmail = result.MaskedEmail,
                accountHome = result.Success ? AccountFriendService.GetAccountHome(accountName) : null
            });
            tcs.SetResult();
        }, (context: c, accountName: AccountName, payload: dto, tcs: taskCompletionSource));

        await taskCompletionSource.Task;
    }
}

[APIRoute(APIMethod.POST, "/account/email/confirm-verification", "Confirm account email verification")]
public class ConfirmEmailVerification : InGameRouteHandler
{
    public override bool RequiresPlayerInGame => false;

    public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
    {
        await base.HandleRequest(c, taskCompletionSource);
        using var reader = new StreamReader(c.Request.Body);
        ConfirmEmailVerificationDto dto = JsonConvert.DeserializeObject<ConfirmEmailVerificationDto>(await reader.ReadToEndAsync());

        GameLoopService.Instance.Post(async state =>
        {
            var (context, accountName, payload, tcs) = state;
            DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(accountName);
            var result = AccountRecoveryService.ConfirmEmailVerification(account, payload?.code);
            await context.Response.WriteAsJsonAsync(new
            {
                success = result.Success,
                error = result.Error,
                accountHome = result.Success ? AccountFriendService.GetAccountHome(accountName) : null
            });
            tcs.SetResult();
        }, (context: c, accountName: AccountName, payload: dto, tcs: taskCompletionSource));

        await taskCompletionSource.Task;
    }
}

public class StartEmailVerificationDto
{
    public string email { get; set; }
}

public class ConfirmEmailVerificationDto
{
    public string code { get; set; }
}
