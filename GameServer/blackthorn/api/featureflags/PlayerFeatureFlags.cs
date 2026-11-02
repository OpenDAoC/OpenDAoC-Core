using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
	[APIRoute(APIMethod.GET, "/feature-flags", "Get effective feature flag values for the caller")]
	public class PlayerFeatureFlags : InGameRouteHandler
	{
		public override bool RequiresPlayerInGame
		{
			get { return false; }
		}

		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			if (c.Response.HasStarted || string.IsNullOrEmpty(AccountName))
				return;

			string characterId = c.Request.Query["characterId"].ToString();
			if (!string.IsNullOrEmpty(characterId))
			{
				DbCoreCharacter character = DOLDB<DbCoreCharacter>.FindObjectByKey(characterId);
				if (character == null || !string.Equals(character.AccountName, AccountName, StringComparison.OrdinalIgnoreCase))
				{
					c.Response.StatusCode = StatusCodes.Status403Forbidden;
					await c.Response.WriteAsJsonAsync(new { success = false, error = "Character does not belong to the caller" });
					return;
				}
			}

			DbAccount account = DOLDB<DbAccount>.SelectObject(DB.Column("Name").IsEqualTo(AccountName));
			uint privLevel = account?.PrivLevel ?? (uint)(AccountPrivLevel ?? (int)ePrivLevel.Player);

			IReadOnlyList<FeatureFlagEvaluation> evaluations = FeatureFlagService.EvaluateAll(
				AccountName,
				privLevel,
				string.IsNullOrEmpty(characterId) ? null : characterId);

			await c.Response.WriteAsJsonAsync(new
			{
				success = true,
				flags = evaluations.Select(evaluation => FeatureFlagApiHelper.PlayerEvaluationDto(evaluation)).ToList()
			});
		}
	}
}