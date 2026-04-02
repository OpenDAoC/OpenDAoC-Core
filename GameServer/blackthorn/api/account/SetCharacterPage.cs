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
	[APIRoute(APIMethod.POST, "/account/character-page", "Set the character selection page", runOnGameLoop: true)]
	public class SetCharacterPage : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();
			SetCharacterPageDto dto = JsonConvert.DeserializeObject<SetCharacterPageDto>(body);

			GameLoopService.Instance.Post(static async state =>
			{
				var (context, accountName, dto, taskCompletionSource) = state;
				if (dto == null || dto.page < 1 || dto.page > 2)
				{
					await context.Response.WriteAsJsonAsync(new
					{
						success = false,
						error = "Invalid page number. Must be 1 or 2."
					});
					taskCompletionSource.SetResult();
					return;
				}

				// Use the already-connected GameClient — DbAccount and its CustomParams are
				// already loaded in memory via Relation(AutoLoad=true). No DB fetch needed.
				string token = BlackthornWebSocket.GetAccountToken(accountName);
				BlackthornWebSocket.TokenXPlayer.TryGetValue(token ?? string.Empty, out BTPlayer btPlayer);
				GameClient client = btPlayer?.Client;
				if (client?.Account == null)
				{
					await context.Response.WriteAsJsonAsync(new
					{
						success = false,
						error = "You must be connected to the game server to change your character page."
					});
					taskCompletionSource.SetResult();
					return;
				}

				client.CharacterPage = dto.page;

				// Update in-memory and save the single row immediately.
				// Deferring to disconnect is unsafe: the player could reconnect before the save runs.
				DbAccountXCustomParam existing = System.Array.Find(client.Account.CustomParams ?? [], p => p.KeyName == "CharacterPage");
				if (existing != null)
				{
					existing.Value = dto.page.ToString();
					GameServer.Database.SaveObject(existing);
				}
				else
				{
					var newParam = new DbAccountXCustomParam(client.Account.Name, "CharacterPage", dto.page.ToString());
					GameServer.Database.AddObject(newParam);
					var current = client.Account.CustomParams ?? [];
					var extended = new DbAccountXCustomParam[current.Length + 1];
					System.Array.Copy(current, extended, current.Length);
					extended[current.Length] = newParam;
					client.Account.CustomParams = extended;
				}

				await context.Response.WriteAsJsonAsync(new
				{
					success = true,
					error = string.Empty,
					characterPage = dto.page
				});
				taskCompletionSource.SetResult();
			}, (context: c, AccountName, dto, taskCompletionSource));

			await taskCompletionSource.Task;
		}
	}

	public class SetCharacterPageDto
	{
		public int page { get; set; }
	}
}
