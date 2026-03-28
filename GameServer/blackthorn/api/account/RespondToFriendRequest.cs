using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	[APIRoute(APIMethod.POST, "/account/friends/respond", "Accept or decline an account friend request", runOnGameLoop: true)]
	public class RespondToFriendRequest : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			RespondToFriendRequestDto dto = JsonConvert.DeserializeObject<RespondToFriendRequestDto>(body);

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, dto, taskCompletionSource) = state;
				if (dto == null || string.IsNullOrWhiteSpace(dto.requesterAccountName) || string.IsNullOrWhiteSpace(dto.action))
				{
					await context.Response.WriteAsJsonAsync(new
					{
						success = false,
						error = "Missing required fields."
					});
					taskCompletionSource.SetResult();
					return;
				}

				bool accept = string.Equals(dto.action, "accept", System.StringComparison.OrdinalIgnoreCase);
				if (!accept && !string.Equals(dto.action, "decline", System.StringComparison.OrdinalIgnoreCase))
				{
					await context.Response.WriteAsJsonAsync(new
					{
						success = false,
						error = "Action must be 'accept' or 'decline'."
					});
					taskCompletionSource.SetResult();
					return;
				}

				string message;
				bool success = AccountFriendService.TryRespondToFriendRequest(accountName, dto.requesterAccountName, accept, out message);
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

	public class RespondToFriendRequestDto
	{
		public string requesterAccountName { get; set; }
		public string action { get; set; }
	}
}