using System.Net;

namespace WorshipStudio.Remote;

public sealed record SenderSettings
{
    /// <summary>비어 있으면 자동으로 찾음</summary>
    public string LedIp { get; init; } = "";
    public string PcIp { get; init; } = "";
    public int LedPort { get; init; } = Protocol.DefaultProPresenterPort;
    public string Theme { get; init; } = "";
}

public sealed record SenderState(bool Searching, bool On, bool LedFound, bool PcFound, bool SlideShow, bool Mismatch);

/// <summary>송신 프로그램의 상태: 찾기 → 연결 확인 → 켜기 → 전송</summary>
public sealed class SenderController(ILanClient lan, TimeProvider? clock = null) : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);
    /// <summary>한 번의 실패로는 끊겼다고 보지 않음</summary>
    private const int LostAfter = 2;

    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly Lock gate = new();
    private readonly SemaphoreSlim ledQueue = new(1), pcQueue = new(1);
    private readonly List<LogEntry> logs = [];
    private CancellationTokenSource scan = new();
    private SenderSettings settings = new();
    private IPEndPoint? led, pc;
    private int ledFails = LostAfter, pcFails = LostAfter;
    private bool searching = true, on, slideShow, mismatch;
    private DateTimeOffset lastPress;

    public event Action? Changed;

    public SenderState State
    {
        get { lock (gate) return new(searching, on, ledFails < LostAfter, pcFails < LostAfter, slideShow, mismatch); }
    }

    public IReadOnlyList<LogEntry> Logs { get { lock (gate) return [.. logs]; } }

    /// <summary>설정을 적용하고 처음부터 다시 찾음 (다시 찾기 버튼도 같음)</summary>
    public async Task ScanAsync(SenderSettings? next = null)
    {
        CancellationToken token;
        lock (gate)
        {
            if (next is not null) settings = next;
            scan.Cancel();
            scan = new CancellationTokenSource();
            token = scan.Token;
            led = pc = null;
            ledFails = pcFails = LostAfter;
            searching = true;
            on = slideShow = mismatch = false;
        }
        Changed?.Invoke();
        try
        {
            await Task.WhenAll(RefreshLedAsync(token), RefreshPcAsync(token));
        }
        catch (OperationCanceledException) { return; }
        lock (gate)
        {
            if (token.IsCancellationRequested) return;
            searching = false;
        }
        Changed?.Invoke();
    }

    /// <summary>몇 초마다 호출 - 연결을 확인하고, 끊겼으면 다시 찾음</summary>
    public async Task CheckAsync()
    {
        CancellationToken token;
        lock (gate)
        {
            if (searching) return;
            token = scan.Token;
        }
        var before = State;
        try { await Task.WhenAll(RefreshLedAsync(token), RefreshPcAsync(token)); }
        catch (OperationCanceledException) { return; }
        if (State != before) Changed?.Invoke();
    }

    private async Task RefreshLedAsync(CancellationToken token)
    {
        IPEndPoint? known;
        SenderSettings current;
        lock (gate) (known, current) = (led, settings);

        var ok = known is not null && await lan.CheckProPresenterAsync(known, token);
        if (!ok)
        {
            var address = IPAddress.TryParse(current.LedIp, out var manual) ? manual : await lan.FindProPresenterAsync(current.LedPort, token);
            var found = address is null ? null : new IPEndPoint(address, current.LedPort);
            ok = found is not null && await lan.CheckProPresenterAsync(found, token);
            if (ok) known = found;
        }
        lock (gate)
        {
            if (token.IsCancellationRequested) return;
            if (ok) (led, ledFails) = (known, 0);
            else ledFails = Math.Min(LostAfter, ledFails + 1);
            TurnOffIfAlone();
        }
    }

    private async Task RefreshPcAsync(CancellationToken token)
    {
        IPEndPoint? known;
        SenderSettings current;
        lock (gate) (known, current) = (pc, settings);

        var status = known is null ? ReceiverStatus.Unreachable : await lan.CheckReceiverAsync(known, token);
        if (status == ReceiverStatus.Unreachable)
        {
            var found = IPAddress.TryParse(current.PcIp, out var manual)
                ? new IPEndPoint(manual, Protocol.ReceiverPort)
                : await lan.FindReceiverAsync(token);
            if (found is not null)
            {
                status = await lan.CheckReceiverAsync(found, token);
                if (status is ReceiverStatus.NoSlideShow or ReceiverStatus.Ready) known = found;
            }
        }
        lock (gate)
        {
            if (token.IsCancellationRequested) return;
            mismatch = status == ReceiverStatus.Incompatible;
            if (mismatch) (pc, pcFails) = (null, LostAfter);
            else if (status == ReceiverStatus.Unreachable) pcFails = Math.Min(LostAfter, pcFails + 1);
            else (pc, pcFails, slideShow) = (known, 0, status == ReceiverStatus.Ready);
            TurnOffIfAlone();
        }
    }

    /// <summary>두 대 모두 끊기면 끔</summary>
    private void TurnOffIfAlone()
    {
        if (!searching && ledFails >= LostAfter && pcFails >= LostAfter) on = false;
    }

    public void Toggle()
    {
        lock (gate)
        {
            if (searching || (ledFails >= LostAfter && pcFails >= LostAfter)) return;
            on = !on;
        }
        Changed?.Invoke();
    }

    /// <summary>포인터 키 - 켜져 있을 때만 보냄</summary>
    public Task PressAsync(Direction direction)
    {
        lock (gate)
        {
            if (!on) return Task.CompletedTask;
            var now = clock.GetUtcNow();
            if (now - lastPress < Debounce) return Task.CompletedTask;
            lastPress = now;
        }
        return SendAsync(direction);
    }

    /// <summary>화면의 이전 · 다음 버튼은 꺼져 있어도 보냄 (연결 시험용)</summary>
    public async Task SendAsync(Direction direction)
    {
        IPEndPoint? toLed, toPc;
        lock (gate) (toLed, toPc) = (led, pc);

        var ledSent = InOrder(ledQueue, toLed, target => lan.MoveProPresenterAsync(target, direction));
        var pcSent = InOrder(pcQueue, toPc, target => lan.MoveReceiverAsync(target, direction));
        await Task.WhenAll(ledSent, pcSent);

        lock (gate)
        {
            logs.Insert(0, new(clock.GetLocalNow().ToString("HH:mm:ss"), direction, ledSent.Result, pcSent.Result));
            if (logs.Count > 50) logs.RemoveAt(logs.Count - 1);
        }
        Changed?.Invoke();
    }

    /// <summary>대상별로는 누른 순서대로, 두 대상끼리는 서로 기다리지 않고 보냄</summary>
    private static async Task<bool> InOrder(SemaphoreSlim queue, IPEndPoint? target, Func<IPEndPoint, Task<bool>> send)
    {
        if (target is null) return false;
        await queue.WaitAsync();
        try { return await send(target); }
        finally { queue.Release(); }
    }

    public void Dispose()
    {
        lock (gate) scan.Cancel();
    }
}
