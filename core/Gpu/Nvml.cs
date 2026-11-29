using System.Runtime.InteropServices;
using System.Text;

namespace ControlCenter.Core.Gpu;

/// <summary>
/// Минимальная обвязка NVIDIA Management Library (nvml.dll ставится вместе с драйвером NVIDIA).
/// Используются только официальные функции NVML: лимит мощности, смещения частот, фиксация частот,
/// температурный порог. Все изменения сбрасываются драйвером при перезагрузке.
/// </summary>
internal static class Nvml
{
    const string Dll = "nvml.dll";
    public const int Success = 0;
    public const int ErrorNotSupported = 3;
    public const int ErrorNoPermission = 4;

    public const int ClockGraphics = 0;
    public const int TempAcousticMin = 4, TempAcousticCurr = 5, TempAcousticMax = 6;

    static bool _loaded;

    static Nvml()
    {
        // nvml.dll лежит в System32 у новых драйверов и в Program Files\NVIDIA Corporation\NVSMI у старых
        NativeLibrary.SetDllImportResolver(typeof(Nvml).Assembly, (name, asm, path) =>
        {
            if (name != Dll) return IntPtr.Zero;
            foreach (var p in new[]
                     {
                         Path.Combine(Environment.SystemDirectory, "nvml.dll"),
                         Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll"),
                     })
                if (File.Exists(p) && NativeLibrary.TryLoad(p, out var h)) return h;
            return IntPtr.Zero;
        });
    }

    [DllImport(Dll)] static extern int nvmlInit_v2();
    [DllImport(Dll)] public static extern int nvmlShutdown();
    [DllImport(Dll)] public static extern int nvmlDeviceGetCount_v2(out uint count);
    [DllImport(Dll)] public static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport(Dll)] static extern int nvmlDeviceGetName(IntPtr device, byte[] name, uint length);
    [DllImport(Dll)] public static extern int nvmlSystemGetDriverVersion(byte[] version, uint length);

    [DllImport(Dll)] public static extern int nvmlDeviceGetPowerManagementLimitConstraints(IntPtr device, out uint minMw, out uint maxMw);
    [DllImport(Dll)] public static extern int nvmlDeviceGetPowerManagementDefaultLimit(IntPtr device, out uint mw);
    [DllImport(Dll)] public static extern int nvmlDeviceGetPowerManagementLimit(IntPtr device, out uint mw);
    [DllImport(Dll)] public static extern int nvmlDeviceSetPowerManagementLimit(IntPtr device, uint mw);

    [DllImport(Dll)] public static extern int nvmlDeviceGetMaxClockInfo(IntPtr device, int type, out uint mhz);
    [DllImport(Dll)] public static extern int nvmlDeviceSetGpuLockedClocks(IntPtr device, uint minMhz, uint maxMhz);
    [DllImport(Dll)] public static extern int nvmlDeviceResetGpuLockedClocks(IntPtr device);

    [DllImport(Dll)] public static extern int nvmlDeviceGetGpcClkMinMaxVfOffset(IntPtr device, out int min, out int max);
    [DllImport(Dll)] public static extern int nvmlDeviceGetGpcClkVfOffset(IntPtr device, out int offset);
    [DllImport(Dll)] public static extern int nvmlDeviceSetGpcClkVfOffset(IntPtr device, int offset);
    [DllImport(Dll)] public static extern int nvmlDeviceGetMemClkMinMaxVfOffset(IntPtr device, out int min, out int max);
    [DllImport(Dll)] public static extern int nvmlDeviceSetMemClkVfOffset(IntPtr device, int offset);

    [DllImport(Dll)] public static extern int nvmlDeviceGetTemperatureThreshold(IntPtr device, int type, out uint temp);
    [DllImport(Dll)] public static extern int nvmlDeviceSetTemperatureThreshold(IntPtr device, int type, ref int temp);

    public static bool Init()
    {
        if (_loaded) return true;
        try { _loaded = nvmlInit_v2() == Success; }
        catch (DllNotFoundException) { _loaded = false; }
        catch (EntryPointNotFoundException) { _loaded = false; }
        return _loaded;
    }

    public static string Name(IntPtr dev)
    {
        var buf = new byte[96];
        return nvmlDeviceGetName(dev, buf, (uint)buf.Length) == Success ? Str(buf) : "NVIDIA GPU";
    }

    public static string? DriverVersion()
    {
        var buf = new byte[80];
        try { return nvmlSystemGetDriverVersion(buf, (uint)buf.Length) == Success ? Str(buf) : null; }
        catch { return null; }
    }

    static string Str(byte[] b) => Encoding.ASCII.GetString(b, 0, Math.Max(0, Array.IndexOf(b, (byte)0) is var i && i >= 0 ? i : b.Length));

    /// <summary>Вызов, который не роняет программу, если функции нет в старом драйвере.</summary>
    public static int Try(Func<int> f)
    {
        try { return f(); }
        catch (EntryPointNotFoundException) { return ErrorNotSupported; }
        catch (DllNotFoundException) { return ErrorNotSupported; }
    }
}
