using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ControlCenter.Core.Sys;

/// <summary>
/// Докачка и установка недостающих компонентов:
///  • PawnIO — подписанный драйвер, через который LibreHardwareMonitor читает датчики платы и управляет вентиляторами;
///  • Visual C++ Redistributable — нужен OpenRGB;
///  • OpenRGB — сервер подсветки, ставится в %ProgramData%\ControlCenter\OpenRGB и запускается программой.
/// Защита: скачивание только по HTTPS и только с официальных адресов; у .exe проверяется цифровая подпись Windows
/// (Authenticode) — неподписанный или изменённый установщик не запускается.
/// </summary>
public sealed class Components
{
    public const string PawnIoUrl = "https://github.com/namazso/PawnIO.Setup/releases/latest/download/PawnIO_setup.exe";
    public const string VcRedistUrl = "https://aka.ms/vs/17/release/vc_redist.x64.exe";
    const string OpenRgbApi = "https://codeberg.org/api/v1/repos/OpenRGB/OpenRGB/releases/latest";
    const string OpenRgbPage = "https://openrgb.org/releases.html";

    static readonly string[] AllowedHosts =
    {
        "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com",
        "codeberg.org", "openrgb.org", "aka.ms", "download.visualstudio.microsoft.com",
    };

    public static readonly string Dir = Path.Combine(Settings.Dir, "components");
    public static readonly string OpenRgbDir = Path.Combine(Settings.Dir, "OpenRGB");

    readonly Settings _settings;
    readonly Action<string, object> _emit;
    readonly Action _restartCore;
    readonly Dictionary<string, Item> _items = new();
    readonly object _lock = new();
    Process? _openRgb;
    public bool Busy { get; private set; }

    public Components(Settings settings, Action<string, object> emit, Action restartCore)
    {
        _settings = settings; _emit = emit; _restartCore = restartCore;
        foreach (var id in new[] { "pawnio", "vcredist", "openrgb" }) _items[id] = new Item { Id = id };
    }

    public sealed class Item
    {
        public string Id { get; set; } = "";
        /// <summary>missing | installed | external | downloading | installing | failed | reboot</summary>
        public string State { get; set; } = "missing";
        public double Pct { get; set; }
        public string? Version { get; set; }
        public string? Error { get; set; }
    }

    // ---------------- Состояние ----------------

    public static bool PawnIoInstalled()
    {
        try { return LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled; } catch { return false; }
    }

    public static bool VcRedistInstalled()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64");
            return k?.GetValue("Installed") is int i && i == 1;
        }
        catch { return false; }
    }

    public string? OpenRgbExe()
    {
        var p = _settings.Components.OpenRgbPath;
        return !string.IsNullOrEmpty(p) && File.Exists(p) ? p : null;
    }

    public void Refresh(bool rgbConnected)
    {
        lock (_lock)
        {
            void Set(string id, string state, string? ver = null)
            {
                var it = _items[id];
                if (it.State is "downloading" or "installing") return;
                if (it.State == "reboot" && state == "missing") return;
                if (it.State == "failed" && state == "missing") return;
                it.State = state; it.Version = ver ?? it.Version;
            }
            string? pv = null;
            try { pv = LibreHardwareMonitor.PawnIo.PawnIo.Version?.ToString(); } catch { /* ignore */ }
            Set("pawnio", PawnIoInstalled() ? "installed" : "missing", pv);
            Set("vcredist", VcRedistInstalled() ? "installed" : "missing");
            Set("openrgb", OpenRgbExe() != null ? "installed" : rgbConnected ? "external" : "missing", _settings.Components.OpenRgbVersion);
        }
    }

    public object State()
    {
        lock (_lock) return new { busy = Busy, items = _items.Values.Select(i => new { i.Id, i.State, i.Pct, i.Version, i.Error }).ToArray() };
    }

    void Push() => _emit("components", State());

    void Update(string id, string state, double pct = 0, string? error = null)
    {
        lock (_lock)
        {
            var it = _items[id];
            it.State = state; it.Pct = pct; it.Error = error;
        }
        Push();
    }

    // ---------------- Установка ----------------

    public void Install(string[] ids)
    {
        lock (_lock)
        {
            if (Busy) return;
            Busy = true;
        }
        Push();
        var th = new Thread(() =>
        {
            var restart = false;
            try
            {
                // Порядок важен: драйвер → среда выполнения → OpenRGB
                if (ids.Contains("pawnio") && !PawnIoInstalled())
                    restart |= InstallPawnIo();
                if (ids.Contains("openrgb") && !VcRedistInstalled())
                    InstallVcRedist();
                if (ids.Contains("openrgb") && OpenRgbExe() == null)
                    InstallOpenRgb();
            }
            catch (Exception e) { Log.Write("components: " + e); }
            finally
            {
                lock (_lock) Busy = false;
                Push();
            }
            if (restart)
            {
                // LibreHardwareMonitor подхватывает драйвер только при запуске — перезапускаем ядро
                _emit("toast", new { key = "compRestart" });
                Thread.Sleep(800);
                _restartCore();
            }
        }) { IsBackground = true, Name = "components" };
        th.Start();
    }

    bool InstallPawnIo()
    {
        try
        {
            var exe = Download("pawnio", PawnIoUrl, "PawnIO_setup.exe");
            RequireSignature(exe);
            Update("pawnio", "installing", 100);
            var code = Run(exe, "-install -silent", 180);
            if (code == 3010) { Update("pawnio", "reboot", 100); _emit("toast", new { key = "compReboot" }); return false; }
            if (code != 0) throw new Exception($"PawnIO setup exit code {code}");
            Update("pawnio", "installed", 100);
            _emit("toast", new { key = "compInstalled", name = "PawnIO" });
            return true;
        }
        catch (Exception e) { Fail("pawnio", e); return false; }
    }

    void InstallVcRedist()
    {
        try
        {
            var exe = Download("vcredist", VcRedistUrl, "vc_redist.x64.exe");
            RequireSignature(exe);
            Update("vcredist", "installing", 100);
            var code = Run(exe, "/install /quiet /norestart", 600);
            // 1638 — уже установлена более новая версия, 3010 — нужна перезагрузка (для OpenRGB не критично)
            if (code is not (0 or 1638 or 3010)) throw new Exception($"VC++ exit code {code}");
            Update("vcredist", "installed", 100);
        }
        catch (Exception e) { Fail("vcredist", e); }
    }

    void InstallOpenRgb()
    {
        try
        {
            Update("openrgb", "downloading", 0);
            var (url, version) = FindOpenRgb();
            if (!url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) throw new Exception("OpenRGB: zip archive not found");
            var zip = Download("openrgb", url, "OpenRGB.zip");
            Update("openrgb", "installing", 100);

            StopOpenRgb();
            var tmp = OpenRgbDir + ".new";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            ZipFile.ExtractToDirectory(zip, tmp);
            var exe = Directory.EnumerateFiles(tmp, "OpenRGB.exe", SearchOption.AllDirectories).FirstOrDefault()
                      ?? throw new Exception("OpenRGB.exe not found in archive");
            if (Directory.Exists(OpenRgbDir)) Directory.Delete(OpenRgbDir, true);
            Directory.Move(tmp, OpenRgbDir);
            var final = Path.Combine(OpenRgbDir, Path.GetRelativePath(tmp, exe));

            _settings.Components.OpenRgbPath = final;
            _settings.Components.OpenRgbVersion = version;
            _settings.Components.OpenRgbManaged = true;
            _settings.Save();
            lock (_lock) _items["openrgb"].Version = version;
            Update("openrgb", "installed", 100);
            _emit("toast", new { key = "compInstalled", name = "OpenRGB" });
            StartOpenRgb();
        }
        catch (Exception e) { Fail("openrgb", e); }
    }

    void Fail(string id, Exception e)
    {
        Log.Write($"install {id}: {e.Message}");
        Update(id, "failed", 0, e.Message);
        _emit("toast", new { key = "compFailed", name = id switch { "pawnio" => "PawnIO", "vcredist" => "Visual C++", _ => "OpenRGB" } });
    }

    // ---------------- OpenRGB: поиск выпуска, запуск ----------------

    (string url, string? version) FindOpenRgb()
    {
        using var http = Http();
        // 1) официальный API Codeberg
        try
        {
            var json = http.GetStringAsync(OpenRgbApi).GetAwaiter().GetResult();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            var ver = tag?.Replace("release_", "");
            if (root.TryGetProperty("assets", out var assets))
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.GetProperty("name").GetString() ?? "";
                    if (IsWin64Zip(name)) return (a.GetProperty("browser_download_url").GetString()!, ver);
                }
            if (root.TryGetProperty("body", out var body))
            {
                var m = Regex.Matches(body.GetString() ?? "", @"https://[^\s\)\]""']+\.zip").Select(x => x.Value).FirstOrDefault(u => IsWin64Zip(Path.GetFileName(u)));
                if (m != null) return (m, ver);
            }
        }
        catch (Exception e) { Log.Write("openrgb api: " + e.Message); }

        // 2) страница загрузок openrgb.org
        try
        {
            var page = http.GetStringAsync(OpenRgbPage).GetAwaiter().GetResult();
            var links = Regex.Matches(page, @"href=""([^""]+\.zip)""").Select(m => m.Groups[1].Value)
                .Select(h => h.StartsWith("http") ? h : new Uri(new Uri(OpenRgbPage), h).ToString())
                .Where(u => IsWin64Zip(Path.GetFileName(u))).ToList();
            var best = links.FirstOrDefault();
            if (best != null)
            {
                var v = Regex.Match(best, @"OpenRGB_([0-9][0-9a-z\.]*)_Windows", RegexOptions.IgnoreCase).Groups[1].Value;
                return (best, string.IsNullOrEmpty(v) ? null : v);
            }
        }
        catch (Exception e) { Log.Write("openrgb page: " + e.Message); }

        throw new Exception("OpenRGB download not found");
    }

    static bool IsWin64Zip(string name) =>
        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
        && name.Contains("Windows", StringComparison.OrdinalIgnoreCase)
        && name.Contains("64", StringComparison.Ordinal)
        && !name.Contains("arm", StringComparison.OrdinalIgnoreCase)
        && !name.Contains("32", StringComparison.Ordinal)
        && !name.Contains("debug", StringComparison.OrdinalIgnoreCase);

    /// <summary>Запустить OpenRGB с SDK-сервером, если мы его ставили и он ещё не работает.</summary>
    public void EnsureOpenRgbRunning()
    {
        var exe = OpenRgbExe();
        if (exe == null || !_settings.Components.OpenRgbManaged) return;
        if (_openRgb is { HasExited: false }) return;
        if (Process.GetProcessesByName("OpenRGB").Length > 0) return;
        StartOpenRgb();
    }

    void StartOpenRgb()
    {
        var exe = OpenRgbExe();
        if (exe == null) return;
        try
        {
            _openRgb = Process.Start(new ProcessStartInfo(exe)
            {
                ArgumentList = { "--server", "--startminimized" },
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            Log.Write("openrgb started");
        }
        catch (Exception e) { Log.Write("openrgb start: " + e.Message); }
    }

    public void StopOpenRgb()
    {
        try { if (_openRgb is { HasExited: false }) { _openRgb.Kill(true); _openRgb.WaitForExit(3000); } }
        catch { /* ignore */ }
        _openRgb = null;
    }

    // ---------------- Загрузка и проверка ----------------

    static HttpClient Http()
    {
        var h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 8 }) { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ControlCenter", "1.0"));
        return h;
    }

    static void CheckHost(Uri u)
    {
        if (u.Scheme != "https" || !AllowedHosts.Any(a => u.Host.Equals(a, StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("." + a, StringComparison.OrdinalIgnoreCase)))
            throw new Exception("Untrusted download host: " + u.Host);
    }

    string Download(string id, string url, string fileName)
    {
        CheckHost(new Uri(url));
        Directory.CreateDirectory(Dir);
        var path = Path.Combine(Dir, fileName);
        Update(id, "downloading", 0);
        using var http = Http();
        using var resp = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        resp.EnsureSuccessStatusCode();
        CheckHost(resp.RequestMessage!.RequestUri!); // адрес после всех перенаправлений
        var total = resp.Content.Headers.ContentLength ?? 0;
        using (var src = resp.Content.ReadAsStream())
        using (var dst = File.Create(path))
        {
            var buf = new byte[81920];
            long done = 0; var lastPush = DateTime.MinValue;
            int n;
            while ((n = src.Read(buf, 0, buf.Length)) > 0)
            {
                dst.Write(buf, 0, n);
                done += n;
                if (total > 0 && (DateTime.UtcNow - lastPush).TotalMilliseconds > 250)
                {
                    lastPush = DateTime.UtcNow;
                    Update(id, "downloading", Math.Min(99, done * 100.0 / total));
                }
            }
        }
        Log.Write($"downloaded {url} -> {path} ({new FileInfo(path).Length} bytes)");
        return path;
    }

    static int Run(string exe, string args, int timeoutSec)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true })!;
        if (!p.WaitForExit(timeoutSec * 1000)) { try { p.Kill(true); } catch { /* ignore */ } throw new Exception("installer timeout"); }
        return p.ExitCode;
    }

    // Проверка цифровой подписи через WinVerifyTrust (тот же механизм, что у Windows при запуске программ)
    static void RequireSignature(string file)
    {
        if (!IsSigned(file)) { try { File.Delete(file); } catch { /* ignore */ } throw new Exception("Invalid digital signature"); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WinTrustFileInfo
    {
        public uint cbStruct; public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WinTrustData
    {
        public uint cbStruct; public IntPtr pPolicyCallbackData; public IntPtr pSIPClientData; public uint dwUIChoice;
        public uint fdwRevocationChecks; public uint dwUnionChoice; public IntPtr pFile; public uint dwStateAction;
        public IntPtr hWVTStateData; public IntPtr pwszURLReference; public uint dwProvFlags; public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref WinTrustData data);

    static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    static bool IsSigned(string file)
    {
        var fi = new WinTrustFileInfo { cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(), pcwszFilePath = file };
        var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(fi, pFile, false);
            var data = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = 2,          // WTD_UI_NONE
                fdwRevocationChecks = 0, // WTD_REVOKE_NONE
                dwUnionChoice = 1,       // WTD_CHOICE_FILE
                pFile = pFile,
                dwStateAction = 1,       // WTD_STATEACTION_VERIFY
            };
            var r = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data);
            data.dwStateAction = 2;      // WTD_STATEACTION_CLOSE
            WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data);
            Marshal.DestroyStructure<WinTrustFileInfo>(pFile);
            return r == 0;
        }
        finally { Marshal.FreeHGlobal(pFile); }
    }
}
