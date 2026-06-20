using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	[APIRoute(APIMethod.POST, "/account/privacy", "Update account friend privacy mode")]
	public class SetFriendPrivacyMode : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			SetFriendPrivacyModeDto dto = JsonConvert.DeserializeObject<SetFriendPrivacyModeDto>(body);

			TaskCompletionSource<AccountApiResult> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, dto, completionSource) = state;

				try
				{
					bool success = false;
					string error = string.Empty;

					if (dto != null)
						success = AccountFriendService.TrySetPrivacyMode(accountName, dto.privacyMode, out error);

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

	public class SetFriendPrivacyModeDto
	{
		public bool privacyMode { get; set; }
	}
}
