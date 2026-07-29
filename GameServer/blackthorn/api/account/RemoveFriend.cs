using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	[APIRoute(APIMethod.POST, "/account/friends/remove", "Remove an account friend")]
	public class RemoveFriend : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			RemoveFriendDto dto = JsonConvert.DeserializeObject<RemoveFriendDto>(body);

			if (dto == null || string.IsNullOrWhiteSpace(dto.targetIdentifier))
			{
				await c.Response.WriteAsJsonAsync(new
				{
					success = false,
					error = "Missing target name."
				});
				taskCompletionSource.SetResult();
				return;
			}

			TaskCompletionSource<AccountApiResult> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, dto, completionSource) = state;

				try
				{
					bool success = AccountFriendService.TryRemoveFriend(accountName, dto.targetIdentifier, out string message, out DOL.GS.API.Realtime.FriendGraphUpdateMessage friendUpdate, false);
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
			}, (AccountName, dto, completionSource));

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

	public class RemoveFriendDto
	{
		public string targetIdentifier { get; set; }
	}
}
