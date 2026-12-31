using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MiNaTube;

internal sealed class ViewerForm : Form
{
    private const string WebHome = "https://www.youtube.com/";
    private const string TvHome = "https://www.youtube.com/tv#/";
    // YouTube phát giao diện TV (có QR đăng nhập) cho User-Agent kiểu Cobalt.
    private const string TvUserAgent = "Mozilla/5.0 (PS4; Leanback Shell) Cobalt/26.lts.0-qa; compatible;";

    // Giao diện TV không nhận con lăn: đổi thành phím mũi tên. Shift + lăn = sang ngang.
    private const string TvWheelScript = """
        (() => { let last = 0; addEventListener('wheel', e => {
          e.preventDefault(); e.stopPropagation();
          const dx = e.shiftKey ? e.deltaX || e.deltaY : e.deltaX, dy = e.shiftKey ? 0 : e.deltaY;
          const h = Math.abs(dx) > Math.abs(dy), d = h ? dx : dy;
          if (!d || Date.now() - last < 120) return; last = Date.now();
          const [key, keyCode] = h ? (d > 0 ? ['ArrowRight', 39] : ['ArrowLeft', 37]) : (d > 0 ? ['ArrowDown', 40] : ['ArrowUp', 38]);
          const t = document.activeElement || document.body || document.documentElement;
          for (const type of ['keydown', 'keyup'])
            t.dispatchEvent(new KeyboardEvent(type, { key, code: key, keyCode, which: keyCode, bubbles: true, cancelable: true, composed: true }));
        }, { capture: true, passive: false }); })();
        """;

    // Đọc tên tài khoản: mở menu avatar một lần, lấy tên rồi đóng lại.
    private const string NameScript = """
        (() => {
          if (!window.ytcfg || !ytcfg.get('LOGGED_IN')) return '';
          const n = document.querySelector('ytd-active-account-header-renderer #account-name');
          if (n && n.textContent.trim()) {
            if (window.__mnOpen) { window.__mnOpen = 0; document.body.click(); }
            return n.textContent.trim();
          }
          const b = document.querySelector('ytd-masthead #avatar-btn');
          if (b && !window.__mnAsked) { window.__mnAsked = Date.now(); window.__mnOpen = 1; b.click(); }
          else if (window.__mnOpen && Date.now() - window.__mnAsked > 8000) { window.__mnOpen = 0; document.body.click(); }
          return '';
        })()
        """;

    private readonly Store store;
    private readonly Session session;
    private readonly WebView2 web = new() { Dock = DockStyle.Fill };
    private readonly FlowLayoutPanel bar = new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(6, 4, 6, 4), BackColor = Color.FromArgb(38, 38, 36) };
    private readonly Label status = new() { AutoSize = true, ForeColor = Color.FromArgb(166, 163, 154), Margin = new Padding(12, 8, 0, 0) };
    private readonly System.Windows.Forms.Timer watcher = new() { Interval = 3000 };
    private bool fullscreen, nameFound, checking;
    private FormWindowState previousState;

    public uint BrowserProcessId { get; private set; }
    public string? ShotPath { get; init; }
    public string? Blocker { get; private set; }
    public string? Failure { get; private set; }

    public ViewerForm(Store store, Session session)
    {
        this.store = store;
        this.session = session;
        Text = "MiNa-Tube — " + session.Title;
        Icon = Program.AppIcon();
        BackColor = Color.Black;
        MinimumSize = new Size(480, 360);
        KeyPreview = true;
        Windows.Restore(this, store.State.ViewWindow, new Size(1200, 760));

        AddButton("← Back", () => { if (web.CoreWebView2?.CanGoBack == true) web.CoreWebView2.GoBack(); });
        AddButton("↻ Refresh", () => web.CoreWebView2?.Reload());
        AddButton("⌂ Home", () => web.CoreWebView2?.Navigate(session.Tv ? TvHome : WebHome));
        bar.Controls.Add(status);
        Controls.Add(web);
        Controls.Add(bar);

        KeyDown += (_, e) => { if (e.KeyCode == Keys.F11) { SetFullscreen(!fullscreen); e.Handled = true; } };
        web.Resize += (_, _) => FitTv();
        watcher.Tick += async (_, _) => await CheckAccountAsync();
        Shown += async (_, _) => await InitAsync();
        FormClosing += (_, _) =>
        {
            watcher.Stop();
            if (fullscreen) SetFullscreen(false);
            store.State.ViewWindow = Windows.Capture(this);
            store.Save();
        };
    }

    private void AddButton(string text, Action action)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, Height = 30, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, TabStop = false,
            ForeColor = Color.FromArgb(250, 249, 245), BackColor = Color.FromArgb(48, 48, 46), Margin = new Padding(0, 0, 6, 0),
        };
        button.FlatAppearance.BorderColor = Color.FromArgb(68, 67, 63);
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(217, 119, 87);
        button.Click += (_, _) => action();
        bar.Controls.Add(button);
    }

    private async Task InitAsync()
    {
        try
        {
            Directory.CreateDirectory(session.DataFolder);
            var options = new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = true };
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: session.DataFolder, options: options);
            await web.EnsureCoreWebView2Async(env);
            var core = web.CoreWebView2;
            BrowserProcessId = core.BrowserProcessId;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            // Chỉ có một cửa sổ. Trang chào mừng do add-on tự bật thì bỏ qua.
            static bool IsExtensionPage(string uri) => uri.StartsWith("chrome-extension:", StringComparison.OrdinalIgnoreCase)
                || uri.StartsWith("extension:", StringComparison.OrdinalIgnoreCase)
                || (Uri.TryCreate(uri, UriKind.Absolute, out var u) && u.Host.EndsWith("adblockplus.org", StringComparison.OrdinalIgnoreCase));
            core.NewWindowRequested += (_, e) => { e.Handled = true; if (!IsExtensionPage(e.Uri)) core.Navigate(e.Uri); };
            core.NavigationStarting += (_, e) =>
            {
                if (!IsExtensionPage(e.Uri)) return;
                e.Cancel = true;
                // Trang của add-on có thể đã cắt ngang lúc YouTube đang tải: mở lại YouTube.
                BeginInvoke(() =>
                {
                    if (!core.Source.Contains("youtube.com", StringComparison.OrdinalIgnoreCase))
                        core.Navigate(session.Tv ? TvHome : WebHome);
                });
            };
            core.ContainsFullScreenElementChanged += (_, _) => SetFullscreen(core.ContainsFullScreenElement);
            if (session.Tv)
            {
                core.Settings.UserAgent = TvUserAgent;
                await core.AddScriptToExecuteOnDocumentCreatedAsync(TvWheelScript);
                core.WebResourceResponseReceived += OnResponse;
            }
            FitTv();

            // Lần chạy đầu: chờ tải xong add-on (tối đa 30 giây).
            var registry = BrowserExtensionManager.LoadRegistry();
            if (registry.ActiveBlocker != ExtensionKeys.None && BrowserExtensionManager.GetPackage(registry, registry.ActiveBlocker) is null)
            {
                status.Text = "Đang tải add-on chặn quảng cáo...";
                await Task.WhenAny(Program.AddonUpdate, Task.Delay(30000));
            }
            try
            {
                var active = await BrowserExtensionManager.ApplyToProfileAsync(core.Profile, session.DataFolder, env.BrowserVersionString);
                Blocker = active is null ? null : $"{active.Name} {active.Version}";
                status.Text = Blocker ?? "Chưa bật add-on chặn quảng cáo";
            }
            catch (Exception e)
            {
                status.Text = "Add-on chưa hoạt động";
                AppPaths.Log("add-on: " + e);
            }

            core.Navigate(session.Tv ? TvHome : WebHome);
            if (session.AccountId is not null) watcher.Start();
            if (ShotPath is not null) await SelfTest.ShootAndClose(this, web, ShotPath, 30);
        }
        catch (Exception e)
        {
            Failure = e.Message;
            AppPaths.Log("trình xem: " + e);
            if (ShotPath is null) MessageBox.Show(this, "Không mở được YouTube.\r\n\r\n" + e.Message, "MiNa-Tube");
            Close();
        }
    }

    private void FitTv()
    {
        if (!session.Tv || web.CoreWebView2 is null || web.Width < 1 || web.Height < 1) return;
        // Giao diện TV dựng cho 1920x1080: thu phóng để vừa cửa sổ.
        double scale = DeviceDpi / 96.0;
        web.ZoomFactor = Math.Clamp(Math.Min(web.Width / scale / 1920.0, web.Height / scale / 1080.0), 0.25, 4);
    }

    private void SetFullscreen(bool on)
    {
        if (on == fullscreen) return;
        fullscreen = on;
        if (on)
        {
            previousState = WindowState;
            bar.Visible = false;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            WindowState = previousState;
            bar.Visible = true;
        }
    }

    private async Task CheckAccountAsync()
    {
        if (checking || web.CoreWebView2 is null || session.AccountId is null) return;
        checking = true;
        try
        {
            if (!session.Tv)
            {
                var cookies = await web.CoreWebView2.CookieManager.GetCookiesAsync(WebHome);
                session.SignedIn = cookies.Any(c => c.Name is "SAPISID" or "__Secure-3PAPISID");
                if (session.SignedIn && !nameFound && store.Find(session.AccountId)?.Manual == false)
                {
                    var name = JsonSerializer.Deserialize<string>(await web.CoreWebView2.ExecuteScriptAsync(NameScript));
                    if (!string.IsNullOrEmpty(name)) SetName(name);
                }
            }
        }
        catch (Exception e) { AppPaths.Log("tên tài khoản: " + e.Message); }
        finally { checking = false; }
    }

    private void SetName(string name)
    {
        nameFound = true;
        store.Rename(session.AccountId!, name, false);
        Text = "MiNa-Tube — " + store.Find(session.AccountId!)?.Name;
    }

    private async void OnResponse(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        if (session.AccountId is null || !e.Request.Uri.Contains("/youtubei/v1/account/")) return;
        try
        {
            using var stream = await e.Response.GetContentAsync();
            using var json = await JsonDocument.ParseAsync(stream);
            var found = new List<(string Name, bool Selected)>();
            Walk(json.RootElement, found);
            var hit = found.FirstOrDefault(f => f.Selected).Name ?? (found.Count == 1 ? found[0].Name : null);
            if (hit is not null) SetName(hit);
        }
        catch (Exception ex) { AppPaths.Log("tên tài khoản TV: " + ex.Message); }
    }

    private static void Walk(JsonElement node, List<(string, bool)> found)
    {
        if (node.ValueKind == JsonValueKind.Array)
            foreach (var item in node.EnumerateArray()) Walk(item, found);
        if (node.ValueKind != JsonValueKind.Object) return;
        if (node.TryGetProperty("accountName", out var name) && name.ValueKind == JsonValueKind.Object &&
            name.TryGetProperty("simpleText", out var text) && text.GetString() is { Length: > 0 } value)
            found.Add((value, node.TryGetProperty("isSelected", out var s) && s.ValueKind == JsonValueKind.True));
        foreach (var property in node.EnumerateObject()) Walk(property.Value, found);
    }
}
