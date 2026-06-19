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

        DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(AccountName);
        var result = await AccountRecoveryService.StartEmailVerificationAsync(account, dto?.email);
        AccountHomeDto accountHome = result.Success ? await GetAccountHomeFromGameLoop(AccountName) : null;

        await c.Response.WriteAsJsonAsync(new
        {
            success = result.Success,
            error = result.Error,
            cooldownSeconds = result.CooldownSeconds,
            maskedEmail = result.MaskedEmail,
            accountHome
        });
        taskCompletionSource.SetResult();
    }

    private static async Task<AccountHomeDto> GetAccountHomeFromGameLoop(string accountName)
    {
        TaskCompletionSource<AccountHomeDto> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

        GameLoopService.Instance.Post(static state =>
        {
            var (accountName, completionSource) = state;

            try
            {
                completionSource.SetResult(AccountFriendService.GetAccountHome(accountName));
            }
            catch (System.Exception e)
            {
                completionSource.SetException(e);
            }
        }, (accountName, completionSource));

        return await completionSource.Task;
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

        DbAccount account = GameServer.Database.FindObjectByKey<DbAccount>(AccountName);
        var result = AccountRecoveryService.ConfirmEmailVerification(account, dto?.code);
        AccountHomeDto accountHome = result.Success ? await GetAccountHomeFromGameLoop(AccountName) : null;

        await c.Response.WriteAsJsonAsync(new
        {
            success = result.Success,
            error = result.Error,
            accountHome
        });
        taskCompletionSource.SetResult();
    }

    private static async Task<AccountHomeDto> GetAccountHomeFromGameLoop(string accountName)
    {
        TaskCompletionSource<AccountHomeDto> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

        GameLoopService.Instance.Post(static state =>
        {
            var (accountName, completionSource) = state;

            try
            {
                completionSource.SetResult(AccountFriendService.GetAccountHome(accountName));
            }
            catch (System.Exception e)
            {
                completionSource.SetException(e);
            }
        }, (accountName, completionSource));

        return await completionSource.Task;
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
