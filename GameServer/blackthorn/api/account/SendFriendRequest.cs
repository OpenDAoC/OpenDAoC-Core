using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	[APIRoute(APIMethod.POST, "/account/friends/request", "Send an account friend request", runOnGameLoop: true)]
	public class SendFriendRequest : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			SendFriendRequestDto dto = JsonConvert.DeserializeObject<SendFriendRequestDto>(body);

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

				FriendOperationResult result = AccountFriendService.SendFriendRequest(accountName, dto.targetIdentifier);
				await context.Response.WriteAsJsonAsync(new
				{
					success = result.Success,
					message = result.Message,
					error = result.Success ? string.Empty : result.Message,
					accountHome = result.Success ? AccountFriendService.GetAccountHome(accountName) : null
				});
				taskCompletionSource.SetResult();
			}, (context: c, AccountName, dto, taskCompletionSource));

			await taskCompletionSource.Task;
		}
	}

	public class SendFriendRequestDto
	{
		public string targetIdentifier { get; set; }
	}
}
