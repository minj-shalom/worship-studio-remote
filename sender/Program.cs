using System.Net;
using System.Text.Json;
using Velopack;

namespace WorshipStudio.Remote;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // 설치 · 업데이트 · 삭제 때 실행되는 작업을 가장 먼저 처리
        VelopackApp.Build().Run();

        using var mutex = new Mutex(true, "WorshipStudioRemoteSender", out var first);
        if (!first)
        {
            MessageBox.Show("이미 실행 중입니다.", "워십 리모컨 (인도자용)");
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new SenderWindow());
    }
}

internal sealed class SenderWindow : AppWindow
{
    private readonly SettingsFile<SenderSettings> file = new("sender.json");
    private readonly SenderController controller = new(new LanClient());
    private readonly KeyboardHook hook = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 3000 };
    private SenderSettings settings;
    private bool checking;

    public SenderWindow() : base("Worship Studio Remote Sender")
    {
        settings = file.Load();
        controller.Changed += () => OnUi(Push);
        // 키 감지는 바로 돌려줘야 하므로 전송은 뒤로 미룸
        hook.Pressed += direction => OnUi(() => _ = controller.PressAsync(direction));
        timer.Tick += async (_, _) =>
        {
            if (checking) return;
            checking = true;
            try { await controller.CheckAsync(); }
            finally { checking = false; }
        };
        timer.Start();
        _ = controller.ScanAsync(settings);
    }

    protected override object Snapshot()
    {
        var s = controller.State;
        return new { type = "state", s.Searching, s.On, s.LedFound, s.PcFound, s.SlideShow, s.Mismatch, logs = controller.Logs, settings, theme = settings.Theme };
    }

    protected override string? UpdateBlocked => controller.State.On ? "스위치를 끄면 설치할 수 있어요" : null;

    protected override void OnCommand(string command, JsonElement data)
    {
        switch (command)
        {
            case "toggle": controller.Toggle(); break;
            case "scan": _ = controller.ScanAsync(); break;
            case "send":
                _ = controller.SendAsync(data.GetProperty("direction").GetString() == "next" ? Direction.Next : Direction.Previous);
                break;
            case "theme":
                settings = settings with { Theme = data.GetProperty("theme").GetString() ?? "" };
                file.Save(settings);
                break;
            case "save":
                var port = data.GetProperty("ledPort").GetInt32();
                if (port is <= 0 or > 65535) return;
                settings = settings with { LedIp = Ip(data, "ledIp"), PcIp = Ip(data, "pcIp"), LedPort = port };
                file.Save(settings);
                _ = controller.ScanAsync(settings);
                Toast("저장했습니다");
                break;
        }
    }

    private static string Ip(JsonElement data, string name) =>
        IPAddress.TryParse(data.GetProperty(name).GetString(), out var address) ? address.ToString() : "";

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            hook.Dispose();
            controller.Dispose();
        }
        base.Dispose(disposing);
    }
}
