using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	[APIRoute(APIMethod.POST, "/account/friends/remove", "Remove an account friend", runOnGameLoop: true)]
	public class RemoveFriend : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			RemoveFriendDto dto = JsonConvert.DeserializeObject<RemoveFriendDto>(body);

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, dto, taskCompletionSource) = state;
				if (dto == null || string.IsNullOrWhiteSpace(dto.targetIdentifier))
				{
					await context.Response.WriteAsJsonAsync(new
					{
						success = false,
						error = "Missing target name."
					});
					taskCompletionSource.SetResult();
					return;
				}

				bool success = AccountFriendService.TryRemoveFriend(accountName, dto.targetIdentifier, out string message);
				await context.Response.WriteAsJsonAsync(new
				{
					success,
					message,
					error = success ? string.Empty : message,
					accountHome = success ? AccountFriendService.GetAccountHome(accountName) : null
				});
				taskCompletionSource.SetResult();
			}, (context: c, AccountName, dto, taskCompletionSource));

			await taskCompletionSource.Task;
		}
	}

	public class RemoveFriendDto
	{
		public string targetIdentifier { get; set; }
	}
}
