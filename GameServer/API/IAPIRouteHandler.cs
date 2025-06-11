using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace DOL.GS.API
{
    /// <summary>
    /// Interface for API route handlers
    /// </summary>
    public interface IAPIRouteHandler
    {
        /// <summary>
        /// Handles the API request
        /// </summary>
        /// <param name="context">The HTTP context for the request</param>
        /// <returns>A task representing the asynchronous operation</returns>
        Task HandleRequest(HttpContext context, TaskCompletionSource taskCompletionSource);
    }
}
