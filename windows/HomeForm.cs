using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MiNaTube;

/// <summary>Màn "Ai đang xem?": cùng trang web với bản Mint, chạy trong WebView2.</summary>
internal sealed class HomeForm : Form
{
    private const string Origin = "https://minatube.app/";
    private readonly Store store;
    private readonly WebView2 web = new() { Dock = DockStyle.Fill };
    public string? Choice { get; private set; }
    public string? ShotPath { get; init; }
    public string? Failure { get; private set; }

    public HomeForm(Store store)
    {
        this.store = store;
        Text = "MiNa-Tube";
        Icon = Program.AppIcon();
        MinimumSize = new Size(560, 480);
        Windows.Restore(this, store.State.HomeWindow, new Size(1100, 700));
        Controls.Add(web);
        Shown += async (_, _) => { Theme.TitleBar(this, Theme.IsDark(store.State.Theme)); await InitAsync(); };
        Activated += (_, _) => web.Focus();
        FormClosing += (_, _) => { store.State.HomeWindow = Windows.Capture(this); store.Save(); };
    }

    private async Task InitAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(AppPaths.Root, "HomeUI"));
            await web.EnsureCoreWebView2Async(env);
            var core = web.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping("minatube.app", Path.Combine(AppContext.BaseDirectory, "web"),
                CoreWebView2HostResourceAccessKind.Deny);
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.WebMessageReceived += OnMessage;
            core.Profile.PreferredColorScheme = Theme.Scheme(store.State.Theme);
            core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Origin, StringComparison.Ordinal);
            if (ShotPath is not null)
                core.NavigationCompleted += async (_, _) => await SelfTest.ShootAndClose(this, web, ShotPath, 4);
            core.Navigate(Origin + "index.html");
        }
        catch (Exception e)
        {
            Failure = e.Message;
            AppPaths.Log("trang chủ: " + e);
            if (ShotPath is null)
                MessageBox.Show(this, "Không khởi động được WebView2. Hãy cài Microsoft Edge WebView2 Runtime.\r\n\r\n" + e.Message, "MiNa-Tube");
            Close();
        }
    }

    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!e.Source.StartsWith(Origin, StringComparison.Ordinal)) return;
        using var msg = JsonDocument.Parse(e.WebMessageAsJson);
        int seq = msg.RootElement.GetProperty("seq").GetInt32();
        string path = msg.RootElement.GetProperty("path").GetString() ?? "";
        var body = msg.RootElement.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.Object ? b : default;
        string Arg(string name) => body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";

        object? result = true;
        string? error = null;
        try
        {
            switch (path)
            {
                case "state": result = Snapshot(); break;
                case "open":
                    var id = Arg("id");
                    if (id is not ("guest" or "once" or "add" or "addtv") && store.Find(id) is null) throw new ArgumentException("không có hồ sơ này");
                    Choice = id;
                    BeginInvoke(Close);
                    return;
                case "rename": store.Rename(Arg("id"), Arg("name"), true); break;
                case "delete": store.Remove(Arg("id")); break;
                case "addon": SetAddon(Arg("id"), Arg("enabled") == "true"); break;
                case "autoupdate": store.State.AutoUpdate = Arg("enabled") == "true"; store.Save(); break;
                case "sponsor": store.State.SkipSponsor = Arg("enabled") == "true"; store.Save(); break;
                case "theme":
                    var theme = Arg("theme");
                    if (theme is not ("auto" or "light" or "dark")) throw new ArgumentException("giao diện lạ");
                    store.State.Theme = theme;
                    store.Save();
                    web.CoreWebView2.Profile.PreferredColorScheme = Theme.Scheme(theme);
                    Theme.TitleBar(this, Theme.IsDark(theme));
                    break;
                case "openfolder": // chỉ mở đúng thư mục hồ sơ, không nhận đường dẫn từ trang
                    Directory.CreateDirectory(AppPaths.Profiles);
                    Process.Start(new ProcessStartInfo(AppPaths.Profiles) { UseShellExecute = true });
                    break;
                case "update":
                    if (Program.AddonUpdate.IsCompleted) Program.AddonUpdate = Task.Run(Addons.UpdateAll);
                    await Program.AddonUpdate;
                    break;
                default: throw new ArgumentException("lệnh lạ");
            }
        }
        catch (Exception ex) { error = ex.Message; }
        if (!IsDisposed)
            web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { seq, result, error }));
    }

    // WebView2: mỗi lúc chỉ bật một trình chặn.
    private static void SetAddon(string id, bool on)
    {
        if (id is not (ExtensionKeys.UBlockOriginLite or ExtensionKeys.AdblockPlus)) throw new ArgumentException("add-on lạ");
        var registry = BrowserExtensionManager.LoadRegistry();
        if (on) registry.ActiveBlocker = id;
        else if (registry.ActiveBlocker == id) registry.ActiveBlocker = ExtensionKeys.None;
        BrowserExtensionManager.SaveRegistry(registry);
    }

    private object Snapshot()
    {
        var registry = BrowserExtensionManager.LoadRegistry();
        object Addon(string key, string name) => new
        {
            id = key,
            name,
            version = BrowserExtensionManager.GetPackage(registry, key)?.Version ?? "",
            enabled = registry.ActiveBlocker == key,
        };
        var assembly = Assembly.GetExecutingAssembly();
        return new
        {
            platform = "windows",
            dataPath = AppPaths.Profiles,
            engine = "Dùng Microsoft Edge WebView2 và các add-on của tác giả tương ứng.",
            accounts = store.State.Accounts.Select(a => new { id = a.Id, name = a.Name, mode = a.Mode, avatar = a.Avatar }),
            settings = new { autoUpdate = store.AutoUpdate, theme = store.State.Theme, skipSponsor = store.State.SkipSponsor },
            addons = new[] { Addon(ExtensionKeys.UBlockOriginLite, "uBlock Origin Lite"), Addon(ExtensionKeys.AdblockPlus, "Adblock Plus") },
            version = "v" + assembly.GetName().Version!.Major,
            buildDate = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(m => m.Key == "BuildDate")?.Value ?? "dev",
        };
    }
}
