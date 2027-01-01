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

    // Đọc tên và ảnh kênh: hỏi chính YouTube (menu tài khoản); không được thì mở menu avatar để đọc.
    private const string NameScript = """
        (() => {
          if (!window.ytcfg || !ytcfg.get('LOGGED_IN')) return '';
          const avatar = () => (document.querySelector('ytd-masthead #avatar-btn img') || {}).src || '';
          if (window.__mnName) return { name: window.__mnName, avatar: window.__mnPhoto || avatar() };
          const sid = (document.cookie.match(/(?:^|; )(?:SAPISID|__Secure-3PAPISID)=([^;]+)/) || [])[1];
          if (sid && !window.__mnBusy && (window.__mnTries || 0) < 3) {
            window.__mnBusy = 1; window.__mnTries = (window.__mnTries || 0) + 1;
            (async () => {
              const time = Math.floor(Date.now() / 1000);
              const hash = await crypto.subtle.digest('SHA-1', new TextEncoder().encode(`${time} ${sid} ${location.origin}`));
              const hex = [...new Uint8Array(hash)].map(b => b.toString(16).padStart(2, '0')).join('');
              const headers = { 'Content-Type': 'application/json', 'Authorization': `SAPISIDHASH ${time}_${hex}`,
                'X-Origin': location.origin, 'X-Goog-AuthUser': String(ytcfg.get('SESSION_INDEX') || 0) };
              if (ytcfg.get('DELEGATED_SESSION_ID')) headers['X-Goog-PageId'] = ytcfg.get('DELEGATED_SESSION_ID');
              const res = await fetch('/youtubei/v1/account/account_menu?prettyPrint=false',
                { method: 'POST', headers, body: JSON.stringify({ context: ytcfg.get('INNERTUBE_CONTEXT') }) });
              const walk = n => {
                if (!n || typeof n !== 'object') return '';
                const h = n.activeAccountHeaderRenderer, t = h && h.accountName;
                if (t) {
                  window.__mnPhoto = ((h.accountPhoto || {}).thumbnails || []).map(p => p.url).pop() || '';
                  return t.simpleText || (t.runs || []).map(r => r.text).join('');
                }
                for (const v of Object.values(n)) { const hit = walk(v); if (hit) return hit; }
                return '';
              };
              window.__mnName = walk(await res.json());
            })().catch(() => {}).finally(() => { window.__mnBusy = 0; });
            return '';
          }
          if (window.__mnBusy) return '';
          const n = document.querySelector('ytd-active-account-header-renderer #account-name');
          if (n && n.textContent.trim()) {
            if (window.__mnOpen) { window.__mnOpen = 0; document.body.click(); }
            return { name: n.textContent.trim(), avatar: avatar() };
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
    private readonly FlowLayoutPanel bar = new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(6, 4, 6, 4), };
    private readonly Label status = new() { AutoSize = true, Margin = new Padding(12, 8, 0, 0) };
    private readonly System.Windows.Forms.Timer watcher = new() { Interval = 3000 };
    private bool fullscreen, nameFound, checking;
    private FormWindowState previousState;
    private Button? themeButton;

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
        // Giao diện TV của YouTube luôn tối nên không có nút đổi.
        if (!session.Tv) themeButton = AddButton("", () =>
        {
            store.State.Theme = Theme.Next(store.State.Theme);
            store.Save();
            ApplyTheme();
            _ = ApplyThemeToPageAsync();
        });
        bar.Controls.Add(status);
        Controls.Add(web);
        Controls.Add(bar);

        KeyDown += (_, e) => { if (e.KeyCode == Keys.F11) { SetFullscreen(!fullscreen); e.Handled = true; } };
        web.Resize += (_, _) => FitTv();
        Activated += (_, _) => FocusWeb();
        watcher.Tick += async (_, _) => await CheckAccountAsync();
        Shown += async (_, _) => { ApplyTheme(); await InitAsync(); };
        FormClosing += (_, _) =>
        {
            watcher.Stop();
            if (fullscreen) SetFullscreen(false);
            store.State.ViewWindow = Windows.Capture(this);
            store.Save();
        };
    }

    // Nút không bao giờ nhận tiêu điểm, để phím mũi tên, ô tìm kiếm, copy/paste luôn thuộc về YouTube.
    private sealed class BarButton : Button
    {
        public BarButton() => SetStyle(ControlStyles.Selectable, false);
    }

    private Button AddButton(string text, Action action)
    {
        var button = new BarButton
        {
            Text = text, AutoSize = true, Height = 30, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, TabStop = false,
            Margin = new Padding(0, 0, 6, 0),
        };
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(217, 119, 87);
        button.Click += (_, _) => { action(); FocusWeb(); };
        bar.Controls.Add(button);
        return button;
    }

    private void FocusWeb()
    {
        if (IsDisposed || web.CoreWebView2 is null) return;
        ActiveControl = web;
        web.Focus();
    }

    private void ApplyTheme()
    {
        var theme = store.State.Theme;
        bool dark = session.Tv || Theme.IsDark(theme);
        var back = dark ? Color.FromArgb(38, 38, 36) : Color.FromArgb(250, 249, 245);
        var ink = dark ? Color.FromArgb(250, 249, 245) : Color.FromArgb(31, 30, 29);
        bar.BackColor = back;
        status.ForeColor = dark ? Color.FromArgb(166, 163, 154) : Color.FromArgb(115, 114, 108);
        foreach (var button in bar.Controls.OfType<Button>())
        {
            button.ForeColor = ink;
            button.BackColor = dark ? Color.FromArgb(48, 48, 46) : Color.White;
            button.FlatAppearance.BorderColor = dark ? Color.FromArgb(68, 67, 63) : Color.FromArgb(232, 230, 220);
        }
        if (themeButton is not null) themeButton.Text = Theme.Label(theme);
        Theme.TitleBar(this, dark);
        if (web.CoreWebView2 is not null) web.CoreWebView2.Profile.PreferredColorScheme = Theme.Scheme(theme);
    }

    // YouTube tự nhớ sáng/tối trong cookie PREF (f6), cookie này lấn át cài đặt của Windows.
    private static string ThemeFlag(string theme) => theme switch { "dark" => "400", "light" => "80000", _ => "" };

    private async Task SetThemeCookieAsync()
    {
        var manager = web.CoreWebView2.CookieManager;
        var old = (await manager.GetCookiesAsync(WebHome)).FirstOrDefault(c => c.Name == "PREF");
        var parts = (old?.Value ?? "").Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith("f6=")).ToList();
        var flag = ThemeFlag(store.State.Theme);
        if (flag.Length > 0) parts.Add("f6=" + flag);
        var cookie = manager.CreateCookie("PREF", string.Join("&", parts), ".youtube.com", "/");
        cookie.IsSecure = true;
        cookie.Expires = DateTime.Now.AddYears(1);
        manager.AddOrUpdateCookie(cookie);
    }

    // YouTube giữ cài đặt cũ trong bộ nhớ và ghi đè cookie, nên phải chặn trang cũ ghi cookie,
    // đặt cookie mới rồi mở lại đúng trang đó (video tiếp tục từ chỗ đang xem).
    internal async Task ApplyThemeToPageAsync()
    {
        if (session.Tv || web.CoreWebView2 is null) return;
        try
        {
            await web.CoreWebView2.ExecuteScriptAsync(
                "Object.defineProperty(document, 'cookie', { configurable: true, get: () => '', set: () => {} })");
            await SetThemeCookieAsync();
            await web.CoreWebView2.ExecuteScriptAsync("""
                (() => {
                  const url = new URL(location.href), video = document.querySelector('#movie_player video');
                  if (url.pathname === '/watch' && video && video.currentTime > 5)
                    url.searchParams.set('t', Math.floor(video.currentTime) + 's');
                  location.replace(url.href);
                })()
                """);
        }
        catch (Exception e) { AppPaths.Log("giao diện: " + e.Message); }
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
            core.Profile.PreferredColorScheme = Theme.Scheme(store.State.Theme);
            if (store.State.SkipSponsor)
            {
                core.WebMessageReceived += OnSponsorRequest;
                await core.AddScriptToExecuteOnDocumentCreatedAsync(SponsorBlock.Script);
            }
            core.NavigationCompleted += (_, _) => { if (ActiveForm == this) FocusWeb(); };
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

            if (!session.Tv) await SetThemeCookieAsync();
            core.Navigate(session.Tv ? TvHome : WebHome);
            FocusWeb();
            if (session.AccountId is not null) watcher.Start();
            if (ShotPath is not null)
            {
                await Task.Delay(TimeSpan.FromSeconds(25));
                await SelfTest.CheckKeyboard(this, web);
                if (!session.Tv) await SelfTest.CheckThemeSwitch(this, web, store, ShotPath);
                await SelfTest.ShootAndClose(this, web, ShotPath, 5);
            }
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
        FocusWeb();
    }

    // skip.js trong trang YouTube hỏi các đoạn cần bỏ qua của một video.
    private async void OnSponsorRequest(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            if (!Uri.TryCreate(e.Source, UriKind.Absolute, out var source) || source.Host != "www.youtube.com") return;
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            if (message.RootElement.ValueKind != JsonValueKind.Object ||
                !message.RootElement.TryGetProperty("sponsor", out var field) || field.ValueKind != JsonValueKind.String) return;
            var id = field.GetString()!;
            if (id.Length != 11 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return;
            var segments = await SponsorBlock.GetAsync(id);
            if (!IsDisposed)
                await web.CoreWebView2.ExecuteScriptAsync($"window.__mnSegments && window.__mnSegments({JsonSerializer.Serialize(id)}, {segments})");
        }
        catch (Exception ex) { AppPaths.Log("SponsorBlock: " + ex.Message); }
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
                if (session.SignedIn && !nameFound) // tên tự đặt được giữ nguyên, nhưng vẫn lấy ảnh
                {
                    using var info = JsonDocument.Parse(await web.CoreWebView2.ExecuteScriptAsync(NameScript));
                    if (info.RootElement.ValueKind == JsonValueKind.Object)
                        await SetProfileAsync(info.RootElement.GetProperty("name").GetString()!,
                            info.RootElement.GetProperty("avatar").GetString() ?? "");
                }
            }
        }
        catch (Exception e) { AppPaths.Log("tên tài khoản: " + e.Message); }
        finally { checking = false; }
    }

    private async Task SetProfileAsync(string name, string avatarUrl)
    {
        SetName(name);
        if (avatarUrl.Length == 0) return;
        var image = await Avatar.DownloadAsync(avatarUrl);
        if (image is not null) store.SetAvatar(session.AccountId!, image);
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
            var found = new List<(string Name, bool Selected, string Photo)>();
            Walk(json.RootElement, found);
            var hit = found.FirstOrDefault(f => f.Selected);
            if (hit.Name is null && found.Count == 1) hit = found[0];
            if (hit.Name is not null) await SetProfileAsync(hit.Name, hit.Photo);
            else AppPaths.Log($"tên tài khoản TV: {new Uri(e.Request.Uri).AbsolutePath} có {found.Count} tên, không rõ tên nào đang dùng");
        }
        catch (Exception ex) { AppPaths.Log("tên tài khoản TV: " + ex.Message); }
    }

    private static string PhotoOf(JsonElement node)
    {
        if (!node.TryGetProperty("accountPhoto", out var photo) || photo.ValueKind != JsonValueKind.Object ||
            !photo.TryGetProperty("thumbnails", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0) return "";
        return list[list.GetArrayLength() - 1].TryGetProperty("url", out var url) ? url.GetString() ?? "" : "";
    }

    // YouTube ghi chữ theo hai kiểu: simpleText hoặc danh sách runs.
    private static string TextOf(JsonElement node)
    {
        if (node.TryGetProperty("simpleText", out var simple)) return simple.GetString() ?? "";
        if (!node.TryGetProperty("runs", out var runs) || runs.ValueKind != JsonValueKind.Array) return "";
        return string.Concat(runs.EnumerateArray().Select(r => r.TryGetProperty("text", out var t) ? t.GetString() : ""));
    }

    private static void Walk(JsonElement node, List<(string, bool, string)> found)
    {
        if (node.ValueKind == JsonValueKind.Array)
            foreach (var item in node.EnumerateArray()) Walk(item, found);
        if (node.ValueKind != JsonValueKind.Object) return;
        if (node.TryGetProperty("accountName", out var name) && name.ValueKind == JsonValueKind.Object &&
            TextOf(name) is { Length: > 0 } value)
            found.Add((value, node.TryGetProperty("isSelected", out var s) && s.ValueKind == JsonValueKind.True, PhotoOf(node)));
        foreach (var property in node.EnumerateObject()) Walk(property.Value, found);
    }
}
