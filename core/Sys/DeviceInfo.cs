using System.Management;
using ControlCenter.Core.Hardware;
using LibreHardwareMonitor.Hardware;

namespace ControlCenter.Core.Sys;

/// <summary>Сведения о компонентах ПК (WMI + LibreHardwareMonitor). Строки — пары ключ/значение, ключи переводит интерфейс.</summary>
public static class DeviceInfo
{
    public sealed record Card(string Cat, string Name, List<string[]> Rows);

    static IEnumerable<ManagementObject> Q(string wql)
    {
        var res = new List<ManagementObject>();
        try
        {
            using var s = new ManagementObjectSearcher(wql);
            foreach (ManagementObject o in s.Get()) res.Add(o);
        }
        catch (Exception e) { Log.Write($"wmi {wql}: {e.Message}"); }
        return res;
    }

    static string? S(ManagementObject o, string p) { try { return o[p]?.ToString()?.Trim(); } catch { return null; } }

    static string Gb(double bytes) => bytes >= 1e12 ? $"{bytes / 1e12:0.##} TB" : $"{bytes / 1073741824.0:0.#} GB";

    public static List<Card> Collect(HardwareMonitor hw, string? gpuDriver, int gpuPowerW)
    {
        var cards = new List<Card>();

        foreach (var o in Q("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L3CacheSize, SocketDesignation FROM Win32_Processor").Take(1))
        {
            var rows = new List<string[]>
            {
                new[] { "coresThreads", $"{S(o, "NumberOfCores")} / {S(o, "NumberOfLogicalProcessors")}" },
                new[] { "baseClock", double.TryParse(S(o, "MaxClockSpeed"), out var mhz) ? $"{mhz / 1000:0.0#} GHz" : "—" },
            };
            if (int.TryParse(S(o, "L3CacheSize"), out var l3) && l3 > 0) rows.Add(new[] { "l3", $"{l3 / 1024.0:0.#} MB" });
            if (!string.IsNullOrEmpty(S(o, "SocketDesignation"))) rows.Add(new[] { "socket", S(o, "SocketDesignation")! });
            cards.Add(new Card("cpu", S(o, "Name") ?? "CPU", rows));
        }

        {
            var board = Q("SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
            var bios = Q("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();
            if (board != null)
            {
                var rows = new List<string[]> { new[] { "vendor", S(board, "Manufacturer") ?? "—" } };
                if (bios != null)
                {
                    rows.Add(new[] { "bios", S(bios, "SMBIOSBIOSVersion") ?? "—" });
                    try
                    {
                        var d = ManagementDateTimeConverter.ToDateTime(S(bios, "ReleaseDate"));
                        rows.Add(new[] { "biosDate", d.ToString("dd.MM.yyyy") });
                    }
                    catch { /* ignore */ }
                }
                var sio = hw.All().FirstOrDefault(h => h.HardwareType == HardwareType.SuperIO);
                if (sio != null) rows.Add(new[] { "superio", sio.Name });
                cards.Add(new Card("board", S(board, "Product") ?? "—", rows));
            }
        }

        {
            var gpu = hw.Gpu;
            var vc = Q("SELECT Name, DriverVersion, VideoProcessor FROM Win32_VideoController")
                .FirstOrDefault(o => gpu == null || (S(o, "Name") ?? "").Contains(gpu.Name.Split(' ').Last(), StringComparison.OrdinalIgnoreCase))
                ?? Q("SELECT Name, DriverVersion FROM Win32_VideoController").FirstOrDefault();
            if (gpu != null || vc != null)
            {
                var rows = new List<string[]>();
                var total = gpu != null ? HardwareMonitor.Sensor(gpu, SensorType.SmallData, "GPU Memory Total") : null;
                if (total > 0) rows.Add(new[] { "vram", $"{total / 1024:0.#} GB" });
                rows.Add(new[] { "driver", gpuDriver ?? (vc != null ? S(vc, "DriverVersion") : null) ?? "—" });
                if (gpuPowerW > 0) rows.Add(new[] { "tgp", $"{gpuPowerW} W" });
                if (gpu != null) rows.Add(new[] { "vendor", gpu.HardwareType switch { HardwareType.GpuNvidia => "NVIDIA", HardwareType.GpuAmd => "AMD", _ => "Intel" } });
                cards.Add(new Card("gpu", gpu?.Name ?? S(vc!, "Name") ?? "GPU", rows));
            }
        }

        {
            var mods = Q("SELECT Capacity, ConfiguredClockSpeed, Speed, Manufacturer, PartNumber FROM Win32_PhysicalMemory").ToList();
            if (mods.Count > 0)
            {
                var caps = mods.Select(m => double.TryParse(S(m, "Capacity"), out var c) ? c : 0).ToList();
                var total = caps.Sum();
                var speed = mods.Select(m => int.TryParse(S(m, "ConfiguredClockSpeed"), out var v) && v > 0 ? v : int.TryParse(S(m, "Speed"), out var w) ? w : 0).Max();
                var rows = new List<string[]>
                {
                    new[] { "config", $"{mods.Count} × {Gb(caps.Max())}" },
                    new[] { "speed", speed > 0 ? $"{speed} MT/s" : "—" },
                };
                var mfr = S(mods[0], "Manufacturer");
                if (!string.IsNullOrEmpty(mfr) && mfr != "Unknown") rows.Add(new[] { "vendor", mfr });
                var pn = S(mods[0], "PartNumber");
                if (!string.IsNullOrEmpty(pn)) rows.Add(new[] { "part", pn });
                cards.Add(new Card("ram", $"{Math.Round(total / 1073741824.0)} GB", rows));
            }
        }

        {
            var disk = Q("SELECT Model, Size, InterfaceType, Index FROM Win32_DiskDrive").OrderBy(o => S(o, "Index")).FirstOrDefault();
            if (disk != null)
            {
                var rows = new List<string[]>();
                if (double.TryParse(S(disk, "Size"), out var size)) rows.Add(new[] { "capacity", Gb(size) });
                try
                {
                    var sys = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
                    rows.Add(new[] { "freeSys", Gb(sys.AvailableFreeSpace) });
                }
                catch { /* ignore */ }
                var st = hw.Storages().FirstOrDefault();
                if (st != null)
                {
                    var life = HardwareMonitor.Sensor(st, SensorType.Level, "Percentage Used", "Remaining Life", "Life");
                    var name = st.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Level && s.Value.HasValue)?.Name ?? "";
                    if (life.HasValue)
                        rows.Add(new[] { "health", $"{(name.Contains("Used", StringComparison.OrdinalIgnoreCase) ? 100 - life.Value : life.Value):0} %" });
                    var temp = HardwareMonitor.Sensor(st, SensorType.Temperature, "Temperature", "Composite");
                    if (temp.HasValue) rows.Add(new[] { "temp", $"{temp:0} °C" });
                }
                cards.Add(new Card("disk", S(disk, "Model") ?? "Disk", rows));
            }
        }

        {
            var v = hw.BoardVoltages().ToList();
            if (v.Count > 0)
                cards.Add(new Card("psu", "rails", v.Select(x => new[] { "rail:" + x.name, $"{x.value:0.00} V" }).ToList()));
        }

        return cards;
    }
}
