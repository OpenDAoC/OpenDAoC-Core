using Newtonsoft.Json;
using System.Net.Http;
using System;
using System.Text;
using System.Threading.Tasks;

public class DiscordWebhook
{
    private readonly HttpClient _httpClient;
    private readonly string _webhookUrl;

    public DiscordWebhook(string webhookUrl)
    {
        _httpClient = new HttpClient();
        _webhookUrl = webhookUrl;
    }

    public async Task SendMessageAsync(string content, Embed[] embeds)
    {
        var payload = new
        {
            content,
            embeds,/*
            embeds = new List<object>()
            {
                new
                { 
                    title = "title",

                }
            }*/
        };

        var jsonPayload = JsonConvert.SerializeObject(payload);
        Console.WriteLine(jsonPayload);
        var httpContent = new StringContent(jsonPayload, Encoding.UTF8,
                                             "application/json");

        var response = await _httpClient.PostAsync(_webhookUrl, httpContent);
        //   response.EnsureSuccessStatusCode(); // Throws an exception if the status code is not 2xx

        var responseBody = await response.Content.ReadAsStringAsync();
        Console.WriteLine("Message sent successfully!");
        Console.WriteLine("Response: " + responseBody);
    }
}

public class Embed
{
    public string title { get; set; }
    public string description { get; set; }
    public string url { get; set; }
    public int? color { get; set; } // Change to int? for nullable integer
    public string image { get; set; } // Optional: URL for an image
    public string footer { get; set; } // Optional: Footer text
}