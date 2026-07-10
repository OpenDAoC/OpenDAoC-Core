using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	[APIRoute(APIMethod.POST, "/account/friends/request", "Send an account friend request")]
	public class SendFriendRequest : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			SendFriendRequestDto dto = JsonConvert.DeserializeObject<SendFriendRequestDto>(body);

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
					FriendOperationResult result = AccountFriendService.SendFriendRequest(accountName, dto.targetIdentifier);
					completionSource.SetResult(new AccountApiResult
					{
						Success = result.Success,
						Message = result.Message,
						Error = result.Success ? string.Empty : result.Message
					});
				}
				catch (System.Exception e)
				{
					completionSource.SetException(e);
				}
			}, (AccountName, dto, completionSource));

			AccountApiResult response = await completionSource.Task;
			response.AccountHome = response.Success ? AccountFriendService.GetAccountHome(AccountName) : null;
			await c.Response.WriteAsJsonAsync(new
			{
				success = response.Success,
				message = response.Message,
				error = response.Error,
				accountHome = response.AccountHome
			});

			taskCompletionSource.SetResult();
		}
	}

	public class SendFriendRequestDto
	{
		public string targetIdentifier { get; set; }
	}
}
