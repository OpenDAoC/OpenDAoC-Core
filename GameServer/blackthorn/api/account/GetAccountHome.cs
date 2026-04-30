using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
	[APIRoute(APIMethod.GET, "/account/home", "Get launcher account home data", runOnGameLoop: true)]
	public class GetAccountHome : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, taskCompletionSource) = state;
				AccountHomeDto home = AccountFriendService.GetAccountHome(accountName);
				await context.Response.WriteAsJsonAsync(new
				{
					success = home != null,
					accountHome = home,
					error = home == null ? "Account not found." : string.Empty
				});
				taskCompletionSource.SetResult();
			}, (context: c, AccountName, taskCompletionSource));

			await taskCompletionSource.Task;
		}
	}
}