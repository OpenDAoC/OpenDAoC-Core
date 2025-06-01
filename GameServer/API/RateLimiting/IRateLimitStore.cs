using System.Threading.Tasks;

namespace DOL.GS.API.RateLimiting
{
    /// <summary>
    /// Interface for storing and checking rate limit data
    /// </summary>
    public interface IRateLimitStore
    {
        /// <summary>
        /// Checks if a request is allowed based on rate limits
        /// </summary>
        /// <param name="clientId">Unique identifier for the client (token, account, or IP)</param>
        /// <param name="path">API endpoint path</param>
        /// <returns>True if the request is allowed, false if rate limited</returns>
        Task<bool> IsAllowedAsync(string clientId, string path);
    }
}
