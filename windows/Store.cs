using System.Text.Json;

namespace MiNaTube;

internal static class AppPaths
{
    // Bản WebView2 có thư mục riêng, không lẫn với dữ liệu bản Firefox cũ.
    public static readonly string Root = Environment.GetEnvironmentVariable("MINATUBE_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiNa-Tube", "WebView2");
    public static string Profiles => Path.Combine(Root, "Profiles");
    public static string Temp => Path.Combine(Root, "Temp");
    public static string Profile(string id) => Path.Combine(Root, "Profiles", id);
    public static void Ensure() => Directory.CreateDirectory(Root);

    public static void Log(string message)
    {
        try { File.AppendAllText(Path.Combine(Root, "launcher.log"), $"{DateTime.Now:s} {message}\r\n"); }
        catch (IOException) { }
    }

    public static void TryDelete(string path)
    {
        for (int i = 0; i < 20; i++)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(250); }
        }
        Log("không xoá được " + path);
    }
}

internal sealed class Account
{
    public string Id { get; set; } = "";     // cũng là tên thư mục: "Tài khoản 1"
    public string Name { get; set; } = "";
    public bool Manual { get; set; }         // người dùng tự đặt tên thì không tự ghi đè
    public string Avatar { get; set; } = "";  // ảnh kênh, lưu dạng data: URL
    public string Mode { get; set; } = "web"; // "web": đăng nhập Google; "tv": quét QR
}

internal sealed class WindowPlace
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
}

internal sealed class State
{
    public List<Account> Accounts { get; set; } = new();
    public bool AutoUpdate { get; set; } = true;
    public string Theme { get; set; } = "auto";
    public bool SkipSponsor { get; set; } = true;
    public WindowPlace? HomeWindow { get; set; }
    public WindowPlace? ViewWindow { get; set; }
}

internal sealed class Store
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static string FilePath => Path.Combine(AppPaths.Root, "state.json");
    public State State { get; }

    public Store()
    {
        State = new State();
        try
        {
            if (File.Exists(FilePath)) State = JsonSerializer.Deserialize<State>(File.ReadAllText(FilePath), Json) ?? new State();
        }
        catch (Exception e)
        {
            AppPaths.Log("state.json hỏng: " + e.Message);
            File.Copy(FilePath, FilePath + ".bak", true);
        }
    }

    public bool AutoUpdate => State.AutoUpdate;

    public void Save()
    {
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(State, Json));
        File.Move(FilePath + ".tmp", FilePath, true);
    }

    public Account? Find(string id) => State.Accounts.FirstOrDefault(a => a.Id == id);

    public Account Add(string mode)
    {
        int n = 1;
        while (Find($"Tài khoản {n}") is not null) n++;
        var account = new Account { Id = $"Tài khoản {n}", Name = $"Tài khoản {n}", Mode = mode };
        AppPaths.TryDelete(AppPaths.Profile(account.Id)); // không thừa hưởng dữ liệu cũ
        State.Accounts.Add(account);
        Save();
        return account;
    }

    public void Rename(string id, string name, bool manual)
    {
        name = name.Trim();
        if (name.Length > 60) name = name[..60];
        var account = Find(id);
        if (account is null || name.Length == 0 || (!manual && account.Manual)) return;
        account.Name = name;
        account.Manual = manual;
        Save();
    }

    public void SetAvatar(string id, string dataUrl)
    {
        var account = Find(id);
        if (account is null || account.Avatar == dataUrl) return;
        account.Avatar = dataUrl;
        Save();
    }

    // Chỉ xoá thư mục của ID đã có trong danh sách (không nhận đường dẫn lạ).
    public void Remove(string id)
    {
        var account = Find(id);
        if (account is null) return;
        AppPaths.TryDelete(AppPaths.Profile(account.Id));
        State.Accounts.Remove(account);
        Save();
    }
}

internal sealed class Session
{
    public string Title { get; init; } = "";
    public string DataFolder { get; init; } = "";
    public bool Temporary { get; init; }
    public bool Tv { get; init; }
    public string? AccountId { get; init; }
    public bool DiscardIfNotSignedIn { get; init; }
    public bool SignedIn { get; set; }

    public static Session For(Store store, string choice)
    {
        if (choice is "guest" or "once")
        {
            bool tv = choice == "once";
            var folder = Path.Combine(AppPaths.Temp, Guid.NewGuid().ToString("N"));
            return new Session { Title = tv ? "QR 1 lần" : "Guest", DataFolder = folder, Temporary = true, Tv = tv };
        }
        bool isNew = choice is "add" or "addtv";
        var account = isNew ? store.Add(choice == "addtv" ? "tv" : "web") : store.Find(choice)!;
        return new Session
        {
            Title = account.Name,
            DataFolder = AppPaths.Profile(account.Id),
            AccountId = account.Id,
            Tv = account.Mode == "tv",
            // Đăng nhập Google kiểm tra được bằng cookie; giao diện TV thì không nên luôn giữ lại.
            DiscardIfNotSignedIn = isNew && account.Mode == "web",
        };
    }
}

internal static class Windows
{
    public static void Restore(Form form, WindowPlace? p, Size fallback)
    {
        form.Size = fallback;
        form.StartPosition = FormStartPosition.CenterScreen;
        if (p is null || p.Width < 400 || p.Height < 300) return;
        var bounds = new Rectangle(p.X, p.Y, p.Width, p.Height);
        if (!Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(bounds))) return; // màn hình cũ đã tháo
        form.StartPosition = FormStartPosition.Manual;
        form.Bounds = bounds;
        if (p.Maximized) form.WindowState = FormWindowState.Maximized;
    }

    public static WindowPlace Capture(Form form)
    {
        var b = form.WindowState == FormWindowState.Normal ? form.Bounds : form.RestoreBounds;
        return new WindowPlace { X = b.X, Y = b.Y, Width = b.Width, Height = b.Height, Maximized = form.WindowState == FormWindowState.Maximized };
    }
}
