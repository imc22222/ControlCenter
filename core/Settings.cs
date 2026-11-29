using System.Text.Json;
using System.Text.Json.Nodes;

namespace ControlCenter.Core;

/// <summary>Сохранённые настройки. Хранятся в %ProgramData%\ControlCenter\settings.json.</summary>
public sealed class Settings
{
    public static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ControlCenter");
    static readonly string FilePath = Path.Combine(Dir, "settings.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    // Настройки интерфейса (тема, единицы, язык, интервал опроса) хранит ядро, чтобы был один источник
    public JsonObject Ui { get; set; } = new();

    public Dictionary<string, FanSetting> Fans { get; set; } = new();
    public bool FanStop { get; set; } = true;
    public bool GpuZero { get; set; } = true;

    public RgbSetting Rgb { get; set; } = new();
    public GpuSetting Gpu { get; set; } = new();
    public AppSetting App { get; set; } = new();
    public ComponentsSetting Components { get; set; } = new();
    public string? LastUpdateCheck { get; set; }

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings();
        }
        catch (Exception e) { Log.Write("settings load: " + e.Message); }
        return new Settings();
    }

    readonly object _lock = new();
    public void Save()
    {
        lock (_lock)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
                File.Move(tmp, FilePath, true);
            }
            catch (Exception e) { Log.Write("settings save: " + e.Message); }
        }
    }

    public static JsonSerializerOptions JsonOptions => Json;
}

public sealed class FanSetting
{
    /// <summary>auto = управление BIOS/драйвером; quiet/standard/perf/full = пресет; custom = своя кривая.</summary>
    public string Mode { get; set; } = "auto";
    public int[][] Points { get; set; } = FanCurves.Standard();
}

public sealed class RgbSetting
{
    public string Effect { get; set; } = "static";
    public string Color { get; set; } = "#2F7BFF";
    public int Bright { get; set; } = 80;
    public int Speed { get; set; } = 50;
    /// <summary>Отключённые зоны (ключ устройства OpenRGB). Если ключа нет — зона включена.</summary>
    public Dictionary<string, bool> ZonesOn { get; set; } = new();
    /// <summary>Управлять подсветкой вообще. Пока пользователь не тронул раздел — не вмешиваемся.</summary>
    public bool Enabled { get; set; } = false;
}

public sealed class GpuSetting
{
    public bool UvOn { get; set; } = false;
    /// <summary>Сдвиг кривой V/F вверх, МГц (андервольт = сдвиг + потолок частоты).</summary>
    public int UvOffset { get; set; } = 150;
    /// <summary>Потолок частоты ядра, МГц. 0 = берётся из драйвера.</summary>
    public int UvCap { get; set; } = 0;
    public int Core { get; set; } = 0;
    public int Mem { get; set; } = 0;
    public int Pl { get; set; } = 100;
    public int Tl { get; set; } = 0;
    public bool Boot { get; set; } = false;
    /// <summary>Есть ли сохранённые (применённые) настройки, которые надо восстанавливать при запуске.</summary>
    public bool Applied { get; set; } = false;
}

public sealed class ComponentsSetting
{
    public string? OpenRgbPath { get; set; }
    public string? OpenRgbVersion { get; set; }
    /// <summary>OpenRGB установлен программой — она сама запускает и останавливает его.</summary>
    public bool OpenRgbManaged { get; set; }
}

public sealed class AppSetting
{
    public bool Autostart { get; set; } = false;
    public bool Tray { get; set; } = true;
    public bool Notify { get; set; } = true;
}

public static class Log
{
    static readonly object L = new();
    public static void Write(string msg)
    {
        lock (L)
        {
            try
            {
                Directory.CreateDirectory(Settings.Dir);
                var p = Path.Combine(Settings.Dir, "core.log");
                if (File.Exists(p) && new FileInfo(p).Length > 1_000_000) File.Delete(p);
                File.AppendAllText(p, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
            }
            catch { /* журнал не должен ронять приложение */ }
        }
    }
}
