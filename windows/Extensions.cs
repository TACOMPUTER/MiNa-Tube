using Microsoft.Web.WebView2.Core;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace MiNaTube;

// Quản lý add-on: lấy từ bản YouTube MiNa v4, chỉnh lại cho MiNa-Tube.

internal static class ExtensionKeys
{
    public const string None = "None";
    public const string AdblockPlus = "AdblockPlus";
    public const string UBlockOriginLite = "UBlockOriginLite";
}

internal sealed class ExtensionPackageState
{
    public string Version { get; set; } = "";
    public string Folder { get; set; } = "";
    public string? OptionsPage { get; set; }
}

internal sealed class ExtensionRegistry
{
    public string ActiveBlocker { get; set; } = ExtensionKeys.UBlockOriginLite;
    public ExtensionPackageState? AdblockPlus { get; set; }
    public ExtensionPackageState? UBlockOriginLite { get; set; }
}

internal sealed class AppliedExtensionInfo
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Id { get; init; } = "";
    public string Version { get; init; } = "";
    public string? OptionsPage { get; init; }
}

internal sealed class ExtensionReleaseInfo
{
    public string Version { get; init; } = "";
    public string DownloadUrl { get; init; } = "";
    public string? Sha256 { get; init; }
}

internal sealed class ProfileExtensionState
{
    public string Key { get; set; } = "";
    public string Version { get; set; } = "";
    public string Id { get; set; } = "";
}

internal static class BrowserExtensionManager
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private static readonly HttpClient Http = CreateHttpClient();
    private const string GitLabReleasesApi = "https://gitlab.com/api/v4/projects/59518842/releases?per_page=100";
    private const string UBlockReleasesApi = "https://api.github.com/repos/uBlockOrigin/uBOL-home/releases/latest";

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MiNa-Tube", "4"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public static string ExtensionRoot => Path.Combine(AppPaths.Root, "Extensions");
    private static string RegistryPath => Path.Combine(AppPaths.Root, "extensions.json");

    public static ExtensionRegistry LoadRegistry()
    {
        try
        {
            if (!File.Exists(RegistryPath)) return new ExtensionRegistry();
            var loaded = JsonSerializer.Deserialize<ExtensionRegistry>(File.ReadAllText(RegistryPath), JsonOptions)
                ?? new ExtensionRegistry();
            if (loaded.ActiveBlocker is not (ExtensionKeys.None or ExtensionKeys.AdblockPlus or ExtensionKeys.UBlockOriginLite))
                loaded.ActiveBlocker = ExtensionKeys.UBlockOriginLite;
            return loaded;
        }
        catch { return new ExtensionRegistry(); }
    }

    public static void SaveRegistry(ExtensionRegistry registry)
    {
        Directory.CreateDirectory(AppPaths.Root);
        var temp = RegistryPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(registry, JsonOptions));
        File.Move(temp, RegistryPath, true);
    }

    public static ExtensionPackageState? GetPackage(ExtensionRegistry registry, string key)
    {
        var package = key switch
        {
            ExtensionKeys.AdblockPlus => registry.AdblockPlus,
            ExtensionKeys.UBlockOriginLite => registry.UBlockOriginLite,
            _ => null
        };
        if (package is null || string.IsNullOrWhiteSpace(package.Folder)) return null;

        try
        {
            string root = Path.GetFullPath(ExtensionRoot) + Path.DirectorySeparatorChar;
            string folder = Path.GetFullPath(package.Folder);
            if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
            if (!File.Exists(Path.Combine(folder, "manifest.json"))) return null;
            return package;
        }
        catch { return null; }
    }

    public static string GetInstalledVersion(ExtensionRegistry registry, string key)
    {
        var package = GetPackage(registry, key);
        return package?.Version ?? "Chưa cài";
    }

    public static async Task<string> UpdateAsync(string key)
    {
        if (key is not (ExtensionKeys.AdblockPlus or ExtensionKeys.UBlockOriginLite))
            throw new ArgumentException("Tiện ích không hợp lệ.", nameof(key));

        var latest = await GetLatestReleaseAsync(key);
        var registry = LoadRegistry();
        var current = GetPackage(registry, key);
        if (current is not null && string.Equals(current.Version, latest.Version, StringComparison.OrdinalIgnoreCase))
            return $"{DisplayName(key)} đã ở bản mới nhất ({current.Version}).";

        Directory.CreateDirectory(ExtensionRoot);
        string packageRoot = Path.Combine(ExtensionRoot, key);
        Directory.CreateDirectory(packageRoot);
        string tempZip = Path.Combine(Path.GetTempPath(), "MiNaTube-" + Guid.NewGuid().ToString("N") + ".zip");
        string staging = Path.Combine(packageRoot, ".staging-" + Guid.NewGuid().ToString("N"));

        try
        {
            await DownloadFileAsync(latest.DownloadUrl, tempZip);
            if (!string.IsNullOrWhiteSpace(latest.Sha256))
            {
                string actualHash = await ComputeSha256Async(tempZip);
                if (!actualHash.Equals(latest.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA-256 của gói tải về không khớp với thông tin phát hành chính thức.");
            }

            Directory.CreateDirectory(staging);
            using (var archive = ZipFile.OpenRead(tempZip))
            {
                const long maxExpandedBytes = 700L * 1024 * 1024;
                if (archive.Entries.Count > 30000 || archive.Entries.Sum(entry => entry.Length) > maxExpandedBytes)
                    throw new InvalidDataException("Gói addon có cấu trúc hoặc dung lượng giải nén bất thường; đã hủy cài đặt.");
                archive.ExtractToDirectory(staging, overwriteFiles: true);
            }
            var manifest = FindAndValidateManifest(staging, key);
            string version = SanitizeVersion(manifest.Version);
            string destination = Path.Combine(packageRoot, version);

            if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
            Directory.Move(manifest.Folder, destination);
            TryDeleteDirectory(staging);

            var packageState = new ExtensionPackageState
            {
                Version = manifest.Version,
                Folder = destination,
                OptionsPage = manifest.OptionsPage
            };
            registry = LoadRegistry();
            if (key == ExtensionKeys.AdblockPlus) registry.AdblockPlus = packageState;
            else registry.UBlockOriginLite = packageState;
            SaveRegistry(registry);

            return $"Đã cài/cập nhật {DisplayName(key)} lên bản {manifest.Version}. Đóng và mở lại phiên YouTube để áp dụng.";
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
            TryDeleteDirectory(staging);
        }
    }

    public static void RemovePackage(string key)
    {
        var registry = LoadRegistry();
        if (key is ExtensionKeys.AdblockPlus or ExtensionKeys.UBlockOriginLite)
        {
            try
            {
                string root = Path.GetFullPath(ExtensionRoot) + Path.DirectorySeparatorChar;
                string packageRoot = Path.GetFullPath(Path.Combine(ExtensionRoot, key));
                if (packageRoot.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(packageRoot))
                    Directory.Delete(packageRoot, recursive: true);
            }
            catch { }
        }

        if (key == ExtensionKeys.AdblockPlus) registry.AdblockPlus = null;
        else if (key == ExtensionKeys.UBlockOriginLite) registry.UBlockOriginLite = null;
        if (registry.ActiveBlocker == key) registry.ActiveBlocker = ExtensionKeys.None;
        SaveRegistry(registry);
    }

    public static async Task<AppliedExtensionInfo?> ApplyToProfileAsync(
        CoreWebView2Profile profile, string userDataFolder, string browserVersion)
    {
        var registry = LoadRegistry();
        var package = GetPackage(registry, registry.ActiveBlocker);
        var profileStatePath = GetProfileStatePath(userDataFolder);

        if (!TryGetRuntimeMajor(browserVersion, out int runtimeMajor) || runtimeMajor < 120)
        {
            if (registry.ActiveBlocker == ExtensionKeys.None || package is null)
            {
                TryDeleteFile(profileStatePath);
                return null;
            }
            throw new NotSupportedException($"WebView2 Runtime {browserVersion} chưa hỗ trợ extension. Cần Runtime 120 trở lên.");
        }

        if (registry.ActiveBlocker == ExtensionKeys.None || package is null)
        {
            var inactiveExtensions = (await profile.GetBrowserExtensionsAsync()).Where(IsManagedBlocker).ToList();
            foreach (var extension in inactiveExtensions)
                await TryRemoveAsync(extension);
            TryDeleteFile(profileStatePath);
            return null;
        }

        var installed = (await profile.GetBrowserExtensionsAsync()).ToList();
        var profileState = ReadProfileState(profileStatePath);
        string expectedVersion = package.Version;
        var current = installed.FirstOrDefault(x =>
            !string.IsNullOrWhiteSpace(profileState?.Id) &&
            x.Id.Equals(profileState.Id, StringComparison.OrdinalIgnoreCase));

        bool alreadyCorrect = current is not null &&
            profileState is not null &&
            profileState.Key == registry.ActiveBlocker &&
            profileState.Version == expectedVersion;

        if (alreadyCorrect)
        {
            foreach (var other in installed.Where(x => IsManagedBlocker(x) && x.Id != current!.Id).ToList())
                await TryRemoveAsync(other);
            if (!current!.IsEnabled) await current.EnableAsync(true);
            return new AppliedExtensionInfo
            {
                Key = registry.ActiveBlocker,
                Name = current.Name,
                Id = current.Id,
                Version = expectedVersion,
                OptionsPage = package.OptionsPage
            };
        }

        // Install the replacement first. If WebView2 rejects the new package, the
        // previously working blocker remains installed for this profile.
        var added = await profile.AddBrowserExtensionAsync(package.Folder);
        await added.EnableAsync(true);
        var afterInstall = (await profile.GetBrowserExtensionsAsync()).ToList();
        foreach (var previous in afterInstall.Where(x => IsManagedBlocker(x) &&
                     !x.Id.Equals(added.Id, StringComparison.OrdinalIgnoreCase)).ToList())
            await TryRemoveAsync(previous);

        WriteProfileState(profileStatePath, new ProfileExtensionState
        {
            Key = registry.ActiveBlocker,
            Version = expectedVersion,
            Id = added.Id
        });

        return new AppliedExtensionInfo
        {
            Key = registry.ActiveBlocker,
            Name = added.Name,
            Id = added.Id,
            Version = expectedVersion,
            OptionsPage = package.OptionsPage
        };
    }

    private static bool IsManagedBlocker(CoreWebView2BrowserExtension extension)
    {
        string name = extension.Name ?? "";
        return name.Contains("Adblock Plus", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("uBlock", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("uBO Lite", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("uBOLite", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task TryRemoveAsync(CoreWebView2BrowserExtension extension)
    {
        try { await extension.RemoveAsync(); } catch { }
    }

    private static string GetProfileStatePath(string userDataFolder)
    {
        string full = Path.GetFullPath(userDataFolder);
        string? parent = Directory.GetParent(full)?.FullName;
        if (string.IsNullOrWhiteSpace(parent)) parent = AppPaths.Root;
        return Path.Combine(parent, Path.GetFileName(full) + ".extensions.json");
    }

    private static ProfileExtensionState? ReadProfileState(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<ProfileExtensionState>(File.ReadAllText(path), JsonOptions)
                : null;
        }
        catch { return null; }
    }

    private static void WriteProfileState(string path, ProfileExtensionState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, JsonOptions));
        File.Move(temp, path, true);
    }

    private static async Task<ExtensionReleaseInfo> GetLatestReleaseAsync(string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            key == ExtensionKeys.AdblockPlus ? GitLabReleasesApi : UBlockReleasesApi);
        if (key == ExtensionKeys.UBlockOriginLite)
        {
            request.Headers.Accept.Clear();
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        }

        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        if (key == ExtensionKeys.AdblockPlus)
        {
            // Không phải bản phát hành nào cũng kèm gói Chrome MV3: tìm bản mới nhất có gói đó.
            var seen = new List<string>();
            foreach (var release in json.RootElement.EnumerateArray())
            {
                string tag = GetString(release, "tag_name");
                string version = tag.StartsWith("adblockplus-", StringComparison.OrdinalIgnoreCase)
                    ? tag["adblockplus-".Length..] : tag;
                foreach (var asset in release.GetProperty("assets").GetProperty("links").EnumerateArray())
                {
                    string name = GetString(asset, "name");
                    if (seen.Count < 40) seen.Add($"{tag}: {name}");
                    // Kho này phát hành cả AdBlock lẫn Adblock Plus: chỉ lấy Adblock Plus.
                    bool isPlus = (tag + " " + name).Replace(" ", "").Replace("-", "").Contains("adblockplus", StringComparison.OrdinalIgnoreCase);
                    if (isPlus && name.Contains("chrome", StringComparison.OrdinalIgnoreCase) &&
                        name.Contains("mv3", StringComparison.OrdinalIgnoreCase) &&
                        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                        !name.Contains("source", StringComparison.OrdinalIgnoreCase))
                    {
                        string url = TryGetString(asset, "direct_asset_url") ?? TryGetString(asset, "url") ?? "";
                        if (Uri.TryCreate(url, UriKind.Absolute, out var parsed) && parsed.Scheme == Uri.UriSchemeHttps)
                            return new ExtensionReleaseInfo { Version = version, DownloadUrl = parsed.ToString() };
                    }
                }
            }
            throw new InvalidDataException("Không tìm thấy gói Adblock Plus MV3. Các file đang có: " + string.Join(" | ", seen));
        }
        else
        {
            var release = json.RootElement;
            string tag = GetString(release, "tag_name");
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                string name = GetString(asset, "name");
                if (name.StartsWith("uBOLite_", StringComparison.OrdinalIgnoreCase) &&
                    name.EndsWith(".edge.zip", StringComparison.OrdinalIgnoreCase))
                {
                    string url = GetString(asset, "browser_download_url");
                    string? digest = TryGetString(asset, "digest");
                    if (digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true)
                        digest = digest["sha256:".Length..];
                    if (Uri.TryCreate(url, UriKind.Absolute, out var parsed) && parsed.Scheme == Uri.UriSchemeHttps)
                        return new ExtensionReleaseInfo { Version = tag, DownloadUrl = parsed.ToString(), Sha256 = digest };
                }
            }
            throw new InvalidDataException("Không tìm thấy gói uBlock Origin Lite dành cho Edge trong bản phát hành chính thức.");
        }
    }

    private static async Task DownloadFileAsync(string url, string destination)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/zip"));
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length > 250L * 1024 * 1024)
            throw new InvalidDataException("Gói tiện ích lớn bất thường; đã hủy tải xuống.");
        await using var source = await response.Content.ReadAsStreamAsync();
        await using var target = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        byte[] buffer = new byte[81920];
        long total = 0;
        while (true)
        {
            int read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length));
            if (read == 0) break;
            total += read;
            if (total > 250L * 1024 * 1024)
                throw new InvalidDataException("Gói tiện ích vượt quá giới hạn tải 250 MB; đã hủy tải xuống.");
            await target.WriteAsync(buffer.AsMemory(0, read));
        }
    }

    private static async Task<string> ComputeSha256Async(string path)
    {
        await using var stream = File.OpenRead(path);
        byte[] hash = await SHA256.HashDataAsync(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private sealed class ManifestInfo
    {
        public string Folder { get; init; } = "";
        public string Name { get; init; } = "";
        public string Version { get; init; } = "";
        public string? OptionsPage { get; init; }
    }

    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private static ManifestInfo FindAndValidateManifest(string extractionRoot, string key)
    {
        var seen = new List<string>();
        foreach (string manifestPath in Directory.EnumerateFiles(extractionRoot, "manifest.json", SearchOption.AllDirectories))
        {
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(manifestPath), Lenient);
                var root = json.RootElement;
                string name = ResolveManifestName(root, Path.GetDirectoryName(manifestPath)!);
                string version = GetString(root, "version");
                int manifestVersion = root.TryGetProperty("manifest_version", out var mv) && mv.TryGetInt32(out int value) ? value : 0;
                bool nameMatches = key == ExtensionKeys.AdblockPlus
                    ? name.Contains("adblock plus", StringComparison.OrdinalIgnoreCase)
                    : name.Contains("ublock", StringComparison.OrdinalIgnoreCase) ||
                      name.Contains("uBO Lite", StringComparison.OrdinalIgnoreCase) ||
                      name.Contains("uBOLite", StringComparison.OrdinalIgnoreCase);

                seen.Add($"{Path.GetRelativePath(extractionRoot, manifestPath)}: {name} mv{manifestVersion} {version}");

                if (!nameMatches || string.IsNullOrWhiteSpace(version) || manifestVersion < 3)
                    continue;

                string? optionsPage = null;
                if (root.TryGetProperty("options_ui", out var optionsUi) && optionsUi.ValueKind == JsonValueKind.Object)
                    optionsPage = TryGetString(optionsUi, "page");
                optionsPage ??= TryGetString(root, "options_page");
                if (!string.IsNullOrWhiteSpace(optionsPage) &&
                    (Uri.TryCreate(optionsPage, UriKind.Absolute, out _) || optionsPage.Contains("..", StringComparison.Ordinal)))
                    optionsPage = null;
                optionsPage = optionsPage?.TrimStart('/', '\\');

                return new ManifestInfo
                {
                    Folder = Path.GetDirectoryName(manifestPath)!,
                    Name = name,
                    Version = version,
                    OptionsPage = optionsPage
                };
            }
            catch (Exception e) { seen.Add($"{manifestPath}: {e.Message}"); }
        }

        throw new InvalidDataException($"Gói tải về không có manifest MV3 hợp lệ cho {DisplayName(key)}. Thấy: {string.Join(" | ", seen.Take(6))}");
    }

    private static string ResolveManifestName(JsonElement manifest, string extensionFolder)
    {
        string name = TryGetString(manifest, "name") ?? "";
        if (!name.StartsWith("__MSG_", StringComparison.OrdinalIgnoreCase) || !name.EndsWith("__", StringComparison.Ordinal))
            return name;

        string key = name[6..^2];
        string locale = TryGetString(manifest, "default_locale") ?? "en";
        string messagesPath = Path.Combine(extensionFolder, "_locales", locale, "messages.json");
        if (!File.Exists(messagesPath)) return name;

        try
        {
            using var messages = JsonDocument.Parse(File.ReadAllText(messagesPath), Lenient);
            // Tên khoá trong _locales không phân biệt hoa thường.
            foreach (var entry in messages.RootElement.EnumerateObject())
                if (entry.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                    return TryGetString(entry.Value, "message") ?? name;
        }
        catch { }
        return name;
    }

    private static string DisplayName(string key) => key switch
    {
        ExtensionKeys.AdblockPlus => "Adblock Plus",
        ExtensionKeys.UBlockOriginLite => "uBlock Origin Lite",
        _ => "tiện ích"
    };

    private static string SanitizeVersion(string version)
    {
        string safe = new(version.Where(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_').ToArray());
        if (string.IsNullOrWhiteSpace(safe)) throw new InvalidDataException("Phiên bản extension không hợp lệ.");
        return safe;
    }

    private static bool TryGetRuntimeMajor(string browserVersion, out int major)
    {
        major = 0;
        string first = browserVersion.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return Version.TryParse(first, out var parsed) && (major = parsed.Major) > 0;
    }

    private static string GetString(JsonElement element, string property) =>
        TryGetString(element, property) ?? throw new InvalidDataException($"Thiếu trường {property} trong dữ liệu phát hành.");

    private static string? TryGetString(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
