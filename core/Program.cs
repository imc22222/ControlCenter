using System.Collections.Concurrent;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using ControlCenter.Core;
using ControlCenter.Core.Gpu;
using ControlCenter.Core.Hardware;
using ControlCenter.Core.Rgb;
using ControlCenter.Core.Sys;
using ControlCenter.Core.Updates;

// ControlCenter.Core — фоновое ядро. Общается с интерфейсом (Electron) строками JSON через stdin/stdout,
// поэтому не открывает ни одного сетевого порта. Если интерфейс закрылся или упал (stdin закрыт),
// ядро возвращает вентиляторы под управление BIOS и завершается.

var appExe = args.SkipWhile(a => a != "--app").Skip(1).FirstOrDefault();
var core = new Core(appExe);
return core.Run();

sealed class Core
{
    readonly string? _appExe;
    readonly Settings _settings = Settings.Load();
    readonly BlockingCollection<JsonObject> _cmds = new();
    readonly object _out = new();
    volatile bool _stop;
    int _cleaned;

    HardwareMonitor? _hw;
    FanController? _fans;
    readonly GpuTuner _gpu = new();
    RgbController? _rgb;
    UpdateService? _upd;
    Components? _comp;
    public int ExitCode { get; private set; }

    static readonly JsonSerializerOptions Compact = new(Settings.JsonOptions) { WriteIndented = false };
    static readonly string BootGuard = Path.Combine(Settings.Dir, "gpu-boot.pending");

    public Core(string? appExe) { _appExe = appExe; }

    public void Emit(string type, object data)
    {
        try
        {
            var line = JsonSerializer.Serialize(new { t = type, d = data }, Compact);
            lock (_out) { Console.Out.WriteLine(line); Console.Out.Flush(); }
        }
        catch (Exception e) { Log.Write("emit: " + e.Message); }
    }

    public int Run()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.InputEncoding = System.Text.Encoding.UTF8;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Cleanup();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { Log.Write("FATAL " + e.ExceptionObject); Cleanup(); };
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; _stop = true; };

        var admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        Log.Write($"start admin={admin}");

        new Thread(ReadInput) { IsBackground = true, Name = "stdin" }.Start();

        try
        {
            _hw = new HardwareMonitor();
            _hw.Update();
            _fans = new FanController(_hw, _settings);
            _fans.ReleaseAll(); // чистый старт: всё под управлением BIOS, пока не применится сохранённая кривая
        }
        catch (Exception e) { Log.Write("hw init: " + e); }

        _gpu.Init();
        _upd = new UpdateService(_settings, Emit);
        _comp = new Components(_settings, Emit, () => { ExitCode = 75; _stop = true; _cmds.Add(new JsonObject { ["c"] = "noop" }); });
        _comp.Refresh(false);
        _comp.EnsureOpenRgbRunning();
        _rgb = new RgbController(_settings);
        _rgb.Start();

        Emit("hello", new
        {
            version = typeof(Core).Assembly.GetName().Version?.ToString(3),
            admin,
            driver = _hw?.DriverInstalled ?? false,
            settings = new
            {
                ui = _settings.Ui,
                fans = _settings.Fans,
                fanStop = _settings.FanStop,
                gpuZero = _settings.GpuZero,
                rgb = _settings.Rgb,
                gpu = _settings.Gpu,
                app = _settings.App,
            },
            gpu = new { supported = _gpu.Supported, name = _gpu.Name, driver = _gpu.Driver, caps = _gpu.Caps },
            components = _comp.State(),
        });

        RestoreGpuOnBoot();
        _upd.LoadInstalled();
        SendDevices();

        var lastTick = DateTime.MinValue;
        var lastRgb = DateTime.MinValue;
        var nextAutoCheck = DateTime.UtcNow.AddMinutes(2);
        while (!_stop)
        {
            var loopStart = DateTime.UtcNow;
            // Команды интерфейса
            while (_cmds.TryTake(out var cmd))
            {
                try { Handle(cmd); }
                catch (Exception e) { Log.Write($"cmd {cmd["c"]}: {e.Message}"); }
            }

            try
            {
                _hw?.Update();
                _fans?.Tick();
            }
            catch (Exception e) { Log.Write("loop: " + e.Message); }

            var poll = Math.Clamp((int?)_settings.Ui["poll"]?.GetValue<double>() ?? 1, 1, 5);
            if ((DateTime.UtcNow - lastTick).TotalSeconds >= poll - 0.05)
            {
                lastTick = DateTime.UtcNow;
                if (_hw != null)
                {
                    var snap = _hw.Snapshot();
                    snap.Fans = _fans?.States() ?? new();
                    Emit("tick", new { snap, emergency = _fans?.Emergency ?? false });
                }
            }
            if ((DateTime.UtcNow - lastRgb).TotalSeconds >= 3)
            {
                lastRgb = DateTime.UtcNow;
                Emit("rgb", _rgb!.State());
                var connected = _rgb.Status == "connected";
                if (!connected) _comp!.EnsureOpenRgbRunning();
                _comp!.Refresh(connected);
                Emit("components", _comp.State());
            }
            if (_settings.App.Notify && DateTime.UtcNow >= nextAutoCheck)
            {
                nextAutoCheck = DateTime.UtcNow.AddHours(6);
                var last = DateTime.TryParse(_settings.LastUpdateCheck, out var d) ? d : DateTime.MinValue;
                if ((DateTime.Now - last).TotalHours >= 24)
                    _upd.Check(found => { if (found > 0) Emit("notify", new { key = "updAvail", count = found }); });
            }

            var spent = (DateTime.UtcNow - loopStart).TotalMilliseconds;
            // Ждём до следующей секунды, но сразу просыпаемся по команде интерфейса
            if (_cmds.TryTake(out var next, (int)Math.Max(10, 1000 - spent)))
                _cmds.Add(next);
        }

        Cleanup();
        return ExitCode;
    }

    void ReadInput()
    {
        try
        {
            string? line;
            while ((line = Console.In.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    if (JsonNode.Parse(line) is JsonObject o) _cmds.Add(o);
                }
                catch (Exception e) { Log.Write("bad cmd: " + e.Message); }
            }
        }
        catch (Exception e) { Log.Write("stdin: " + e.Message); }
        // Интерфейс закрылся — завершаемся безопасно
        _stop = true;
        _cmds.Add(new JsonObject { ["c"] = "noop" });
    }

    T? Get<T>(JsonObject o, string key) => o[key] is { } n ? n.Deserialize<T>(Settings.JsonOptions) : default;

    void Handle(JsonObject cmd)
    {
        switch ((string?)cmd["c"])
        {
            case "ui":
                if (cmd["ui"] is JsonObject ui) { _settings.Ui = (JsonObject)ui.DeepClone(); _settings.Save(); }
                break;

            case "fan":
            {
                var id = (string?)cmd["id"];
                if (string.IsNullOrEmpty(id)) break;
                var mode = (string?)cmd["mode"] ?? "auto";
                if (mode is not ("auto" or "quiet" or "standard" or "perf" or "full" or "custom")) break;
                var pts = FanCurves.Preset(mode) ?? FanCurves.Sanitize(Get<int[][]>(cmd, "points"));
                _settings.Fans[id] = new FanSetting { Mode = mode, Points = pts };
                _settings.Save();
                break;
            }

            case "fanOpts":
                if (cmd["fanStop"] is { } fs) _settings.FanStop = fs.GetValue<bool>();
                if (cmd["gpuZero"] is { } gz) _settings.GpuZero = gz.GetValue<bool>();
                _settings.Save();
                break;

            case "rgb":
            {
                var r = Get<RgbSetting>(cmd, "rgb");
                if (r == null) break;
                r.Bright = Math.Clamp(r.Bright, 0, 100);
                r.Speed = Math.Clamp(r.Speed, 0, 100);
                if (r.Effect is not ("static" or "breath" or "wave" or "rainbow" or "off")) r.Effect = "static";
                if (!System.Text.RegularExpressions.Regex.IsMatch(r.Color ?? "", "^#[0-9A-Fa-f]{6}$")) r.Color = "#2F7BFF";
                r.Enabled = true;
                _settings.Rgb = r;
                _settings.Save();
                _rgb?.Changed();
                break;
            }

            case "rgbReconnect":
                _rgb?.Reconnect();
                break;

            case "gpuApply":
            {
                var g = Get<GpuSetting>(cmd, "gpu");
                if (g == null || !_gpu.Supported) { Emit("toast", new { key = "gpuUnsupported" }); break; }
                g.Boot = _settings.Gpu.Boot;
                var failed = _gpu.Apply(g);
                g.Applied = true;
                _settings.Gpu = g;
                _settings.Save();
                Emit("toast", new { key = failed.Count == 0 ? (g.UvOn ? "gpuUvApplied" : "gpuApplied") : "gpuPartial", failed });
                break;
            }

            case "gpuReset":
                _gpu.Reset();
                _settings.Gpu = new GpuSetting { Boot = _settings.Gpu.Boot };
                _settings.Save();
                Emit("toast", new { key = "gpuReset" });
                break;

            case "gpuBoot":
                _settings.Gpu.Boot = cmd["on"]?.GetValue<bool>() ?? false;
                _settings.Save();
                break;

            case "updCheck":
                _upd?.Check();
                break;

            case "updInstall":
                _upd?.Install(Get<string[]>(cmd, "ids") ?? Array.Empty<string>());
                break;

            case "app":
            {
                var a = Get<AppSetting>(cmd, "app");
                if (a == null) break;
                if (a.Autostart != _settings.App.Autostart)
                {
                    if (!Autostart.Set(a.Autostart, _appExe))
                    {
                        a.Autostart = !a.Autostart;
                        Emit("toast", new { key = "autostartFailed" });
                    }
                }
                _settings.App = a;
                _settings.Save();
                Emit("app", a);
                break;
            }

            case "compInstall":
                _comp?.Install(Get<string[]>(cmd, "ids") ?? Array.Empty<string>());
                break;

            case "devices":
                SendDevices();
                break;

            case "quit":
                _stop = true;
                break;
        }
    }

    void SendDevices()
    {
        if (_hw == null) return;
        try { Emit("devices", DeviceInfo.Collect(_hw, _gpu.Driver, _gpu.Caps.PowerDefaultW)); }
        catch (Exception e) { Log.Write("devices: " + e.Message); }
    }

    /// <summary>
    /// Восстановление настроек GPU при запуске. Защита: перед применением создаётся файл-метка, через 90 с она удаляется.
    /// Если при следующем запуске метка осталась — значит система зависла или перезагрузилась сразу после применения,
    /// и автоприменение отключается.
    /// </summary>
    void RestoreGpuOnBoot()
    {
        var g = _settings.Gpu;
        if (!_gpu.Supported || !g.Boot || !g.Applied) return;
        if (File.Exists(BootGuard))
        {
            Log.Write("gpu boot guard tripped — auto-apply disabled");
            _settings.Gpu.Boot = false;
            _settings.Save();
            try { File.Delete(BootGuard); } catch { /* ignore */ }
            Emit("toast", new { key = "gpuGuard" });
            Emit("gpuBoot", new { on = false });
            return;
        }
        // Применяем только при свежем запуске Windows (первые 10 минут), иначе настройки уже в драйвере
        if (Environment.TickCount64 > 10 * 60 * 1000) return;
        try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(BootGuard, DateTime.Now.ToString("o")); } catch { /* ignore */ }
        _gpu.Apply(g);
        new Timer(_ => { try { File.Delete(BootGuard); } catch { /* ignore */ } }, null, 90_000, Timeout.Infinite);
    }

    void Cleanup()
    {
        if (Interlocked.Exchange(ref _cleaned, 1) == 1) return;
        Log.Write("cleanup");
        try { _fans?.ReleaseAll(); } catch { /* ignore */ }
        try { _rgb?.Dispose(); } catch { /* ignore */ }
        try { _comp?.StopOpenRgb(); } catch { /* ignore */ }
        try { _gpu.Shutdown(); } catch { /* ignore */ }
        try { _hw?.Dispose(); } catch { /* ignore */ }
    }
}
