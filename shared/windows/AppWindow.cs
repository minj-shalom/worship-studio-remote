using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WorshipStudio.Remote;

/// <summary>테두리 없는 창에 화면(HTML)을 띄우고, 화면과 메시지를 주고받음</summary>
internal abstract class AppWindow : Form
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly WebView2 web = new() { Dock = DockStyle.Fill };
    private readonly Updater updater = new();
    private readonly System.Windows.Forms.Timer updateTimer = new() { Interval = 6 * 60 * 60 * 1000 };
    private bool initialized, ready;

    protected AppWindow(string title)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.None;
        using (var icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")!)
            Icon = new Icon(icon);
        Controls.Add(web);
        // 창을 띄우지 않고 시작해도 다른 스레드에서 Invoke 할 수 있도록 핸들을 만들어 둠
        _ = Handle;
        var area = Screen.FromHandle(Handle).WorkingArea;
        ClientSize = new Size(380 * DeviceDpi / 96, Math.Min(680 * DeviceDpi / 96, area.Height));
        // 핸들을 만든 뒤라 StartPosition 은 기본 크기 기준으로 적용됨 - 크기를 정한 다음 직접 가운데에 둠
        CenterToScreen();
        updater.Changed += () => OnUi(PushUpdate);
        updateTimer.Tick += async (_, _) => await updater.CheckAsync();
        updateTimer.Start();
        _ = updater.CheckAsync();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.Style |= 0x20000; // WS_MINIMIZEBOX: 작업 표시줄에서 최소화
            return p;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var round = 2;
        _ = DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int)); // Windows 11 둥근 모서리
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (initialized) return;
        initialized = true;
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WorshipStudioRemote", Text));
            await web.EnsureCoreWebView2Async(environment);
        }
        catch (Exception error)
        {
            MessageBox.Show($"화면을 열 수 없습니다. Microsoft Edge WebView2 런타임을 설치해 주세요.\n\n{error.Message}", Text);
            Application.Exit();
            return;
        }
        var settings = web.CoreWebView2.Settings;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsNonClientRegionSupportEnabled = true;
        web.CoreWebView2.WebMessageReceived += (_, args) =>
        {
            using var message = JsonDocument.Parse(args.WebMessageAsJson);
            var root = message.RootElement;
            var command = root.GetProperty("cmd").GetString()!;
            if (command == "ready") { ready = true; Push(); }
            else if (command == "minimize") Minimize();
            else if (command == "close") Close();
            else if (command == "update") _ = InstallUpdateAsync();
            else OnCommand(command, root);
        };
        web.NavigateToString(Resource("index.html").Replace("/*css*/", Resource("app.css")).Replace("/*js*/", Resource("app.js")));
    }

    private static string Resource(string name)
    {
        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    protected virtual void Minimize() => WindowState = FormWindowState.Minimized;

    /// <summary>화면에서 온 명령</summary>
    protected abstract void OnCommand(string command, JsonElement data);
    /// <summary>지금 상태 (type = "state")</summary>
    protected abstract object Snapshot();

    /// <summary>지금 업데이트를 설치하면 안 되는 이유 (설치해도 되면 null)</summary>
    protected abstract string? UpdateBlocked { get; }
    /// <summary>업데이트 설치를 위해 끝나기 직전</summary>
    protected virtual void BeforeRestart() { }

    private async Task InstallUpdateAsync()
    {
        if (UpdateBlocked is not null) return;
        try { await updater.InstallAsync(() => UpdateBlocked is null, BeforeRestart); }
        catch (Exception error) { Toast("업데이트하지 못했습니다. 인터넷 연결을 확인해 주세요"); System.Diagnostics.Debug.WriteLine(error); }
    }

    private void PushUpdate() =>
        Post(new { type = "update", current = updater.Current, available = updater.Available, percent = updater.Percent, blocked = UpdateBlocked });

    protected void Push()
    {
        Post(Snapshot());
        PushUpdate();
    }
    protected void Toast(string text) => Post(new { type = "toast", text });

    private void Post(object message)
    {
        if (ready && !IsDisposed) web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message, Json));
    }

    /// <summary>다른 스레드에서 화면 스레드로 넘김</summary>
    protected void OnUi(Action action)
    {
        if (!IsDisposed && IsHandleCreated) BeginInvoke(action);
    }
}
