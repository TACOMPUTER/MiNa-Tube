using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MiNaTube;

/// <summary>Chạy trên máy build: mở trang chủ, Guest và QR 1 lần thật rồi chụp màn hình.</summary>
internal static class SelfTest
{
    private static readonly List<string> report = new();

    public static int Run(string output)
    {
        Directory.CreateDirectory(output);
        bool ok = true;
        try
        {
            var store = new Store();
            Program.AddonUpdate = Task.Run(Addons.UpdateAll);
            try { Program.AddonUpdate.Wait(); }
            catch (AggregateException e) { report.Add("add-on: " + e.InnerException?.Message); }
            var registry = BrowserExtensionManager.LoadRegistry();
            report.Add("uBOL " + registry.UBlockOriginLite?.Version + " | ABP " + registry.AdblockPlus?.Version);

            using (var home = new HomeForm(store) { ShotPath = Path.Combine(output, "home.png") })
            {
                Application.Run(home);
                if (home.Failure is not null) { report.Add("home lỗi: " + home.Failure); ok = false; }
            }
            // Trang chủ ở giao diện tối, rồi trả về tự động.
            store.State.Theme = "dark";
            using (var home = new HomeForm(store) { ShotPath = Path.Combine(output, "home-dark.png") })
                Application.Run(home);
            try
            {
                var segments = SponsorBlock.GetAsync("dQw4w9WgXcQ").GetAwaiter().GetResult();
                report.Add("SponsorBlock: máy chủ trả lời, " + segments.Length + " byte");
            }
            catch (Exception e) { report.Add("SponsorBlock lỗi: " + e.Message); }
            foreach (var choice in new[] { "guest", "once" })
            {
                var session = Session.For(store, choice);
                uint pid;
                using (var viewer = new ViewerForm(store, session) { ShotPath = Path.Combine(output, choice + ".png") })
                {
                    Application.Run(viewer);
                    pid = viewer.BrowserProcessId;
                    report.Add($"{choice}: add-on = {viewer.Blocker} {viewer.Failure}");
                    ok &= viewer.Failure is null && viewer.Blocker is not null;
                }
                Program.WaitForExit(pid);
                AppPaths.TryDelete(session.DataFolder);
                bool cleared = !Directory.Exists(session.DataFolder);
                report.Add($"{choice}: đã xoá phiên = {cleared}");
                ok &= cleared;
            }

            // Lượt cuối chạy giao diện sáng để so với giao diện tối ở trên.
            store.State.Theme = "light";
            // Thử bật Adblock Plus thay cho uBlock.
            registry = BrowserExtensionManager.LoadRegistry();
            registry.ActiveBlocker = ExtensionKeys.AdblockPlus;
            BrowserExtensionManager.SaveRegistry(registry);
            var abp = Session.For(store, "guest");
            uint abpPid;
            using (var viewer = new ViewerForm(store, abp) { ShotPath = Path.Combine(output, "abp.png") })
            {
                Application.Run(viewer);
                abpPid = viewer.BrowserProcessId;
                report.Add($"abp: add-on = {viewer.Blocker} {viewer.Failure}");
                ok &= viewer.Blocker is not null;
            }
            Program.WaitForExit(abpPid);
            AppPaths.TryDelete(abp.DataFolder);
        }
        catch (Exception e) { report.Add(e.ToString()); ok = false; }
        File.WriteAllLines(Path.Combine(output, "report.txt"), report);
        return ok ? 0 : 1;
    }

    // Tiêu điểm phải nằm ở YouTube: gửi phím mũi tên thật rồi xem trang có nhận không.
    public static async Task CheckKeyboard(Form form, WebView2 web)
    {
        await web.CoreWebView2.ExecuteScriptAsync("window.__keys = 0; addEventListener('keydown', () => window.__keys++, true)");
        form.Activate();
        await Task.Delay(500);
        SendKeys.SendWait("{DOWN}");
        await Task.Delay(500);
        var keys = await web.CoreWebView2.ExecuteScriptAsync("window.__keys");
        report.Add($"bàn phím: tiêu điểm ở YouTube = {form.ActiveControl == web}, trang nhận {keys} phím");
    }

    // Đổi sáng/tối khi YouTube đang mở: nền trang phải đổi theo. Chụp lại ảnh sau khi đổi.
    public static async Task CheckThemeSwitch(ViewerForm form, WebView2 web, Store store, string shot)
    {
        const string background = "getComputedStyle(document.querySelector('ytd-app')).backgroundColor";
        var start = store.State.Theme;
        foreach (var theme in new[] { "light", "dark", "light", "auto" })
        {
            store.State.Theme = theme;
            web.CoreWebView2.Profile.PreferredColorScheme = Theme.Scheme(theme);
            await form.ApplyThemeToPageAsync();
            await Task.Delay(1500);
            report.Add($"đổi giao diện {theme}: nền YouTube = {await web.CoreWebView2.ExecuteScriptAsync(background)}");
            report.Add($"đổi giao diện {theme}: html = {await web.CoreWebView2.ExecuteScriptAsync("document.documentElement.cloneNode(false).outerHTML.slice(0,400) + ' | cookie ' + ((document.cookie.match(/PREF=([^;]*)/)||[])[1]) + ' | masthead dark ' + document.querySelector('ytd-masthead')?.hasAttribute('dark') + ' | scheme dark ' + matchMedia('(prefers-color-scheme: dark)').matches")}");
            if (theme == "dark")
                await using (var file = File.Create(shot.Replace(".png", "-toi.png")))
                    await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
        }
        // Tải lại trang: cookie phải giữ đúng giao diện đã chọn (Windows máy chạy thử đang để sáng).
        store.State.Theme = "dark";
        web.CoreWebView2.Profile.PreferredColorScheme = Theme.Scheme("light");
        await form.ApplyThemeToPageAsync();
        web.CoreWebView2.Reload();
        await Task.Delay(8000);
        report.Add($"đổi giao diện: tải lại với cookie tối, nền = {await web.CoreWebView2.ExecuteScriptAsync(background)}");
        store.State.Theme = start;
        web.CoreWebView2.Profile.PreferredColorScheme = Theme.Scheme(start);
        await form.ApplyThemeToPageAsync();
        await Task.Delay(1000);
    }

    public static async Task ShootAndClose(Form form, WebView2 web, string path, int seconds)
    {
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        var info = await web.CoreWebView2.ExecuteScriptAsync("location.href + ' | ' + innerWidth + 'x' + innerHeight + ' | ' + document.body.innerText.slice(0, 600)");
        report.Add(Path.GetFileName(path) + ": " + JsonSerializer.Deserialize<string>(info));
        await using (var file = File.Create(path))
            await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
        // Thanh nút không nằm trong trang web nên chụp riêng.
        if (form.Controls.OfType<FlowLayoutPanel>().FirstOrDefault() is { } bar)
        {
            using var bitmap = new Bitmap(bar.Width, bar.Height);
            bar.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bar.Size));
            bitmap.Save(path.Replace(".png", "-bar.png"));
        }
        form.Close();
    }
}
