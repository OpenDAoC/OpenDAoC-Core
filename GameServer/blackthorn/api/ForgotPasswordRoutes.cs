using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler.Client.v168;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS;

[APIRoute(APIMethod.POST, "/forgot-password/request", "Request a password reset code")]
public class ForgotPasswordRequestRoute : IAPIRouteHandler
{
    public async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
    {
        using var reader = new StreamReader(c.Request.Body);
        ForgotPasswordRequestDto dto = JsonConvert.DeserializeObject<ForgotPasswordRequestDto>(await reader.ReadToEndAsync());
        var result = await AccountRecoveryService.StartPasswordResetAsync(dto?.identifier);
        await c.Response.WriteAsJsonAsync(new
        {
            success = true,
            cooldownSeconds = result.CooldownSeconds,
            error = string.Empty
        });
    }
}

[APIRoute(APIMethod.POST, "/forgot-password/confirm", "Confirm password reset")]
public class ForgotPasswordConfirmRoute : IAPIRouteHandler
{
    public async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
    {
        using var reader = new StreamReader(c.Request.Body);
        ForgotPasswordConfirmDto dto = JsonConvert.DeserializeObject<ForgotPasswordConfirmDto>(await reader.ReadToEndAsync());
        var result = AccountRecoveryService.ConfirmPasswordReset(dto?.identifier, dto?.code, dto?.newPassword);
        await c.Response.WriteAsJsonAsync(new
        {
            success = result.Success,
            error = result.Error
        });
    }
}

public class ForgotPasswordRequestDto
{
    public string identifier { get; set; }
}

public class ForgotPasswordConfirmDto
{
    public string identifier { get; set; }
    public string code { get; set; }
    public string newPassword { get; set; }
}
