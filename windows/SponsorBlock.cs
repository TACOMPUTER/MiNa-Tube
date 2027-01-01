using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MiNaTube;

/// <summary>Tải các đoạn cần bỏ qua từ SponsorBlock. Chỉ gửi 4 ký tự đầu của mã băm video.</summary>
internal static class SponsorBlock
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static string Script => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "web", "skip.js"));

    /// <returns>Mảng JSON các đoạn của video này, "[]" nếu chưa ai đánh dấu.</returns>
    public static async Task<string> GetAsync(string videoId)
    {
        var prefix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(videoId)))[..4].ToLowerInvariant();
        var url = $"https://sponsor.ajay.app/api/skipSegments/{prefix}?categories={Uri.EscapeDataString("[\"sponsor\",\"selfpromo\"]")}";
        using var response = await Http.GetAsync(url);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return "[]";
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        foreach (var video in json.RootElement.EnumerateArray())
            if (video.GetProperty("videoID").GetString() == videoId) return video.GetProperty("segments").GetRawText();
        return "[]";
    }
}
