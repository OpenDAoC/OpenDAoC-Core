using System.IO;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
	[APIRoute(APIMethod.POST, "/account/character-page", "Set the character selection page")]
	public class SetCharacterPage : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			SetCharacterPageDto dto = JsonConvert.DeserializeObject<SetCharacterPageDto>(body);

			if (dto == null || dto.page < 1 || dto.page > 2)
			{
				await c.Response.WriteAsJsonAsync(new
				{
					success = false,
					error = "Invalid page number. Must be 1 or 2."
				});
				taskCompletionSource.SetResult();
				return;
			}

			TaskCompletionSource<AccountApiResult> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, page, completionSource) = state;

				try
				{
					// Try to get the in-memory GameClient first. If not connected, fall back to DB.
					GameClient client = ClientService.Instance.GetClientFromAccountName(accountName);

					DbAccount account = client?.Account ?? GameServer.Database.FindObjectByKey<DbAccount>(accountName);
					if (account == null)
					{
						completionSource.SetResult(new AccountApiResult
						{
							Success = false,
							Error = "Account not found."
						});
						return;
					}

					if (client != null)
						client.CharacterPage = page;

					// Save immediately; deferring to disconnect can lose ordering across reconnects.
					DbAccountXCustomParam existing = System.Array.Find(account.CustomParams ?? [], p => p.KeyName == "CharacterPage");
					if (existing != null)
					{
						existing.Value = page.ToString();
						GameServer.Database.SaveObject(existing);
					}
					else
					{
						var newParam = new DbAccountXCustomParam(account.Name, "CharacterPage", page.ToString());
						GameServer.Database.AddObject(newParam);
						var current = account.CustomParams ?? [];
						var extended = new DbAccountXCustomParam[current.Length + 1];
						System.Array.Copy(current, extended, current.Length);
						extended[current.Length] = newParam;
						account.CustomParams = extended;
					}

					completionSource.SetResult(new AccountApiResult
					{
						Success = true,
						Error = string.Empty,
						CharacterPage = page
					});
				}
				catch (System.Exception e)
				{
					completionSource.SetException(e);
				}
			}, (AccountName, dto.page, completionSource));

			AccountApiResult response = await completionSource.Task;
			await c.Response.WriteAsJsonAsync(new
			{
				success = response.Success,
				error = response.Error,
				characterPage = response.CharacterPage
			});

			taskCompletionSource.SetResult();
		}
	}

	public class SetCharacterPageDto
	{
		public int page { get; set; }
	}
}
