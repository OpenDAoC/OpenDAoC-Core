using System.Threading.Tasks;
using BlackthornLauncher;
using Microsoft.AspNetCore.Http;

namespace DOL.GS.API.Routes
{
	/// <summary>
	/// Base handler for administrative API routes. Performs explicit token validation
	/// and administrator authorization instead of relying on the route attribute alone.
	/// Derived handlers call <c>base.HandleRequest</c> first and bail out when the
	/// response has already been written (401/403).
	/// </summary>
	public abstract class AdminRouteHandler : IAPIRouteHandler
	{
		/// <summary>
		/// Account name of the authenticated administrator (from the validated token).
		/// </summary>
		protected string AdminAccountName { get; private set; }

		/// <summary>
		/// Privilege level of the authenticated administrator (from the validated token).
		/// </summary>
		protected int AdminPrivLevel { get; private set; }

		public virtual async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
		{
			string btToken = c.Request.Headers["BT"];
			if (string.IsNullOrEmpty(btToken) || !BlackthornWebSocket.TryGetCurrentTokenClaims(btToken, out BlackthornJwtClaims claims))
			{
				c.Response.StatusCode = StatusCodes.Status401Unauthorized;
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Authentication required" });
				return;
			}

			if (claims.PrivLevel == null || claims.PrivLevel.Value < (int)ePrivLevel.Admin)
			{
				c.Response.StatusCode = StatusCodes.Status403Forbidden;
				await c.Response.WriteAsJsonAsync(new { success = false, error = "Administrator authorization required" });
				return;
			}

			AdminAccountName = claims.AccountName;
			AdminPrivLevel = claims.PrivLevel.Value;
		}
	}
}