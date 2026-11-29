using System.Management;

namespace ControlCenter.Core.Updates;

/// <summary>
/// Обновления драйверов через официальный агент Центра обновления Windows (WUA COM API).
/// Драйверы, которые Microsoft и производители публикуют для этого ПК, ищутся, скачиваются и ставятся
/// так же, как это делает сама Windows. Прошивка BIOS из программы намеренно НЕ выполняется:
/// это единственная операция, способная сделать плату неработоспособной; для неё даётся ссылка.
/// </summary>
public sealed class UpdateService
{
    readonly Settings _settings;
    readonly Action<string, object> _emit;
    readonly object _lock = new();
    readonly List<UpdItem> _items = new();
    readonly Dictionary<string, dynamic> _wu = new();
    public bool Checking { get; private set; }
    public bool Installing { get; private set; }

    public UpdateService(Settings settings, Action<string, object> emit)
    {
        _settings = settings; _emit = emit;
    }

    public object State()
    {
        lock (_lock)
            return new { checking = Checking, installing = Installing, lastCheck = _settings.LastUpdateCheck, items = _items.ToArray() };
    }

    void Push() => _emit("updates", State());

    /// <summary>Список установленного (BIOS и ключевые драйверы) — без обращения к сети.</summary>
    public void LoadInstalled()
    {
        var list = new List<UpdItem>();
        try
        {
            using var bios = new ManagementObjectSearcher("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS");
            foreach (ManagementObject o in bios.Get())
            {
                var date = ManagementDateTimeConverter.ToDateTime(o["ReleaseDate"]?.ToString() ?? "");
                list.Add(new UpdItem
                {
                    Id = "bios", Name = "BIOS", Cat = "firmware", Cur = o["SMBIOSBIOSVersion"]?.ToString() ?? "—",
                    Size = date.Year > 1990 ? date.ToString("dd.MM.yyyy") : null, State = "bios",
                    Vendor = o["Manufacturer"]?.ToString()
                });
            }
        }
        catch (Exception e) { Log.Write("bios: " + e.Message); }

        try
        {
            using var drv = new ManagementObjectSearcher(
                "SELECT DeviceName, DriverVersion, DeviceClass, DriverProviderName FROM Win32_PnPSignedDriver WHERE DeviceClass='DISPLAY' OR DeviceClass='NET' OR DeviceClass='MEDIA' OR DeviceClass='BLUETOOTH'");
            var seen = new HashSet<string>();
            foreach (ManagementObject o in drv.Get())
            {
                var name = o["DeviceName"]?.ToString();
                var cls = o["DeviceClass"]?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(name) || !seen.Add(name)) continue;
                // Пропускаем виртуальные адаптеры
                if (cls == "NET" && (name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) || name.Contains("WAN Miniport", StringComparison.OrdinalIgnoreCase)
                                     || name.Contains("Kernel Debug", StringComparison.OrdinalIgnoreCase) || name.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
                                     || name.Contains("Teredo", StringComparison.OrdinalIgnoreCase) || name.Contains("6to4", StringComparison.OrdinalIgnoreCase))) continue;
                if (cls == "MEDIA" && !name.Contains("Audio", StringComparison.OrdinalIgnoreCase) && !name.Contains("Realtek", StringComparison.OrdinalIgnoreCase)) continue;
                if (cls == "DISPLAY" && name.Contains("Basic", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new UpdItem
                {
                    Id = "drv:" + name, Name = name, Cat = cls.ToLowerInvariant(), Cur = o["DriverVersion"]?.ToString() ?? "—", State = "ok",
                    Vendor = o["DriverProviderName"]?.ToString()
                });
            }
        }
        catch (Exception e) { Log.Write("drivers: " + e.Message); }

        lock (_lock)
        {
            _items.RemoveAll(i => i.State is "ok" or "bios");
            _items.InsertRange(0, list.Take(12));
        }
        Push();
    }

    public void Check(Action<int>? done = null)
    {
        lock (_lock) { if (Checking || Installing) return; Checking = true; }
        Push();
        var th = new Thread(() =>
        {
            var found = 0;
            try
            {
                var t = Type.GetTypeFromProgID("Microsoft.Update.Session") ?? throw new InvalidOperationException("WUA недоступен");
                dynamic session = Activator.CreateInstance(t)!;
                session.ClientApplicationID = "Control Center";
                dynamic searcher = session.CreateUpdateSearcher();
                searcher.Online = true;
                dynamic result = searcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0");
                var fresh = new List<UpdItem>();
                var map = new Dictionary<string, dynamic>();
                for (var i = 0; i < (int)result.Updates.Count; i++)
                {
                    dynamic u = result.Updates.Item(i);
                    string id = u.Identity.UpdateID;
                    string cls = SafeStr(() => (string)u.DriverClass) ?? "";
                    string model = SafeStr(() => (string)u.DriverModel) ?? (string)u.Title;
                    DateTime? verDate = null;
                    try { verDate = (DateTime)u.DriverVerDate; } catch { /* ignore */ }
                    long size = 0;
                    try { size = (long)(decimal)u.MaxDownloadSize; } catch { /* ignore */ }
                    var firmware = cls.Equals("Firmware", StringComparison.OrdinalIgnoreCase);
                    string? cur;
                    lock (_lock) cur = _items.FirstOrDefault(x => x.State == "ok" && x.Name == model)?.Cur;
                    fresh.Add(new UpdItem
                    {
                        Id = "wu:" + id, Name = model, Cat = cls.ToLowerInvariant(), Cur = cur ?? "—",
                        Next = verDate?.ToString("yyyy.MM.dd") ?? "новая версия",
                        Size = size > 0 ? $"{Math.Max(1, size / 1048576)} МБ" : null,
                        // Прошивки через нашу программу не ставим — только через Центр обновления Windows
                        State = firmware ? "firmware" : "avail",
                        Title = (string)u.Title,
                    });
                    if (!firmware) map[id] = u;
                }
                lock (_lock)
                {
                    _items.RemoveAll(x => x.Id.StartsWith("wu:") && x.State is "avail" or "firmware" or "failed");
                    _items.AddRange(fresh);
                    _wu.Clear();
                    foreach (var kv in map) _wu[kv.Key] = kv.Value;
                }
                found = fresh.Count(f => f.State == "avail");
                _settings.LastUpdateCheck = DateTime.Now.ToString("o");
                _settings.Save();
            }
            catch (Exception e)
            {
                Log.Write("wu check: " + e.Message);
                _emit("toast", new { key = "updCheckFailed" });
            }
            finally
            {
                lock (_lock) Checking = false;
                Push();
                done?.Invoke(found);
            }
        }) { IsBackground = true };
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
    }

    public void Install(string[] ids)
    {
        List<UpdItem> todo;
        lock (_lock)
        {
            if (Checking || Installing) return;
            todo = _items.Where(i => ids.Contains(i.Id) && i.State == "avail" && _wu.ContainsKey(i.Id[3..])).ToList();
            if (todo.Count == 0) return;
            Installing = true;
            foreach (var i in todo) { i.State = "run"; i.Pct = 0; }
        }
        Push();
        var th = new Thread(() =>
        {
            var reboot = false;
            try
            {
                var t = Type.GetTypeFromProgID("Microsoft.Update.Session")!;
                dynamic session = Activator.CreateInstance(t)!;
                session.ClientApplicationID = "Control Center";
                foreach (var item in todo)
                {
                    try
                    {
                        dynamic u = _wu[item.Id[3..]];
                        if (!(bool)u.EulaAccepted) u.AcceptEula();
                        dynamic coll = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl")!)!;
                        coll.Add(u);
                        SetPct(item, 10);
                        dynamic dl = session.CreateUpdateDownloader();
                        dl.Updates = coll;
                        dynamic dr = dl.Download();
                        if ((int)dr.ResultCode is not (2 or 3)) throw new Exception("download result " + (int)dr.ResultCode);
                        SetPct(item, 55);
                        dynamic inst = session.CreateUpdateInstaller();
                        inst.Updates = coll;
                        dynamic ir = inst.Install();
                        if ((int)ir.ResultCode is not (2 or 3)) throw new Exception("install result " + (int)ir.ResultCode);
                        if ((bool)ir.RebootRequired) reboot = true;
                        lock (_lock) { item.State = "done"; item.Pct = 100; item.Cur = item.Next ?? item.Cur; }
                        _emit("toast", new { key = "updInstalled", name = item.Name });
                    }
                    catch (Exception e)
                    {
                        Log.Write($"wu install {item.Name}: {e.Message}");
                        lock (_lock) { item.State = "failed"; item.Pct = 0; }
                        _emit("toast", new { key = "updFailed", name = item.Name });
                    }
                    Push();
                }
            }
            finally
            {
                lock (_lock) Installing = false;
                Push();
                if (reboot) _emit("toast", new { key = "updReboot" });
            }
        }) { IsBackground = true };
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
    }

    void SetPct(UpdItem i, double p)
    {
        lock (_lock) i.Pct = p;
        Push();
    }

    static string? SafeStr(Func<string> f)
    {
        try { var s = f(); return string.IsNullOrWhiteSpace(s) ? null : s; } catch { return null; }
    }
}

public sealed class UpdItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Title { get; set; }
    public string Cat { get; set; } = "";
    public string? Vendor { get; set; }
    public string Cur { get; set; } = "—";
    public string? Next { get; set; }
    public string? Size { get; set; }
    /// <summary>ok | bios | avail | run | done | failed | firmware</summary>
    public string State { get; set; } = "ok";
    public double Pct { get; set; }
}
