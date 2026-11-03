using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
	[APIRoute(APIMethod.PUT, "/admin/feature-flags/{key}/accounts/{accountName}", "Grant an account access to a feature flag")]
	[APIRoute(APIMethod.DELETE, "/admin/feature-flags/{key}/accounts/{accountName}", "Remove an account grant from a feature flag")]
	public class AdminFeatureFlagAccountGrant : AdminRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			if (c.Response.HasStarted)
				return;

			string key = c.Request.RouteValues["key"]?.ToString();
			string accountName = c.Request.RouteValues["accountName"]?.ToString();
			if (key == null || !FeatureFlagService.TryGetFlagKey(key, out _))
			{
				c.Response.StatusCode = StatusCodes.Status404NotFound;
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Unsupported feature flag key" });
				return;
			}

			if (string.IsNullOrWhiteSpace(accountName) || !FeatureFlagApiHelper.TryGetIfMatch(c, out int expectedRevision))
			{
				c.Response.StatusCode = StatusCodes.Status400BadRequest;
				await c.Response.WriteAsJsonAsync(new { success = false, error = "If-Match header with the current revision is required" });
				return;
			}

			FeatureFlagMutationResult result = c.Request.Method == "PUT"
				? FeatureFlagService.AddAccountGrant(key, expectedRevision, accountName)
				: FeatureFlagService.RemoveAccountGrant(key, expectedRevision, accountName);

			if (result.Status == FeatureFlagMutationStatus.Success)
			{
				string auditType = c.Request.Method == "PUT"
					? AuditLogService.FeatureFlagAccountGranted
					: AuditLogService.FeatureFlagAccountRevoked;
				AuditLogService.Record(AdminAccountName, AdminAccountName, auditType, new { key, accountName });
			}

			await FeatureFlagApiHelper.WriteMutationResult(c, result, () => FeatureFlagApiHelper.ConfigDto(result.Config));
		}
	}
}