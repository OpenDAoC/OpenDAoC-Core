using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	[APIRoute(APIMethod.POST, "/account/friends/respond", "Accept or decline an account friend request")]
	public class RespondToFriendRequest : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			RespondToFriendRequestDto dto = JsonConvert.DeserializeObject<RespondToFriendRequestDto>(body);

			if (dto == null || string.IsNullOrWhiteSpace(dto.requestId) || string.IsNullOrWhiteSpace(dto.action))
			{
				await c.Response.WriteAsJsonAsync(new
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
				await c.Response.WriteAsJsonAsync(new
				{
					success = false,
					error = "Action must be 'accept' or 'decline'."
				});
				taskCompletionSource.SetResult();
				return;
			}

			TaskCompletionSource<AccountApiResult> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, requestId, accept, completionSource) = state;

				try
				{
					bool success = AccountFriendService.TryRespondToFriendRequest(accountName, requestId, accept, out string message, out DOL.GS.API.Realtime.FriendGraphUpdateMessage friendUpdate, false);
					completionSource.SetResult(new AccountApiResult
					{
						Success = success,
						Message = message,
						Error = success ? string.Empty : message,
						FriendUpdate = friendUpdate
					});
				}
				catch (System.Exception e)
				{
					completionSource.SetException(e);
				}
			}, (AccountName, dto.requestId, accept, completionSource));

			AccountApiResult response = await completionSource.Task;
			await c.Response.WriteAsJsonAsync(new
			{
				success = response.Success,
				message = response.Message,
				error = response.Error,
				friendUpdate = response.FriendUpdate
			});

			taskCompletionSource.SetResult();
		}
	}

	public class RespondToFriendRequestDto
	{
		public string requestId { get; set; }
		public string action { get; set; }
	}
}
