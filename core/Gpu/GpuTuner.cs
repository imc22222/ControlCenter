namespace ControlCenter.Core.Gpu;

/// <summary>
/// Разгон, андервольт и лимиты видеокарты NVIDIA через NVML.
/// Андервольт реализован официально доступным способом: кривая V/F сдвигается вверх (смещение частоты),
/// а максимальная частота фиксируется потолком — карта достигает этой частоты на меньшем напряжении
/// и не поднимает напряжение выше нужного. Все значения ограничиваются диапазонами, которые сообщает драйвер.
/// </summary>
public sealed class GpuTuner
{
    IntPtr _dev;
    public bool Supported { get; private set; }
    public string? Name { get; private set; }
    public string? Driver { get; private set; }

    public GpuCaps Caps { get; } = new();
    uint _defaultPowerMw;
    uint? _defaultAcoustic;

    public void Init()
    {
        try
        {
            if (!Nvml.Init()) return;
            if (Nvml.nvmlDeviceGetCount_v2(out var n) != Nvml.Success || n == 0) return;
            if (Nvml.nvmlDeviceGetHandleByIndex_v2(0, out _dev) != Nvml.Success) return;
            Supported = true;
            Name = Nvml.Name(_dev);
            Driver = Nvml.DriverVersion();

            int r;
            uint mnU = 0, mxU = 0, cur = 0;
            int mn = 0, mx = 0;

            r = Nvml.Try(() => Nvml.nvmlDeviceGetPowerManagementDefaultLimit(_dev, out _defaultPowerMw));
            if (r == Nvml.Success && _defaultPowerMw > 0 &&
                Nvml.Try(() => Nvml.nvmlDeviceGetPowerManagementLimitConstraints(_dev, out mnU, out mxU)) == Nvml.Success)
            {
                Caps.Power = true;
                Caps.PowerDefaultW = (int)Math.Round(_defaultPowerMw / 1000.0);
                Caps.PowerMinPct = (int)Math.Ceiling(mnU * 100.0 / _defaultPowerMw);
                Caps.PowerMaxPct = (int)Math.Floor(mxU * 100.0 / _defaultPowerMw);
            }

            if (Nvml.Try(() => Nvml.nvmlDeviceGetGpcClkMinMaxVfOffset(_dev, out mn, out mx)) == Nvml.Success && mx > mn)
            {
                Caps.Core = true;
                // Безопасные рамки поверх ограничений драйвера
                Caps.CoreMin = Math.Max(mn, -500);
                Caps.CoreMax = Math.Min(mx, 400);
            }

            if (Nvml.Try(() => Nvml.nvmlDeviceGetMemClkMinMaxVfOffset(_dev, out mn, out mx)) == Nvml.Success && mx > mn)
            {
                Caps.Mem = true;
                Caps.MemMin = Math.Max(mn, 0);
                Caps.MemMax = Math.Min(mx, 1500);
            }

            if (Nvml.Try(() => Nvml.nvmlDeviceGetMaxClockInfo(_dev, Nvml.ClockGraphics, out mxU)) == Nvml.Success && mxU > 0)
            {
                Caps.Lock = true;
                Caps.MaxClock = (int)mxU;
            }

            if (Nvml.Try(() => Nvml.nvmlDeviceGetTemperatureThreshold(_dev, Nvml.TempAcousticCurr, out cur)) == Nvml.Success && cur > 0 &&
                Nvml.Try(() => Nvml.nvmlDeviceGetTemperatureThreshold(_dev, Nvml.TempAcousticMin, out mnU)) == Nvml.Success &&
                Nvml.Try(() => Nvml.nvmlDeviceGetTemperatureThreshold(_dev, Nvml.TempAcousticMax, out mxU)) == Nvml.Success &&
                mxU > mnU && mnU > 0)
            {
                _defaultAcoustic = cur;
                Caps.Temp = true;
                Caps.TempMin = (int)mnU;
                Caps.TempMax = (int)mxU;
                Caps.TempDefault = (int)cur;
            }
            Caps.Undervolt = Caps.Core && Caps.Lock;
        }
        catch (Exception e)
        {
            Log.Write("nvml init: " + e.Message);
            Supported = false;
        }
    }

    /// <summary>Применить настройки. Возвращает список того, что не удалось применить.</summary>
    public List<string> Apply(GpuSetting g)
    {
        var failed = new List<string>();
        if (!Supported) { failed.Add("nvml"); return failed; }

        if (Caps.Power)
        {
            var pct = Math.Clamp(g.Pl, Caps.PowerMinPct, Caps.PowerMaxPct);
            var mw = (uint)Math.Round(_defaultPowerMw * pct / 100.0);
            if (Nvml.Try(() => Nvml.nvmlDeviceSetPowerManagementLimit(_dev, mw)) != Nvml.Success) failed.Add("power");
        }

        if (Caps.Core)
        {
            var off = g.UvOn && Caps.Undervolt ? Math.Clamp(g.UvOffset, 0, Caps.CoreMax) : Math.Clamp(g.Core, Caps.CoreMin, Caps.CoreMax);
            if (Nvml.Try(() => Nvml.nvmlDeviceSetGpcClkVfOffset(_dev, off)) != Nvml.Success) failed.Add("core");
        }

        if (Caps.Lock)
        {
            if (g.UvOn && Caps.Undervolt)
            {
                var cap = (uint)Math.Clamp(g.UvCap <= 0 ? Caps.MaxClock : g.UvCap, 1200, Caps.MaxClock);
                if (Nvml.Try(() => Nvml.nvmlDeviceSetGpuLockedClocks(_dev, 0, cap)) != Nvml.Success) failed.Add("lock");
            }
            else Nvml.Try(() => Nvml.nvmlDeviceResetGpuLockedClocks(_dev));
        }

        if (Caps.Mem)
        {
            var mem = Math.Clamp(g.Mem, Caps.MemMin, Caps.MemMax);
            if (Nvml.Try(() => Nvml.nvmlDeviceSetMemClkVfOffset(_dev, mem)) != Nvml.Success) failed.Add("mem");
        }

        if (Caps.Temp && g.Tl > 0)
        {
            var t = Math.Clamp(g.Tl, Caps.TempMin, Caps.TempMax);
            if (Nvml.Try(() => Nvml.nvmlDeviceSetTemperatureThreshold(_dev, Nvml.TempAcousticCurr, ref t)) != Nvml.Success) failed.Add("temp");
        }
        Log.Write($"gpu apply uv={g.UvOn} off={g.UvOffset} cap={g.UvCap} core={g.Core} mem={g.Mem} pl={g.Pl} tl={g.Tl} failed=[{string.Join(",", failed)}]");
        return failed;
    }

    /// <summary>Вернуть заводские параметры.</summary>
    public void Reset()
    {
        if (!Supported) return;
        if (Caps.Power) Nvml.Try(() => Nvml.nvmlDeviceSetPowerManagementLimit(_dev, _defaultPowerMw));
        if (Caps.Core) Nvml.Try(() => Nvml.nvmlDeviceSetGpcClkVfOffset(_dev, 0));
        if (Caps.Mem) Nvml.Try(() => Nvml.nvmlDeviceSetMemClkVfOffset(_dev, 0));
        if (Caps.Lock) Nvml.Try(() => Nvml.nvmlDeviceResetGpuLockedClocks(_dev));
        if (Caps.Temp && _defaultAcoustic is { } d)
        {
            var t = (int)d;
            Nvml.Try(() => Nvml.nvmlDeviceSetTemperatureThreshold(_dev, Nvml.TempAcousticCurr, ref t));
        }
        Log.Write("gpu reset");
    }

    public void Shutdown()
    {
        if (Supported) Nvml.Try(Nvml.nvmlShutdown);
    }
}

public sealed class GpuCaps
{
    public bool Power { get; set; }
    public int PowerMinPct { get; set; } = 100;
    public int PowerMaxPct { get; set; } = 100;
    public int PowerDefaultW { get; set; }
    public bool Core { get; set; }
    public int CoreMin { get; set; }
    public int CoreMax { get; set; }
    public bool Mem { get; set; }
    public int MemMin { get; set; }
    public int MemMax { get; set; }
    public bool Lock { get; set; }
    public int MaxClock { get; set; }
    public bool Temp { get; set; }
    public int TempMin { get; set; }
    public int TempMax { get; set; }
    public int TempDefault { get; set; }
    public bool Undervolt { get; set; }
}
