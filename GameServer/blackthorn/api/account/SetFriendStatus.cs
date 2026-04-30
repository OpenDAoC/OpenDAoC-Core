using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	[APIRoute(APIMethod.POST, "/account/status", "Update account friend status", runOnGameLoop: true)]
	public class SetFriendStatus : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			SetFriendStatusDto dto = JsonConvert.DeserializeObject<SetFriendStatusDto>(body);

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, dto, taskCompletionSource) = state;
				bool success = false;
				string error = string.Empty;

				if (dto != null)
					success = AccountFriendService.TrySetStatus(accountName, dto.statusText, out error);

				await context.Response.WriteAsJsonAsync(new
				{
					success,
					error = success ? string.Empty : error,
					accountHome = success ? AccountFriendService.GetAccountHome(accountName) : null
				});
				taskCompletionSource.SetResult();
			}, (context: c, AccountName, dto, taskCompletionSource));

			await taskCompletionSource.Task;
		}
	}

	public class SetFriendStatusDto
	{
		public string statusText { get; set; }
	}
}