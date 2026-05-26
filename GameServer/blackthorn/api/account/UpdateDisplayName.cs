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

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, player, accountName, dto, taskCompletionSource) = state;
				if (dto == null)
				{
					await context.Response.WriteAsJsonAsync(new
					{
						success = false,
						error = "Invalid request."
					});
					taskCompletionSource.SetResult();
					return;
				}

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

				await context.Response.WriteAsJsonAsync(new
				{
					success = updated,
					error,
					accountHome = updated ? AccountFriendService.GetAccountHome(accountName) : null
				});
				taskCompletionSource.SetResult();
			}, (context: c, Player, AccountName, dto, taskCompletionSource));

			await taskCompletionSource.Task;
		}
	}

	public class UpdateDisplayNameDto
	{
		public string displayName { get; set; }
	}
}
