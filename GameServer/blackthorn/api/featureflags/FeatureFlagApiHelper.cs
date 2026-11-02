using System;
using System.Globalization;
using System.Threading.Tasks;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
	/// <summary>
	/// Shared helpers for the feature flag API routes.
	/// </summary>
	internal static class FeatureFlagApiHelper
	{
		internal static object ConfigDto(FeatureFlagConfig config)
		{
			return new
			{
				key = config.Key,
				enumName = config.EnumName,
				description = config.Description,
				isActive = config.IsActive,
				minPrivLevel = config.MinPrivLevel,
				characterGrantCount = config.CharacterGrantCount,
				accountGrantCount = config.AccountGrantCount,
				revision = config.Revision
			};
		}

		internal static object EvaluationDto(FeatureFlagEvaluation evaluation)
		{
			return new
			{
				key = evaluation.Key,
				enumName = evaluation.EnumName,
				enabled = evaluation.Enabled,
				isActive = evaluation.IsActive,
				minPrivLevel = evaluation.MinPrivLevel,
				matchedRules = evaluation.MatchedRules,
				revision = evaluation.Revision
			};
		}

		internal static object PlayerEvaluationDto(FeatureFlagEvaluation evaluation)
		{
			return new
			{
				key = evaluation.Key,
				enumName = evaluation.EnumName,
				enabled = evaluation.Enabled
			};
		}

		/// <summary>
		/// Reads the If-Match header value, accepting both bare integers and quoted
		/// values (e.g. "7"). Returns false when the header is missing or invalid.
		/// </summary>
		internal static bool TryGetIfMatch(HttpContext c, out int revision)
		{
			revision = 0;
			string header = c.Request.Headers["If-Match"];
			if (string.IsNullOrWhiteSpace(header))
				return false;

			string value = header.Trim().Trim('"');
			return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out revision);
		}

		internal static int GetPage(HttpContext c)
		{
			return ParsePositive(c.Request.Query["page"], 1);
		}

		internal static int GetPageSize(HttpContext c)
		{
			return Math.Clamp(ParsePositive(c.Request.Query["pageSize"], 50), 1, 200);
		}

		private static int ParsePositive(string value, int fallback)
		{
			if (string.IsNullOrWhiteSpace(value))
				return fallback;

			return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed > 0 ? parsed : fallback;
		}

		/// <summary>
		/// Writes the HTTP response for a mutation result.
		/// </summary>
		internal static async Task WriteMutationResult(HttpContext c, FeatureFlagMutationResult result, Func<object> successDtoFactory)
		{
			switch (result.Status)
			{
				case FeatureFlagMutationStatus.Success:
					await c.Response.WriteAsJsonAsync(new { success = true, config = successDtoFactory() });
					return;
				case FeatureFlagMutationStatus.FlagNotFound:
					c.Response.StatusCode = StatusCodes.Status404NotFound;
					await c.Response.WriteAsJsonAsync(new { success = false, error = "Feature flag not found" });
					return;
				case FeatureFlagMutationStatus.RevisionConflict:
					c.Response.StatusCode = StatusCodes.Status412PreconditionFailed;
					await c.Response.WriteAsJsonAsync(new { success = false, error = "Revision conflict", currentRevision = result.CurrentRevision });
					return;
				case FeatureFlagMutationStatus.InvalidArgument:
					c.Response.StatusCode = StatusCodes.Status400BadRequest;
					await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid argument" });
					return;
				default:
					c.Response.StatusCode = StatusCodes.Status500InternalServerError;
					await c.Response.WriteAsJsonAsync(new { success = false, error = "Failed to persist change" });
					return;
			}
		}
	}
}