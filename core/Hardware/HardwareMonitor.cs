using LibreHardwareMonitor.Hardware;

namespace ControlCenter.Core.Hardware;

/// <summary>
/// Обёртка над LibreHardwareMonitor. Все обращения к железу идут из одного потока (главного цикла),
/// поэтому синхронизация здесь не нужна.
/// </summary>
public sealed class HardwareMonitor : IDisposable
{
    readonly Computer _pc;
    public bool DriverInstalled { get; }

    public HardwareMonitor()
    {
        _pc = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsStorageEnabled = true,
            IsNetworkEnabled = false,
            IsPsuEnabled = true,
            IsBatteryEnabled = false,
        };
        try { DriverInstalled = LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled; }
        catch { DriverInstalled = false; }
        _pc.Open();
    }

    public IEnumerable<IHardware> All()
    {
        foreach (var h in _pc.Hardware)
        {
            yield return h;
            foreach (var s in h.SubHardware) yield return s;
        }
    }

    public void Update()
    {
        foreach (var h in _pc.Hardware)
        {
            try
            {
                h.Update();
                foreach (var s in h.SubHardware) s.Update();
            }
            catch (Exception e) { Log.Write($"update {h.Name}: {e.Message}"); }
        }
    }

    static bool IsGpu(HardwareType t) => t is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;

    IHardware? Cpu => _pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);

    /// <summary>Дискретная видеокарта приоритетнее встроенной.</summary>
    public IHardware? Gpu =>
        _pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuNvidia)
        ?? _pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuAmd)
        ?? _pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuIntel);

    static float? Find(IHardware? h, SensorType type, params string[] names)
    {
        if (h == null) return null;
        foreach (var n in names)
        {
            var s = h.Sensors.FirstOrDefault(x => x.SensorType == type && x.Name.Equals(n, StringComparison.OrdinalIgnoreCase) && x.Value.HasValue);
            if (s != null) return s.Value;
        }
        foreach (var n in names)
        {
            var s = h.Sensors.FirstOrDefault(x => x.SensorType == type && x.Name.Contains(n, StringComparison.OrdinalIgnoreCase) && x.Value.HasValue);
            if (s != null) return s.Value;
        }
        return null;
    }

    static float? Valid(float? v) => v is { } f && !float.IsNaN(f) && !float.IsInfinity(f) ? f : null;

    public float? CpuTemp => Valid(Find(Cpu, SensorType.Temperature, "Core (Tctl/Tdie)", "CPU Package", "Package", "Core Max", "Core Average", "Tctl", "Core"))
                             ?? Valid(Find(Board, SensorType.Temperature, "CPU"));
    public float? GpuTemp => Valid(Find(Gpu, SensorType.Temperature, "GPU Core", "Core", "GPU"));

    IHardware? Board => All().FirstOrDefault(h => h.HardwareType == HardwareType.SuperIO);

    public Snapshot Snapshot()
    {
        var cpu = Cpu;
        var gpu = Gpu;
        var mem = _pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Memory);
        var board = Board;

        var coreClocks = cpu?.Sensors.Where(s => s.SensorType == SensorType.Clock && s.Name.StartsWith("Core", StringComparison.OrdinalIgnoreCase) && s.Value > 0)
                         .Select(s => s.Value!.Value).ToList() ?? new();
        float? cpuClock = coreClocks.Count > 0 ? coreClocks.Max() : null;

        float? memUsed = Find(mem, SensorType.Data, "Memory Used", "Used Memory");
        float? memAvail = Find(mem, SensorType.Data, "Memory Available", "Available Memory");

        var snap = new Snapshot
        {
            Cpu = new()
            {
                Name = cpu?.Name,
                Load = Valid(Find(cpu, SensorType.Load, "CPU Total", "Total")),
                Clock = Valid(cpuClock),
                Temp = CpuTemp,
                Power = Valid(Find(cpu, SensorType.Power, "Package", "CPU Package", "CPU Cores")),
                Voltage = Valid(Find(cpu, SensorType.Voltage, "Core (SVI2 TFN)", "Core (SVI3 TFN)", "CPU Core", "Core #1", "Core"))
                          ?? Valid(Find(board, SensorType.Voltage, "Vcore", "CPU Core")),
            },
            Gpu = new()
            {
                Name = gpu?.Name,
                Vendor = gpu?.HardwareType switch
                {
                    HardwareType.GpuNvidia => "nvidia",
                    HardwareType.GpuAmd => "amd",
                    HardwareType.GpuIntel => "intel",
                    _ => null
                },
                Load = Valid(Find(gpu, SensorType.Load, "GPU Core", "D3D 3D", "Core")),
                Temp = GpuTemp,
                HotSpot = Valid(Find(gpu, SensorType.Temperature, "GPU Hot Spot", "Hot Spot")),
                Clock = Valid(Find(gpu, SensorType.Clock, "GPU Core", "Core")),
                MemClock = Valid(Find(gpu, SensorType.Clock, "GPU Memory", "Memory")),
                Power = Valid(Find(gpu, SensorType.Power, "GPU Package", "GPU Power", "GPU Board Power", "Package", "GPU Core")),
                MemUsed = Valid(Find(gpu, SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used")),
                MemTotal = Valid(Find(gpu, SensorType.SmallData, "GPU Memory Total")),
            },
            Ram = new()
            {
                Used = Valid(memUsed),
                Total = memUsed.HasValue && memAvail.HasValue ? memUsed + memAvail : null,
                Load = Valid(Find(mem, SensorType.Load, "Memory")),
            },
        };

        // Таблица «Датчики»: только реально существующие значения
        var list = new List<SensorRow>();
        void Add(string key, float? v, string kind) { if (Valid(v) is { } f) list.Add(new SensorRow(key, f, kind)); }
        Add("cpuClock", cpuClock, "mhz");
        Add("cpuVolt", snap.Cpu.Voltage, "v");
        Add("vrm", Find(board, SensorType.Temperature, "VRM MOS", "VRM", "MOS"), "temp");
        Add("chipset", Find(board, SensorType.Temperature, "Chipset", "PCH"), "temp");
        Add("system", Find(board, SensorType.Temperature, "System", "Motherboard"), "temp");
        var nvme = All().FirstOrDefault(h => h.HardwareType == HardwareType.Storage && h.Sensors.Any(s => s.SensorType == SensorType.Temperature && s.Value.HasValue));
        Add("ssd", nvme?.Sensors.First(s => s.SensorType == SensorType.Temperature && s.Value.HasValue).Value, "temp");
        var dimm = All().SelectMany(h => h.Sensors)
            .Where(s => s.SensorType == SensorType.Temperature && s.Hardware.HardwareType == HardwareType.Memory && s.Value.HasValue)
            .Select(s => s.Value!.Value).DefaultIfEmpty(float.NaN).Max();
        Add("dimm", dimm, "temp");
        Add("gpuClock", snap.Gpu.Clock, "mhz");
        Add("gpuHot", snap.Gpu.HotSpot, "temp");
        snap.Sensors = list;
        return snap;
    }

    // ---------------- Вентиляторы ----------------

    public List<FanHandle> Fans()
    {
        var result = new List<FanHandle>();
        foreach (var h in All())
        {
            var gpu = IsGpu(h.HardwareType);
            if (!gpu && h.HardwareType is not (HardwareType.SuperIO or HardwareType.Cooler or HardwareType.EmbeddedController)) continue;
            var controls = h.Sensors.Where(s => s.SensorType == SensorType.Control && s.Control != null).OrderBy(s => s.Index).ToList();
            var rpms = h.Sensors.Where(s => s.SensorType == SensorType.Fan).OrderBy(s => s.Index).ToList();
            var ctrlIndex = 0;
            foreach (var c in controls)
            {
                var rpm = rpms.FirstOrDefault(r => r.Index == c.Index) ?? (ctrlIndex < rpms.Count ? rpms[ctrlIndex] : null);
                result.Add(new FanHandle(c, rpm, gpu, ctrlIndex));
                ctrlIndex++;
            }
            // Вентиляторы, у которых есть обороты, но нет управления — показываем только для чтения
            foreach (var r in rpms.Where(r => !result.Any(f => f.Rpm == r)))
                result.Add(new FanHandle(null, r, gpu, -1));
        }
        return result;
    }

    // ---------------- Для раздела «Устройства» ----------------

    public IEnumerable<(string name, float value)> BoardVoltages()
    {
        var b = Board;
        if (b == null) yield break;
        foreach (var n in new[] { "+12V", "+5V", "+3.3V", "+3V3", "12V", "5V", "3VCC" })
        {
            var s = b.Sensors.FirstOrDefault(x => x.SensorType == SensorType.Voltage && x.Name.Equals(n, StringComparison.OrdinalIgnoreCase) && x.Value > 0.5f);
            if (s != null) yield return (s.Name, s.Value!.Value);
        }
    }

    public IEnumerable<IHardware> Storages() => _pc.Hardware.Where(h => h.HardwareType == HardwareType.Storage);

    public static float? Sensor(IHardware h, SensorType t, params string[] names) => Find(h, t, names);

    public void Dispose()
    {
        try { _pc.Close(); } catch (Exception e) { Log.Write("close: " + e.Message); }
    }
}

public sealed class FanHandle
{
    public ISensor? ControlSensor { get; }
    public ISensor? Rpm { get; }
    public bool IsGpu { get; }
    public int Order { get; }
    public string Id => (ControlSensor ?? Rpm)!.Identifier.ToString();
    public string Name => (ControlSensor ?? Rpm)!.Name;
    public IControl? Control => ControlSensor?.Control;
    public bool Controllable => Control != null;

    public FanHandle(ISensor? control, ISensor? rpm, bool gpu, int order)
    {
        ControlSensor = control; Rpm = rpm; IsGpu = gpu; Order = order;
    }

    /// <summary>Источник температуры по умолчанию.</summary>
    public string Source
    {
        get
        {
            if (IsGpu) return "gpu";
            var n = Name.ToLowerInvariant();
            if (n.Contains("cpu") || n.Contains("pump") || n.Contains("aio") || n.Contains("помп")) return "cpu";
            if (Order == 0 && !n.Contains("system") && !n.Contains("sys")) return "cpu"; // первый разъём — обычно CPU_FAN
            return "avg";
        }
    }

    public bool IsPump => Name.Contains("pump", StringComparison.OrdinalIgnoreCase) || Name.Contains("aio", StringComparison.OrdinalIgnoreCase);
}

public sealed class Snapshot
{
    public CpuInfo Cpu { get; set; } = new();
    public GpuInfo Gpu { get; set; } = new();
    public RamInfo Ram { get; set; } = new();
    public List<SensorRow> Sensors { get; set; } = new();
    public List<FanState> Fans { get; set; } = new();
}

public sealed class CpuInfo { public string? Name { get; set; } public float? Load { get; set; } public float? Clock { get; set; } public float? Temp { get; set; } public float? Power { get; set; } public float? Voltage { get; set; } }
public sealed class GpuInfo { public string? Name { get; set; } public string? Vendor { get; set; } public float? Load { get; set; } public float? Temp { get; set; } public float? HotSpot { get; set; } public float? Clock { get; set; } public float? MemClock { get; set; } public float? Power { get; set; } public float? MemUsed { get; set; } public float? MemTotal { get; set; } }
public sealed class RamInfo { public float? Used { get; set; } public float? Total { get; set; } public float? Load { get; set; } }
public sealed record SensorRow(string K, float V, string Kind);
public sealed class FanState
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Src { get; set; } = "avg";
    public bool Gpu { get; set; }
    public bool Controllable { get; set; }
    public bool Pump { get; set; }
    public float? Rpm { get; set; }
    public float? Pct { get; set; }
    public string Mode { get; set; } = "auto";
}
