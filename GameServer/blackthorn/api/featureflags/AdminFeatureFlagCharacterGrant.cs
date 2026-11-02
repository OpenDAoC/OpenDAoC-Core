using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
	[APIRoute(APIMethod.PUT, "/admin/feature-flags/{key}/characters/{characterId}", "Grant a character access to a feature flag")]
	[APIRoute(APIMethod.DELETE, "/admin/feature-flags/{key}/characters/{characterId}", "Remove a character grant from a feature flag")]
	public class AdminFeatureFlagCharacterGrant : AdminRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			if (c.Response.HasStarted)
				return;

			string key = c.Request.RouteValues["key"]?.ToString();
			string characterId = c.Request.RouteValues["characterId"]?.ToString();
			if (key == null || !FeatureFlagService.TryGetFlagKey(key, out _))
			{
				c.Response.StatusCode = StatusCodes.Status404NotFound;
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Unsupported feature flag key" });
				return;
			}

			if (string.IsNullOrWhiteSpace(characterId) || !FeatureFlagApiHelper.TryGetIfMatch(c, out int expectedRevision))
			{
				c.Response.StatusCode = StatusCodes.Status400BadRequest;
				await c.Response.WriteAsJsonAsync(new { success = false, error = "If-Match header with the current revision is required" });
				return;
			}

			FeatureFlagMutationResult result = c.Request.Method == "PUT"
				? FeatureFlagService.AddCharacterGrant(key, expectedRevision, characterId)
				: FeatureFlagService.RemoveCharacterGrant(key, expectedRevision, characterId);

			if (result.Status == FeatureFlagMutationStatus.Success)
			{
				string auditType = c.Request.Method == "PUT"
					? AuditLogService.FeatureFlagCharacterGranted
					: AuditLogService.FeatureFlagCharacterRevoked;
				AuditLogService.Record(AdminAccountName, AdminAccountName, auditType, new { key, characterId });
			}

			await FeatureFlagApiHelper.WriteMutationResult(c, result, () => FeatureFlagApiHelper.ConfigDto(result.Config));
		}
	}
}