using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	[APIRoute(APIMethod.POST, "/account/friends/favourite", "Set favourite friend state", runOnGameLoop: true)]
	public class SetFavouriteFriend : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			SetFavouriteFriendDto dto = JsonConvert.DeserializeObject<SetFavouriteFriendDto>(body);

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, dto, taskCompletionSource) = state;
				bool success = false;
				string error = string.Empty;

				if (dto != null)
					success = AccountFriendService.TrySetFavorite(accountName, dto.friendAccountName, dto.isFavorite, out error);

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

	public class SetFavouriteFriendDto
	{
		public string friendAccountName { get; set; }
		public bool isFavorite { get; set; }
	}
}