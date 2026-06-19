using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
	[APIRoute(APIMethod.GET, "/account/home", "Get launcher account home data")]
	public class GetAccountHome : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);

			TaskCompletionSource<AccountApiResult> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, completionSource) = state;

				try
				{
					AccountHomeDto home = AccountFriendService.GetAccountHome(accountName);
					completionSource.SetResult(new AccountApiResult
					{
						Success = home != null,
						AccountHome = home,
						Error = home == null ? "Account not found." : string.Empty
					});
				}
				catch (System.Exception e)
				{
					completionSource.SetException(e);
				}
			}, (AccountName, completionSource));

			AccountApiResult response = await completionSource.Task;
			await c.Response.WriteAsJsonAsync(new
			{
				success = response.Success,
				accountHome = response.AccountHome,
				error = response.Error
			});

			taskCompletionSource.SetResult();
		}
	}
}
