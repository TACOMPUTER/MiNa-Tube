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

    public static async Task ShootAndClose(Form form, WebView2 web, string path, int seconds)
    {
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        var info = await web.CoreWebView2.ExecuteScriptAsync("location.href + ' | ' + innerWidth + 'x' + innerHeight + ' | ' + document.body.innerText.slice(0, 600)");
        report.Add(Path.GetFileName(path) + ": " + JsonSerializer.Deserialize<string>(info));
        await using (var file = File.Create(path))
            await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
        form.Close();
    }
}
