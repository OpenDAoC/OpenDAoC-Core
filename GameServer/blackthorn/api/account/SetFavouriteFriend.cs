using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	[APIRoute(APIMethod.POST, "/account/friends/favourite", "Set favourite friend state")]
	public class SetFavouriteFriend : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			SetFavouriteFriendDto dto = JsonConvert.DeserializeObject<SetFavouriteFriendDto>(body);

			TaskCompletionSource<AccountApiResult> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, dto, completionSource) = state;

				try
				{
					bool success = false;
					string error = string.Empty;

					if (dto != null)
						success = AccountFriendService.TrySetFavorite(accountName, dto.friendId, dto.isFavorite, out error);

					completionSource.SetResult(new AccountApiResult
					{
						Success = success,
						Error = success ? string.Empty : error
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
				error = response.Error,
				accountHome = response.AccountHome
			});

			taskCompletionSource.SetResult();
		}
	}

	public class SetFavouriteFriendDto
	{
		public string friendId { get; set; }
		public bool isFavorite { get; set; }
	}
}
