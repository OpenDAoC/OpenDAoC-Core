using System.Threading.Tasks;
using DOL.GS.API;
using Microsoft.AspNetCore.Http;

namespace DOL.GS;

[APIRoute(APIMethod.POST, "/lfg/manage-request", "Accept or reject LFG applications")]
public class ManageLfgRequest : PlannerRouteBase
{
    protected override async Task<PlannerCommand> ReadCommand(HttpContext context)
    {
        var dto = await context.Request.ReadFromJsonAsync<ManageLfgRequestDto>();
        return dto == null ? null : new PlannerCommand { action = dto.Action is "accept" or "reject" ? dto.Action : "invalid", postingId = dto.PostingId, requestId = dto.requestId };
    }
}
public class ManageLfgRequestDto
{
    public string PostingId { get; set; }
    public string requestId { get; set; }
    public string Action { get; set; }
}
