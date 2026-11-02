using System;
using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using DOL.Database;
using Newtonsoft.Json;

namespace DOL.GS.Services
{
    public static class ForumBugReportService
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(ForumBugReportService));
        private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(8) };

        public static async Task<string> CreateTopicAsync(DBTicket ticket)
        {
            string secret = ServerProperties.Properties.DISCOURSE_CONNECT_SECRET?.Trim();
            string forumBaseUrl = ServerProperties.Properties.DISCOURSE_FORUM_URL?.TrimEnd('/');
            if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(forumBaseUrl))
            {
                Log.Warn($"Forum publishing is not configured; bug report '{ticket?.ID}' will not be posted");
                return null;
            }

            var metadata = DeserializeMetadata(ticket.Metadata);
            var payload = new
            {
                ticketId = ticket.ID,
                title = ticket.Title,
                description = ticket.Description,
                reporterName = ticket.OwnerName,
                category = ticket.Category,
                priority = ticket.Priority,
                createdAt = ticket.CreatedAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                screenshots = metadata?.Screenshots ?? new(),
                characterName = metadata?.Name,
                classId = metadata?.ClassID,
                realmId = metadata?.RealmID,
                level = metadata?.Level,
                regionId = metadata?.RegionID,
                regionName = metadata?.RegionName,
                zoneId = metadata?.ZoneID,
                zoneName = metadata?.ZoneName,
                position = metadata?.Position,
                globalCoordinates = metadata?.GlobalCoordinates
            };
            string body = JsonConvert.SerializeObject(payload);
            string timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

            using var request = new HttpRequestMessage(HttpMethod.Post, forumBaseUrl + "/bug-report.php")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("X-Blackthorn-Timestamp", timestamp);
            request.Headers.Add("X-Blackthorn-Signature", CreateSignature(timestamp, body, secret));

            using HttpResponseMessage response = await HttpClient.SendAsync(request);
            string responseBody = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Forum returned {(int) response.StatusCode}: {responseBody}");
            }

            var result = JsonConvert.DeserializeObject<ForumBugReportResponse>(responseBody);
            if (result?.success != true || string.IsNullOrWhiteSpace(result.url))
            {
                throw new InvalidOperationException("Forum returned an invalid bug report response");
            }

            string topicUrl = new Uri(new Uri(forumBaseUrl + "/"), result.url).ToString();
            Log.Info($"Bug report '{ticket.ID}' published to phpBB topic {result.topicId}");
            return topicUrl;
        }

        internal static string CreateSignature(string timestamp, string body, string secret)
        {
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            byte[] hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(timestamp + "." + body));
            return "sha256=" + Convert.ToHexString(hash).ToLowerInvariant();
        }

        private static DBTicketMetadata DeserializeMetadata(string metadata)
        {
            if (string.IsNullOrWhiteSpace(metadata))
            {
                return null;
            }

            try
            {
                return JsonConvert.DeserializeObject<DBTicketMetadata>(metadata);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private sealed class ForumBugReportResponse
        {
            public bool success { get; set; }
            public int topicId { get; set; }
            public string url { get; set; }
        }
    }
}
