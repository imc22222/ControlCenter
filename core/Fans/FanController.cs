using ControlCenter.Core.Hardware;

namespace ControlCenter.Core;

public static class FanCurves
{
    public static int[][] Quiet() => new[] { new[] { 30, 20 }, new[] { 50, 28 }, new[] { 65, 40 }, new[] { 80, 65 }, new[] { 95, 100 } };
    public static int[][] Standard() => new[] { new[] { 30, 30 }, new[] { 50, 40 }, new[] { 65, 55 }, new[] { 80, 80 }, new[] { 90, 100 } };
    public static int[][] Perf() => new[] { new[] { 30, 40 }, new[] { 45, 55 }, new[] { 60, 70 }, new[] { 75, 90 }, new[] { 85, 100 } };
    public static int[][] Full() => new[] { new[] { 30, 100 }, new[] { 45, 100 }, new[] { 60, 100 }, new[] { 75, 100 }, new[] { 90, 100 } };

    public static int[][]? Preset(string mode) => mode switch
    {
        "quiet" => Quiet(),
        "standard" => Standard(),
        "perf" => Perf(),
        "full" => Full(),
        _ => null
    };

    public static float Eval(int[][] pts, float t)
    {
        if (t <= pts[0][0]) return pts[0][1];
        for (var i = 1; i < pts.Length; i++)
        {
            var a = pts[i - 1]; var b = pts[i];
            if (t <= b[0]) return a[1] + (b[1] - a[1]) * (t - a[0]) / Math.Max(1f, b[0] - a[0]);
        }
        return pts[^1][1];
    }

    /// <summary>Проверка и нормализация кривой из интерфейса: 5 точек, температура растёт, значения в границах.</summary>
    public static int[][] Sanitize(int[][]? pts)
    {
        if (pts == null || pts.Length != 5 || pts.Any(p => p == null || p.Length != 2)) return Standard();
        var r = new int[5][];
        var lo = 20;
        for (var i = 0; i < 5; i++)
        {
            var t = Math.Clamp(pts[i][0], lo, 100 - (4 - i) * 2);
            r[i] = new[] { t, Math.Clamp(pts[i][1], 0, 100) };
            lo = t + 2;
        }
        // Кривая не должна снижать обороты с ростом температуры
        for (var i = 1; i < 5; i++) r[i][1] = Math.Max(r[i][1], r[i - 1][1]);
        return r;
    }
}

/// <summary>
/// Программное управление вентиляторами с защитой:
///  • по умолчанию разъёмы остаются под управлением BIOS/драйвера;
///  • минимальные обороты для CPU-кулера и помпы;
///  • аварийный режим 100 % при перегреве;
///  • при пропаже датчика температуры вентилятор возвращается под управление BIOS;
///  • при выходе (в т.ч. по ошибке) все вентиляторы возвращаются под управление BIOS.
/// </summary>
public sealed class FanController
{
    const float CpuMin = 25, PumpMin = 60, CaseMin = 15;
    const float EmergencyCpu = 90, EmergencyGpu = 87, EmergencyExit = 5;
    const float RampDownPerSec = 4;

    readonly HardwareMonitor _hw;
    readonly Settings _settings;
    List<FanHandle> _fans = new();
    readonly Dictionary<string, float> _last = new();
    readonly HashSet<string> _touched = new();
    readonly HashSet<string> _stopped = new();
    bool _emergency;
    DateTime _lastRun = DateTime.UtcNow;

    public FanController(HardwareMonitor hw, Settings settings)
    {
        _hw = hw; _settings = settings;
        Refresh();
    }

    public void Refresh()
    {
        try { _fans = _hw.Fans(); }
        catch (Exception e) { Log.Write("fans: " + e.Message); _fans = new(); }
    }

    public bool Emergency => _emergency;

    public void Tick()
    {
        var now = DateTime.UtcNow;
        var dt = (float)Math.Clamp((now - _lastRun).TotalSeconds, 0.1, 5);
        _lastRun = now;

        var tCpu = _hw.CpuTemp;
        var tGpu = _hw.GpuTemp;
        float? tAvg = tCpu.HasValue && tGpu.HasValue ? (tCpu + tGpu) / 2 : tCpu ?? tGpu;

        if (!_emergency && (tCpu >= EmergencyCpu || tGpu >= EmergencyGpu)) { _emergency = true; Log.Write($"emergency ON cpu={tCpu} gpu={tGpu}"); }
        else if (_emergency && (tCpu ?? 0) < EmergencyCpu - EmergencyExit && (tGpu ?? 0) < EmergencyGpu - EmergencyExit) { _emergency = false; Log.Write("emergency OFF"); }

        foreach (var f in _fans.Where(f => f.Controllable))
        {
            try
            {
                var cfg = _settings.Fans.TryGetValue(f.Id, out var c) ? c : null;
                var mode = cfg?.Mode ?? "auto";
                if (_emergency && (mode != "auto" || _touched.Contains(f.Id)))
                {
                    Set(f, 100);
                    continue;
                }
                if (mode == "auto") { Release(f); continue; }

                var src = f.Source;
                var t = src == "cpu" ? tCpu : src == "gpu" ? tGpu : tAvg;
                if (t == null) { Release(f); continue; } // нет датчика — не рискуем

                // Режим 0 дБ для видеокарты: ниже порога управление отдаётся драйверу (у большинства карт вентиляторы стоят)
                if (f.IsGpu && _settings.GpuZero && t < 50) { Release(f); continue; }

                var target = FanCurves.Eval(cfg!.Points, t.Value);

                // Остановка корпусных вентиляторов с гистерезисом 3 °C
                if (src == "avg" && _settings.FanStop)
                {
                    if (t < 40) _stopped.Add(f.Id);
                    else if (t >= 43) _stopped.Remove(f.Id);
                    if (_stopped.Contains(f.Id)) { Set(f, 0, true); continue; }
                }
                else _stopped.Remove(f.Id);

                var min = f.IsPump ? PumpMin : src == "cpu" ? CpuMin : f.IsGpu ? 0 : CaseMin;
                target = Math.Max(target, min);

                // Плавное снижение оборотов, рост — сразу
                if (_last.TryGetValue(f.Id, out var prev) && target < prev)
                    target = Math.Max(target, prev - RampDownPerSec * dt);

                Set(f, target);
            }
            catch (Exception e)
            {
                Log.Write($"fan {f.Name}: {e.Message}");
                Release(f);
            }
        }
    }

    void Set(FanHandle f, float pct, bool allowZero = false)
    {
        var c = f.Control!;
        var min = allowZero ? 0 : c.MinSoftwareValue;
        pct = Math.Clamp(pct, Math.Max(0, min), Math.Min(100, c.MaxSoftwareValue <= 0 ? 100 : c.MaxSoftwareValue));
        if (_last.TryGetValue(f.Id, out var prev) && Math.Abs(prev - pct) < 0.5f && _touched.Contains(f.Id)) return;
        c.SetSoftware(pct);
        _last[f.Id] = pct;
        _touched.Add(f.Id);
    }

    void Release(FanHandle f)
    {
        if (!_touched.Contains(f.Id)) return;
        try { f.Control?.SetDefault(); } catch (Exception e) { Log.Write($"release {f.Name}: {e.Message}"); }
        _touched.Remove(f.Id);
        _last.Remove(f.Id);
    }

    /// <summary>Вернуть все вентиляторы под управление BIOS/драйвера.</summary>
    public void ReleaseAll()
    {
        foreach (var f in _fans.Where(f => f.Controllable))
        {
            try { f.Control!.SetDefault(); } catch { /* ignore */ }
        }
        _touched.Clear();
        _last.Clear();
    }

    public List<FanState> States()
    {
        return _fans.Select(f =>
        {
            float? pct = null;
            if (f.Control != null)
            {
                var v = f.ControlSensor!.Value;
                pct = v.HasValue && !float.IsNaN(v.Value) ? v : null;
            }
            var rpm = f.Rpm?.Value;
            return new FanState
            {
                Id = f.Id,
                Name = f.Name,
                Src = f.Source,
                Gpu = f.IsGpu,
                Controllable = f.Controllable,
                Pump = f.IsPump,
                Rpm = rpm.HasValue && !float.IsNaN(rpm.Value) ? rpm : null,
                Pct = pct,
                Mode = _settings.Fans.TryGetValue(f.Id, out var c) ? c.Mode : "auto",
            };
        }).ToList();
    }
}
