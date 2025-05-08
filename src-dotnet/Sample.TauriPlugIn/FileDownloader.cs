using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

public class FileDownloader
{
    private readonly HttpClient _httpClient;

    public FileDownloader()
    {
        _httpClient = new HttpClient();
    }

    public async Task DownloadFileAsync(string url, string outputPath, Action<int> progressCallback)
    {
        Console.WriteLine($"DownloadFileAsync 1");
        using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        Console.WriteLine($"DownloadFileAsync 1.1");

        var totalBytes = response.Content.Headers.ContentLength ?? -1L;
        var canReportProgress = totalBytes > 0;
        Console.WriteLine($"DownloadFileAsync 1.2");
        string? directoryPath = Path.GetDirectoryName(outputPath);

        if (!string.IsNullOrEmpty(directoryPath))
        {
            Directory.CreateDirectory(directoryPath);
        }

        Console.WriteLine($"DownloadFileAsync 1.3");
        using var contentStream = await response.Content.ReadAsStreamAsync();
        using var fileStream = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

        Console.WriteLine($"DownloadFileAsync 3");
        var buffer = new byte[8192];
        long totalRead = 0;
        int percentLastReported = 0;

        while (true)
        {
            var read = await contentStream.ReadAsync(buffer.AsMemory(0, buffer.Length));
            if (read == 0)
                break;

            await fileStream.WriteAsync(buffer.AsMemory(0, read));
            totalRead += read;

            if (canReportProgress)
            {
                int percent = (int)((totalRead * 100) / totalBytes);
                if (percent != percentLastReported)
                {
                    percentLastReported = percent;
                    progressCallback?.Invoke(percent);
                }
            }
        }
        Console.WriteLine("DownloadFileAsync done");

        progressCallback?.Invoke(1000); // Ensure 100% is reported at the end
    }
}
