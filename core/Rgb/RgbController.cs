using OpenRGB.NET;

namespace ControlCenter.Core.Rgb;

/// <summary>
/// Подсветка через SDK-сервер OpenRGB (порт 6742). OpenRGB поддерживает материнские платы Gigabyte RGB Fusion,
/// ASUS Aura, MSI Mystic Light, ASRock, память, видеокарты, кулеры и ленты ARGB — то есть работает «универсально».
/// Эффекты считает само приложение и отправляет цвета светодиодов ~30 раз в секунду.
/// </summary>
public sealed class RgbController : IDisposable
{
    readonly Settings _settings;
    OpenRgbClient? _client;
    Device[] _devices = Array.Empty<Device>();
    readonly object _lock = new();
    Thread? _thread;
    volatile bool _stop;
    volatile bool _dirty = true;
    DateTime _nextConnect = DateTime.MinValue;
    public string Status { get; private set; } = "disconnected";

    public RgbController(Settings settings) { _settings = settings; }

    public void Start()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "rgb" };
        _thread.Start();
    }

    public void Changed() => _dirty = true;

    public void Reconnect()
    {
        lock (_lock)
        {
            try { _client?.Dispose(); } catch { /* ignore */ }
            _client = null;
            _nextConnect = DateTime.MinValue;
        }
    }

    public static string Key(Device d) => $"{d.Name}|{d.Location}";

    public object State()
    {
        lock (_lock)
        {
            return new
            {
                status = Status,
                devices = _devices.Select(d => new
                {
                    key = Key(d),
                    name = d.Name,
                    vendor = d.Vendor,
                    type = d.Type.ToString(),
                    leds = d.Leds.Length,
                    zones = d.Zones.Length,
                }).ToArray()
            };
        }
    }

    bool EnsureConnected()
    {
        if (_client is { Connected: true }) return true;
        if (DateTime.UtcNow < _nextConnect) return false;
        _nextConnect = DateTime.UtcNow.AddSeconds(5);
        try
        {
            _client?.Dispose();
            _client = new OpenRgbClient("127.0.0.1", 6742, "Control Center", true, 1000);
            _devices = _client.GetAllControllerData();
            foreach (var d in _devices)
                try { _client.SetCustomMode(d.Index); } catch { /* у некоторых устройств нет direct-режима */ }
            Status = "connected";
            _dirty = true;
            Log.Write($"openrgb connected, devices={_devices.Length}");
            return true;
        }
        catch
        {
            _client = null;
            _devices = Array.Empty<Device>();
            Status = "disconnected";
            return false;
        }
    }

    void Loop()
    {
        double t = 0;
        var last = DateTime.UtcNow;
        while (!_stop)
        {
            var r = _settings.Rgb;
            var animated = r.Effect is "breath" or "wave" or "rainbow";
            try
            {
                lock (_lock)
                {
                    if (!EnsureConnected()) { Thread.Sleep(500); continue; }
                    var now = DateTime.UtcNow;
                    t += (now - last).TotalSeconds * (0.3 + r.Speed / 50.0) * 1.15;
                    last = now;
                    if (r.Enabled && (animated || _dirty))
                    {
                        _dirty = false;
                        for (var zi = 0; zi < _devices.Length; zi++)
                        {
                            var d = _devices[zi];
                            var on = !r.ZonesOn.TryGetValue(Key(d), out var z) || z;
                            var colors = new Color[d.Leds.Length];
                            for (var i = 0; i < colors.Length; i++) colors[i] = on ? Compute(r, t, i, zi) : new Color(0, 0, 0);
                            _client!.UpdateLeds(d.Index, colors);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Log.Write("rgb: " + e.Message);
                lock (_lock) { _client = null; Status = "disconnected"; }
            }
            Thread.Sleep(animated && r.Enabled ? 33 : 200);
        }
    }

    /// <summary>Те же формулы эффектов, что и в предпросмотре интерфейса.</summary>
    static Color Compute(RgbSetting r, double t, int i, int zi)
    {
        if (r.Effect == "off") return new Color(0, 0, 0);
        var (cr, cg, cb) = Hex(r.Color);
        var o = r.Bright / 100.0;
        if (r.Effect == "breath") o *= .2 + .8 * (.5 + .5 * Math.Sin(t * 2));
        if (r.Effect == "wave") o *= .15 + .85 * (.5 + .5 * Math.Sin(t * 3 - i * .55 - zi * .8));
        if (r.Effect == "rainbow") (cr, cg, cb) = Hsl((i * 22 + zi * 40 + t * 60) % 360, .85, .55);
        o = Math.Clamp(o, 0, 1);
        return new Color((byte)(cr * o), (byte)(cg * o), (byte)(cb * o));
    }

    static (double, double, double) Hex(string h)
    {
        try
        {
            var n = Convert.ToInt32(h.TrimStart('#'), 16);
            return ((n >> 16) & 255, (n >> 8) & 255, n & 255);
        }
        catch { return (47, 123, 255); }
    }

    static (double, double, double) Hsl(double h, double s, double l)
    {
        var c = (1 - Math.Abs(2 * l - 1)) * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = l - c / 2;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x)
        };
        return ((r + m) * 255, (g + m) * 255, (b + m) * 255);
    }

    public void Dispose()
    {
        _stop = true;
        _thread?.Join(1000);
        try { _client?.Dispose(); } catch { /* ignore */ }
    }
}
