using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
	[APIRoute(APIMethod.GET, "/account/current-character", "Get the current active in-game character for the authenticated account")]
	public class GetCurrentCharacter : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame => false;

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			if (c.Response.HasStarted)
				return;

			TaskCompletionSource<CurrentCharacterDto> currentCharacterTask = new(TaskCreationOptions.RunContinuationsAsynchronously);

			GameLoopService.Instance.Post(static state =>
			{
				var (accountName, currentCharacterTask) = state;

				try
				{
					GameClient client = ClientService.Instance.GetClientFromAccountName(accountName);
					BTPlayer player = client?.Player as BTPlayer;

					if (player == null
						|| player.Client?.ClientState != GameClient.eClientState.Playing
						|| player.ObjectState != GameObject.eObjectState.Active)
					{
						currentCharacterTask.SetResult(CurrentCharacterDto.Offline());
						return;
					}

					currentCharacterTask.SetResult(new CurrentCharacterDto
					{
						isOnline = true,
						characterId = player.InternalID,
						characterName = player.Name,
						level = player.Level,
						className = player.CharacterClass?.Name,
						zoneId = player.CurrentZone?.ZoneSkinID,
						zoneName = player.CurrentZone?.Description
					});
				}
				catch (System.Exception e)
				{
					currentCharacterTask.SetException(e);
				}
			}, (AccountName, currentCharacterTask));

			CurrentCharacterDto response = await currentCharacterTask.Task;
			await c.Response.WriteAsJsonAsync(response);
			taskCompletionSource.SetResult();
		}
	}

	public sealed class CurrentCharacterDto
	{
		public bool isOnline { get; set; }
		public string characterId { get; set; }
		public string characterName { get; set; }
		public int? level { get; set; }
		public string className { get; set; }
		public int? zoneId { get; set; }
		public string zoneName { get; set; }

		public static CurrentCharacterDto Offline()
		{
			return new CurrentCharacterDto
			{
				isOnline = false,
				characterId = null,
				characterName = null,
				level = null,
				className = null,
				zoneId = null,
				zoneName = null
			};
		}
	}
}
