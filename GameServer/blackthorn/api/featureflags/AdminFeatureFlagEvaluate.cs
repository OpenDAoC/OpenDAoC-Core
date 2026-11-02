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
	[APIRoute(APIMethod.GET, "/admin/feature-flags/evaluate", "Evaluate all feature flags for a character and explain the matching rules")]
	public class AdminFeatureFlagEvaluate : AdminRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			if (c.Response.HasStarted)
				return;

			string characterId = c.Request.Query["characterId"].ToString();
			if (string.IsNullOrWhiteSpace(characterId))
			{
				c.Response.StatusCode = StatusCodes.Status400BadRequest;
				await c.Response.WriteAsJsonAsync(new { success = false, error = "characterId is required" });
				return;
			}

			DbCoreCharacter character = DOLDB<DbCoreCharacter>.FindObjectByKey(characterId);
			if (character == null)
			{
				c.Response.StatusCode = StatusCodes.Status404NotFound;
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Character not found" });
				return;
			}

			DbAccount account = DOLDB<DbAccount>.SelectObject(DB.Column("Name").IsEqualTo(character.AccountName));
			string accountName = account?.Name ?? character.AccountName;
			uint privLevel = account?.PrivLevel ?? (uint)ePrivLevel.Player;

			IReadOnlyList<FeatureFlagEvaluation> evaluations = FeatureFlagService.EvaluateAll(accountName, privLevel, characterId);
			await c.Response.WriteAsJsonAsync(new
			{
				success = true,
				characterId = character.ObjectId,
				accountName,
				privLevel = (int)privLevel,
				flags = evaluations.Select(evaluation => FeatureFlagApiHelper.EvaluationDto(evaluation)).ToList()
			});
		}
	}
}