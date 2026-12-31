using System.Diagnostics;
using System.Reflection;

namespace MiNaTube;

internal static class Program
{
    /// <summary>Việc tải/cập nhật add-on đang chạy nền (nếu có).</summary>
    public static Task AddonUpdate = Task.CompletedTask;

    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        AppPaths.Ensure();
        if (args.Length == 2 && args[0] == "--selftest") return SelfTest.Run(args[1]);

        using var single = new Mutex(true, "TACOMPUTER.MiNaTube", out bool first);
        if (!first) return 0;

        AppPaths.TryDelete(AppPaths.Temp); // dọn phiên khách còn sót nếu lần trước bị tắt ngang
        var store = new Store();
        if (store.AutoUpdate) AddonUpdate = Task.Run(Addons.UpdateAll);

        // Trang chủ -> chọn hồ sơ (trang chủ đóng) -> xem YouTube -> đóng -> trang chủ.
        while (true)
        {
            string? choice;
            using (var home = new HomeForm(store))
            {
                Application.Run(home);
                choice = home.Choice;
            }
            if (choice is null) return 0;
            View(store, choice);
        }
    }

    private static void View(Store store, string choice)
    {
        var session = Session.For(store, choice);
        uint browserPid;
        using (var viewer = new ViewerForm(store, session))
        {
            Application.Run(viewer);
            browserPid = viewer.BrowserProcessId;
        }
        WaitForExit(browserPid);
        if (session.Temporary) AppPaths.TryDelete(session.DataFolder);
        // Mở "Thêm tài khoản" rồi đóng mà chưa đăng nhập: không giữ lại.
        if (session.DiscardIfNotSignedIn && !session.SignedIn && session.AccountId is not null)
            store.Remove(session.AccountId);
    }

    public static void WaitForExit(uint pid)
    {
        if (pid == 0) return;
        try { Process.GetProcessById((int)pid).WaitForExit(5000); }
        catch (ArgumentException) { /* đã thoát */ }
    }

    public static Icon AppIcon()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.ico");
        return s is null ? SystemIcons.Application : new Icon(s);
    }
}

internal static class Addons
{
    public static async Task UpdateAll()
    {
        var errors = new List<string>();
        foreach (var key in new[] { ExtensionKeys.UBlockOriginLite, ExtensionKeys.AdblockPlus })
        {
            try { await BrowserExtensionManager.UpdateAsync(key); }
            catch (Exception e) { errors.Add(e.Message); AppPaths.Log($"{key}: {e.Message}"); }
        }
        if (errors.Count > 0) throw new InvalidOperationException(string.Join("; ", errors));
    }
}
