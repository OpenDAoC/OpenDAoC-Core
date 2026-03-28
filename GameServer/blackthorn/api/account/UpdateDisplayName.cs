using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	[APIRoute(APIMethod.POST, "/account/display-name", "Update account display name", runOnGameLoop: true)]
	public class UpdateDisplayName : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			UpdateDisplayNameDto dto = JsonConvert.DeserializeObject<UpdateDisplayNameDto>(body);

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, dto, taskCompletionSource) = state;
				if (dto == null)
				{
					await context.Response.WriteAsJsonAsync(new
					{
						success = false,
						error = "Invalid request."
					});
					taskCompletionSource.SetResult();
					return;
				}

				string error;
				bool updated = AccountFriendService.TrySetDisplayName(accountName, dto.displayName, out error);
				await context.Response.WriteAsJsonAsync(new
				{
					success = updated,
					error,
					accountHome = updated ? AccountFriendService.GetAccountHome(accountName) : null
				});
				taskCompletionSource.SetResult();
			}, (context: c, AccountName, dto, taskCompletionSource));

			await taskCompletionSource.Task;
		}
	}

	public class UpdateDisplayNameDto
	{
		public string displayName { get; set; }
	}
}