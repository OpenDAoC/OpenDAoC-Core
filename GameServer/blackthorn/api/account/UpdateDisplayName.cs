using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.Logging;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;

namespace DOL.GS
{
	[APIRoute(APIMethod.POST, "/account/display-name", "Update account display name")]
	public class UpdateDisplayName : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			UpdateDisplayNameDto dto = JsonConvert.DeserializeObject<UpdateDisplayNameDto>(body);

			if (dto == null)
			{
				await c.Response.WriteAsJsonAsync(new
				{
					success = false,
					error = "Invalid request."
				});
				taskCompletionSource.SetResult();
				return;
			}

			TaskCompletionSource<UpdateDisplayNameResult> updateCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (player, accountName, dto, updateCompletion) = state;

				try
				{
					log.Info($"UpdateDisplayName - {accountName} trying to change displayname to {dto.displayName}");
					string error;

					DbAccount account = player?.Client?.Account;
					if (account == null)
					{
						account = GameServer.Database.FindObjectByKey<DbAccount>(accountName);
					}

					bool updated = AccountFriendService.TrySetDisplayName(account, dto.displayName, out error);
					if (updated)
					{
						var templates = GameServer.Database.SelectObjects<DBTemplate>(DB.Column("AccountName").IsEqualTo(accountName));
						foreach (var template in templates)
						{
							template.DisplayName = account.DisplayName;
							GameServer.Database.SaveObject(template);
						}
					}

					updateCompletion.SetResult(new UpdateDisplayNameResult
					{
						Success = updated,
						Error = error
					});
				}
				catch (System.Exception e)
				{
					updateCompletion.SetException(e);
				}
			}, (Player, AccountName, dto, updateCompletion));

			UpdateDisplayNameResult result = await updateCompletion.Task;
			result.AccountHome = result.Success ? AccountFriendService.GetAccountHome(AccountName) : null;
			await c.Response.WriteAsJsonAsync(new
			{
				success = result.Success,
				error = result.Error,
				accountHome = result.AccountHome
			});

			taskCompletionSource.SetResult();
		}

		private sealed class UpdateDisplayNameResult
		{
			public bool Success { get; set; }
			public string Error { get; set; }
			public AccountHomeDto AccountHome { get; set; }
		}
	}

	public class UpdateDisplayNameDto
	{
		public string displayName { get; set; }
	}
}
