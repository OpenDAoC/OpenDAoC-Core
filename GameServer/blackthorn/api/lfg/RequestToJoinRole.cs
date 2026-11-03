using System.Threading.Tasks;
using DOL.GS.API;
using Microsoft.AspNetCore.Http;

namespace DOL.GS;

[APIRoute(APIMethod.POST, "/lfg/request-to-join-role", "Apply to an LFG role")]
public class RequestToJoinRole : PlannerRouteBase
{
    protected override async Task<PlannerCommand> ReadCommand(HttpContext context)
    {
        var dto = await context.Request.ReadFromJsonAsync<RequestToJoinRoleDto>();
        return dto == null ? null : new PlannerCommand { action = "apply", postingId = dto.PostingId, roleId = dto.RoleId, characterId = dto.CharacterId };
    }
}
public class RequestToJoinRoleDto
{
    public string PostingId { get; set; }
    public string RoleId { get; set; }
    public string CharacterId { get; set; }
}
