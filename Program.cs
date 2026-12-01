using System.Text.Json;
using LibreHardwareMonitor.Hardware;
using Microsoft.AspNetCore.SignalR;
using WebPush;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSignalR();
builder.Services.AddSingleton<Store>();
builder.Services.AddSingleton<Sensors>();
builder.Services.AddHostedService<Worker>();
builder.WebHost.UseUrls("http://0.0.0.0:5080");

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapHub<MetricsHub>("/hub");

app.MapGet("/api/vapid", (Store s) => Results.Text(s.Data.VapidPublic));
app.MapPost("/api/subscribe", (PushSub sub, Store s) => { s.AddSub(sub); return Results.Ok(); });
app.MapGet("/api/limits", (Store s) => s.Data.Limits);
app.MapPut("/api/limits", (Limits l, Store s) => { s.SetLimits(l); return Results.Ok(); });
app.MapPost("/api/test", async (Store s) => { await Push.SendAll(s, "Teste", "Notificação funcionando ✔"); return Results.Ok(); });

app.Run();

// ---------- modelos ----------
record Snapshot(double CpuLoad, double CpuTemp, double GpuLoad, double GpuTemp,
                double VramUsedMb, double VramTotalMb, double GpuPower);
record Limits(double CpuLoad = 95, double CpuTemp = 90, double GpuTemp = 85,
              double VramPct = 90, int Seconds = 10);
record Keys(string P256dh, string Auth);
record PushSub(string Endpoint, Keys Keys);
class Data
{
    public string VapidPublic { get; set; } = "";
    public string VapidPrivate { get; set; } = "";
    public Limits Limits { get; set; } = new();
    public List<PushSub> Subs { get; set; } = new();
}

class MetricsHub : Hub { }

// ---------- persistência (data.json ao lado do exe) ----------
class Store
{
    static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "data.json");
    readonly object _lock = new();
    public Data Data { get; private set; }

    public Store()
    {
        if (File.Exists(FilePath))
            Data = JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath)) ?? new Data();
        else
            Data = new Data();

        if (string.IsNullOrEmpty(Data.VapidPublic))
        {
            var keys = VapidHelper.GenerateVapidKeys();
            Data.VapidPublic = keys.PublicKey;
            Data.VapidPrivate = keys.PrivateKey;
            Save();
        }
    }
    void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(Data));
    public void AddSub(PushSub s) { lock (_lock) { Data.Subs.RemoveAll(x => x.Endpoint == s.Endpoint); Data.Subs.Add(s); Save(); } }
    public void RemoveSub(string endpoint) { lock (_lock) { Data.Subs.RemoveAll(x => x.Endpoint == endpoint); Save(); } }
    public void SetLimits(Limits l) { lock (_lock) { Data.Limits = l; Save(); } }
}

// ---------- push ----------
static class Push
{
    static readonly WebPushClient Client = new();
    public static async Task SendAll(Store store, string title, string body)
    {
        var vapid = new VapidDetails("mailto:voce@example.com", store.Data.VapidPublic, store.Data.VapidPrivate);
        var payload = JsonSerializer.Serialize(new { title, body });
        foreach (var s in store.Data.Subs.ToList())
        {
            try
            {
                await Client.SendNotificationAsync(
                    new WebPush.PushSubscription(s.Endpoint, s.Keys.P256dh, s.Keys.Auth), payload, vapid);
            }
            catch (WebPushException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Gone
                                           || ex.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                store.RemoveSub(s.Endpoint);
            }
            catch { /* ignora falhas pontuais */ }
        }
    }
}

// ---------- sensores ----------
class Sensors : IDisposable
{
    readonly Computer _pc = new() { IsCpuEnabled = true, IsGpuEnabled = true };
    public Sensors() => _pc.Open();
    public void Dispose() => _pc.Close();

    class Updater : IVisitor
    {
        public void VisitComputer(IComputer c) => c.Traverse(this);
        public void VisitHardware(IHardware h) { h.Update(); foreach (var s in h.SubHardware) s.Accept(this); }
        public void VisitSensor(ISensor s) { }
        public void VisitParameter(IParameter p) { }
    }

    static double Val(IHardware h, SensorType t, params string[] names)
    {
        foreach (var n in names)
        {
            var s = h.Sensors.FirstOrDefault(x => x.SensorType == t && x.Name.Contains(n, StringComparison.OrdinalIgnoreCase));
            if (s?.Value is float v) return v;
        }
        var any = h.Sensors.FirstOrDefault(x => x.SensorType == t && x.Value.HasValue);
        return any?.Value ?? 0;
    }

    public Snapshot Read()
    {
        _pc.Accept(new Updater());
        var cpu = _pc.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        var gpus = _pc.Hardware.Where(h => h.HardwareType is HardwareType.GpuAmd or HardwareType.GpuNvidia or HardwareType.GpuIntel);
        // escolhe a GPU dedicada (a com mais VRAM)
        var gpu = gpus.OrderByDescending(g => Val(g, SensorType.SmallData, "Memory Total")).FirstOrDefault();

        return new Snapshot(
            cpu is null ? 0 : Val(cpu, SensorType.Load, "CPU Total"),
            cpu is null ? 0 : Val(cpu, SensorType.Temperature, "Tctl", "Tdie", "Package", "Core"),
            gpu is null ? 0 : Val(gpu, SensorType.Load, "GPU Core"),
            gpu is null ? 0 : Val(gpu, SensorType.Temperature, "GPU Core", "Hot Spot"),
            gpu is null ? 0 : Val(gpu, SensorType.SmallData, "Memory Used"),
            gpu is null ? 0 : Val(gpu, SensorType.SmallData, "Memory Total"),
            gpu is null ? 0 : Val(gpu, SensorType.Power, "Package", "GPU"));
    }
}

// ---------- loop: lê, transmite, avalia limites ----------
class Worker(Sensors sensors, IHubContext<MetricsHub> hub, Store store) : BackgroundService
{
    readonly Dictionary<string, DateTime> _since = new(), _last = new();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var s = sensors.Read();
            await hub.Clients.All.SendAsync("m", s, ct);

            var l = store.Data.Limits;
            var vramPct = s.VramTotalMb > 0 ? s.VramUsedMb / s.VramTotalMb * 100 : 0;
            var checks = new (string Key, bool Bad, string Msg)[]
            {
                ("cpuLoad", s.CpuLoad > l.CpuLoad, $"CPU em {s.CpuLoad:0}% de uso"),
                ("cpuTemp", s.CpuTemp > l.CpuTemp, $"CPU a {s.CpuTemp:0} °C"),
                ("gpuTemp", s.GpuTemp > l.GpuTemp, $"GPU a {s.GpuTemp:0} °C"),
                ("vram",    vramPct   > l.VramPct, $"VRAM em {vramPct:0}%"),
            };
            var now = DateTime.UtcNow;
            foreach (var (key, bad, msg) in checks)
            {
                if (!bad) { _since.Remove(key); continue; }
                _since.TryAdd(key, now);
                var longEnough = (now - _since[key]).TotalSeconds >= l.Seconds;
                var cooled = !_last.TryGetValue(key, out var t) || (now - t).TotalMinutes >= 5;
                if (longEnough && cooled)
                {
                    _last[key] = now;
                    _ = Push.SendAll(store, "⚠ Alerta do PC", msg);
                }
            }
            await Task.Delay(1000, ct);
        }
    }
}
