using Velopack;
using Velopack.Sources;

namespace WorshipStudio.Remote;

/// <summary>GitHub Releases 에서 새 버전을 확인하고 설치. 설치 파일로 설치한 경우에만 동작</summary>
internal sealed class Updater
{
    private const string Repository = "https://github.com/minj-shalom/worship-studio-remote";

    // 송신 · 수신은 설치 파일을 만들 때 정한 채널(sender / receiver)로 각자의 새 버전을 찾음
    private readonly UpdateManager manager = new(new GithubSource(Repository, null, false));
    private UpdateInfo? found;

    public string Current => manager.CurrentVersion?.ToString() ?? Application.ProductVersion.Split('+')[0];
    public string? Available => found?.TargetFullRelease.Version.ToString();
    /// <summary>내려받는 중이면 0~100</summary>
    public int? Percent { get; private set; }

    public event Action? Changed;

    public async Task CheckAsync()
    {
        if (!manager.IsInstalled || Percent is not null) return;
        try { found = await manager.CheckForUpdatesAsync(); }
        catch (Exception) { return; } // 인터넷이 없는 예배실에서도 조용히 넘어감
        Changed?.Invoke();
    }

    /// <param name="canRestart">내려받는 동안 상황이 바뀌었을 수 있어 설치 직전에 다시 확인</param>
    public async Task InstallAsync(Func<bool> canRestart, Action beforeRestart)
    {
        if (found is not { } update || Percent is not null) return;
        Percent = 0;
        Changed?.Invoke();
        try
        {
            await manager.DownloadUpdatesAsync(update, percent =>
            {
                Percent = percent;
                Changed?.Invoke();
            });
            if (canRestart())
            {
                beforeRestart();
                manager.ApplyUpdatesAndRestart(update.TargetFullRelease);
            }
        }
        finally
        {
            Percent = null;
            Changed?.Invoke();
        }
    }
}
