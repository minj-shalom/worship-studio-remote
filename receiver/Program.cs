using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Win32;
using Velopack;

namespace WorshipStudio.Remote;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // 설치 · 업데이트 · 삭제 때 실행되는 작업을 가장 먼저 처리
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => ReceiverWindow.RemoveAutoStart())
            .Run();

        using var mutex = new Mutex(true, "WorshipStudioRemoteReceiver", out var first);
        if (!first)
        {
            MessageBox.Show("이미 실행 중입니다. 작업 표시줄 오른쪽의 아이콘을 확인해 주세요.", "워십 리모컨 (프롬프트용)");
            return;
        }
        ApplicationConfiguration.Initialize();
        var window = new ReceiverWindow();
        // Windows 시작과 함께 실행되면 트레이에만 표시
        if (!args.Contains("--tray")) window.Show();
        Application.Run();
    }
}

internal sealed record ReceiverSettings
{
    public bool AutoStart { get; init; } = true;
    public string Theme { get; init; } = "";
}

internal sealed record ReceivedLog(string Time, Direction Direction, bool Ok);

internal sealed class ReceiverWindow : AppWindow
{
    private readonly SettingsFile<ReceiverSettings> file = new("receiver.json");
    private readonly ReceiverServer server;
    private readonly PowerPointSlideShow slideShow;
    private readonly NotifyIcon tray = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1500 };
    private readonly List<ReceivedLog> logs = [];
    private ReceiverSettings settings;
    private bool listening, running, quitting;

    public ReceiverWindow() : base("Worship Studio Remote Receiver")
    {
        settings = file.Load();
        ApplyAutoStart();

        slideShow = new PowerPointSlideShow(this);
        server = new ReceiverServer(slideShow);
        server.Received += (direction, ok) => OnUi(() =>
        {
            logs.Insert(0, new(DateTime.Now.ToString("HH:mm:ss"), direction, ok));
            if (logs.Count > 50) logs.RemoveAt(logs.Count - 1);
            Update(force: true);
        });
        try
        {
            server.Start();
            listening = true;
        }
        catch (SocketException) { listening = false; }

        var menu = new ContextMenuStrip();
        menu.Items.Add("창 열기", null, (_, _) => Open());
        menu.Items.Add("종료", null, (_, _) => Quit());
        tray.Icon = new Icon(Icon!, SystemInformation.SmallIconSize);
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => Open();
        tray.Visible = true;

        timer.Tick += (_, _) => Update();
        timer.Start();
        Update(force: true);
    }

    private void Update(bool force = false)
    {
        var now = slideShow.IsRunning();
        var changed = now != running;
        running = now;
        tray.Text = !listening ? "워십 리모컨: 받을 수 없음" : running ? "워십 리모컨: 받는 중" : "워십 리모컨: 슬라이드 쇼 꺼짐";
        if (changed || force) Push();
    }

    private static string LocalIp() => LanClient.LocalNetworks().Select(n => n.Address.ToString()).FirstOrDefault() ?? "";

    protected override object Snapshot() =>
        new { type = "state", listening, slideShow = running, ip = LocalIp(), logs, settings.AutoStart, theme = settings.Theme };

    protected override void OnCommand(string command, JsonElement data)
    {
        switch (command)
        {
            case "copy":
                var ip = LocalIp();
                if (ip.Length == 0) return;
                Clipboard.SetText(ip);
                Toast("복사했습니다");
                break;
            case "theme":
                settings = settings with { Theme = data.GetProperty("theme").GetString() ?? "" };
                file.Save(settings);
                break;
            case "save":
                settings = settings with { AutoStart = data.GetProperty("autoStart").GetBoolean() };
                file.Save(settings);
                ApplyAutoStart();
                Push();
                break;
        }
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "WorshipStudioRemoteReceiver";

    private void ApplyAutoStart()
    {
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        if (settings.AutoStart) run.SetValue(RunName, $"\"{Application.ExecutablePath}\" --tray");
        else run.DeleteValue(RunName, false);
    }

    public static void RemoveAutoStart()
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        run?.DeleteValue(RunName, false);
    }

    protected override string? UpdateBlocked => running ? "슬라이드 쇼를 끝내면 설치할 수 있어요" : null;

    protected override void BeforeRestart()
    {
        quitting = true;
        tray.Dispose();
        server.Dispose();
    }

    private void Open()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void Minimize() => Hide();

    /// <summary>창을 닫아도 트레이에 남아 계속 받음</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!quitting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    private void Quit()
    {
        quitting = true;
        timer.Dispose();
        tray.Dispose();
        server.Dispose();
        Application.Exit();
    }
}
