using System.IO;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class ValidateBugReport
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public static async Task Handle(HttpContext c)
        {
            using var reader = new StreamReader(c.Request.Body);
            string body = await reader.ReadToEndAsync();

            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            try
            {
                var request = JsonConvert.DeserializeObject<BugReportQualityRequest>(body);
                if (request == null || string.IsNullOrWhiteSpace(request.title) || string.IsNullOrWhiteSpace(request.description))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        hasEnoughInfo = false,
                        feedback = "Please add a title and description before submitting.",
                        missingInfo = new[] { "Title", "Detailed description" },
                        suggestions = new string[] { }
                    });
                    return;
                }

                BugReportQualityResult result = await BugReportQualityService.ValidateAsync(request);
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    result.hasEnoughInfo,
                    result.feedback,
                    result.missingInfo,
                    result.suggestions
                });
            }
            catch (JsonException ex)
            {
                Log.Warn($"Invalid bug report validation request: {ex.Message}");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    hasEnoughInfo = false,
                    feedback = "The bug report could not be read. Please try again.",
                    missingInfo = new[] { "Readable bug report text" },
                    suggestions = new string[] { }
                });
            }
            catch (System.Exception ex)
            {
                Log.Error($"Error validating bug report: {ex.Message}", ex);
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    hasEnoughInfo = true,
                    feedback = "The report could not be reviewed automatically, but it can still be submitted.",
                    missingInfo = new string[] { },
                    suggestions = new string[] { }
                });
            }
        }
    }
}
