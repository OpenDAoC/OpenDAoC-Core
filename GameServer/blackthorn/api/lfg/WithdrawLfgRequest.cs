using System.Threading.Tasks;
using DOL.GS.API;
using Microsoft.AspNetCore.Http;

namespace DOL.GS;

[APIRoute(APIMethod.POST, "/lfg/withdraw-request", "Withdraw your LFG application or reservation")]
public class WithdrawLfgRequest : PlannerRouteBase
{
    protected override async Task<PlannerCommand> ReadCommand(HttpContext context)
    {
        var dto = await context.Request.ReadFromJsonAsync<WithdrawLfgRequestDto>();
        return dto == null ? null : new PlannerCommand { action = "withdraw", postingId = dto.PostingId, requestId = dto.requestId };
    }
}
public class WithdrawLfgRequestDto
{
    public string PostingId { get; set; }
    public string requestId { get; set; }
}
