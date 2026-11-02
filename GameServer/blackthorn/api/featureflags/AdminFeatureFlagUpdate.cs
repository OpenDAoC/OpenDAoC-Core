using System.IO;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json.Linq;

namespace DOL.GS
{
	[APIRoute(APIMethod.PATCH, "/admin/feature-flags/{key}", "Update a feature flag's description, master switch, or privilege threshold")]
	public class AdminFeatureFlagUpdate : AdminRouteHandler
	{
		public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			await base.HandleRequest(c, taskCompletionSource);
			if (c.Response.HasStarted)
				return;

			string key = c.Request.RouteValues["key"]?.ToString();
			if (key == null || !FeatureFlagService.TryGetFlagKey(key, out _))
			{
				c.Response.StatusCode = StatusCodes.Status404NotFound;
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Unsupported feature flag key" });
				return;
			}

			if (!FeatureFlagApiHelper.TryGetIfMatch(c, out int expectedRevision))
			{
				c.Response.StatusCode = StatusCodes.Status400BadRequest;
				await c.Response.WriteAsJsonAsync(new { success = false, error = "If-Match header with the current revision is required" });
				return;
			}

			using var reader = new StreamReader(c.Request.Body);
			string body = await reader.ReadToEndAsync();

			JObject request;
			try
			{
				request = JObject.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
			}
			catch
			{
				c.Response.StatusCode = StatusCodes.Status400BadRequest;
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid request body" });
				return;
			}

			var patch = new FeatureFlagConfigurationPatch();
			if (request.ContainsKey("description"))
			{
				patch.HasDescription = true;
				patch.Description = request["description"]?.Value<string>();
			}

			if (request.ContainsKey("isActive"))
				patch.IsActive = request["isActive"]?.Value<bool?>();

			if (request.ContainsKey("minPrivLevel"))
			{
				// Explicit null removes the privilege rule; a number sets it; an
				// omitted field leaves the rule unchanged.
				patch.HasMinPrivLevel = true;
				patch.MinPrivLevel = request["minPrivLevel"]?.Type == JTokenType.Null
					? null
					: request["minPrivLevel"]?.Value<int>();
			}

			FeatureFlagMutationResult result = FeatureFlagService.UpdateConfiguration(key, expectedRevision, patch);
			if (result.Status == FeatureFlagMutationStatus.Success)
			{
				AuditLogService.Record(AdminAccountName, AdminAccountName, AuditLogService.FeatureFlagConfigured, new { key, revision = result.Config?.Revision });
			}

			await FeatureFlagApiHelper.WriteMutationResult(c, result, () => FeatureFlagApiHelper.ConfigDto(result.Config));
		}
	}
}