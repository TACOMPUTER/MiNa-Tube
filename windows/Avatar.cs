using System.Net.Http;

namespace MiNaTube;

/// <summary>Tải ảnh kênh về lưu cùng tài khoản, để trang đầu không phải gọi ra mạng.</summary>
internal static class Avatar
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 500_000 };

    /// <returns>data: URL, hoặc null nếu địa chỉ không phải ảnh của Google.</returns>
    public static async Task<string?> DownloadAsync(string url)
    {
        if (url.StartsWith("//")) url = "https:" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !(uri.Host.EndsWith(".ggpht.com") || uri.Host.EndsWith(".googleusercontent.com"))) return null;
        using var response = await Http.GetAsync(uri);
        var type = response.Content.Headers.ContentType?.MediaType;
        if (!response.IsSuccessStatusCode || type?.StartsWith("image/") != true) return null;
        return $"data:{type};base64,{Convert.ToBase64String(await response.Content.ReadAsByteArrayAsync())}";
    }
}
