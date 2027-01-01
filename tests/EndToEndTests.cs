using System.Net;
using System.Net.Sockets;
using System.Text;
using WorshipStudio.Remote;
using Xunit;

namespace WorshipStudio.Remote.Tests;

sealed class FakeSlideShow : ISlideShow
{
    public bool Running = true;
    public int Slide = 1;
    public bool IsRunning() => Running;
    public bool Move(Direction direction)
    {
        if (!Running) return false;
        Slide += direction == Direction.Next ? 1 : -1;
        return true;
    }
}

/// <summary>ProPresenter 흉내 - 실제 응답 모양은 LED 맥에서 확인해야 함</summary>
sealed class FakeProPresenter : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    public readonly List<string> Triggers = [];
    public int Port { get; }

    public FakeProPresenter()
    {
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = RunAsync();
    }

    private async Task RunAsync()
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync();
            var buffer = new byte[4096];
            var read = await client.GetStream().ReadAsync(buffer);
            if (read == 0) continue; // 포트가 열려 있는지만 확인한 연결
            var path = Encoding.ASCII.GetString(buffer, 0, read).Split(' ')[1];
            if (path.StartsWith("/v1/trigger/")) Triggers.Add(path);
            var body = path == "/version" ? """{"api_version":"v1"}""" : "{}";
            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"));
        }
    }

    public void Dispose() => listener.Stop();
}

public class EndToEndTests
{
    private static (ReceiverServer, FakeSlideShow) Receiver()
    {
        var show = new FakeSlideShow();
        // 찾기 응답의 포트는 실제 수신 포트, 수동 IP 는 약속된 포트를 쓰므로 자동 찾기로 시험
        var server = new ReceiverServer(show, port: 0, discoveryPort: 0);
        server.Start();
        return (server, show);
    }

    private static LanClient Lan(ReceiverServer server) => new(server.DiscoveryPort, [IPAddress.Loopback], [IPAddress.Loopback]);

    [Fact]
    public async Task Finds_both_and_moves_them_together()
    {
        var (server, show) = Receiver();
        using var _ = server;
        using var pro = new FakeProPresenter();
        var received = new List<(Direction, bool)>();
        server.Received += (d, ok) => received.Add((d, ok));
        using var sender = new SenderController(Lan(server));

        await sender.ScanAsync(new SenderSettings { LedPort = pro.Port });
        Assert.Equal(new SenderState(false, false, true, true, true, false), sender.State);

        await sender.PressAsync(Direction.Next);
        Assert.Equal(1, show.Slide);          // 꺼져 있으면 보내지 않음
        Assert.Empty(pro.Triggers);

        sender.Toggle();
        await sender.PressAsync(Direction.Next);
        await sender.PressAsync(Direction.Next); // 300ms 안의 두 번째 입력은 무시
        Assert.Equal(2, show.Slide);
        Assert.Equal(["/v1/trigger/next"], pro.Triggers);
        Assert.Equal([(Direction.Next, true)], received);

        await sender.SendAsync(Direction.Previous);
        Assert.Equal(1, show.Slide);
        Assert.Equal("/v1/trigger/previous", pro.Triggers[^1]);
        Assert.True(sender.Logs[0] is { Led: true, Pc: true });
    }

    [Fact]
    public async Task Reports_missing_slide_show_and_missing_led()
    {
        var (server, show) = Receiver();
        using var _ = server;
        show.Running = false;
        var unused = new FakeProPresenter();
        unused.Dispose();
        using var sender = new SenderController(Lan(server));

        await sender.ScanAsync(new SenderSettings { LedPort = unused.Port });
        Assert.Equal(new SenderState(false, false, false, true, false, false), sender.State);

        await sender.SendAsync(Direction.Next);
        Assert.True(sender.Logs[0] is { Led: false, Pc: false });
    }

    [Fact]
    public async Task Cannot_turn_on_when_nothing_is_found_and_turns_off_when_both_are_lost()
    {
        var (server, _) = Receiver();
        var pro = new FakeProPresenter();
        using var sender = new SenderController(Lan(server));
        await sender.ScanAsync(new SenderSettings { LedPort = pro.Port });
        sender.Toggle();

        server.Dispose();
        pro.Dispose();
        await sender.CheckAsync();
        Assert.True(sender.State.On);         // 한 번 실패로는 끄지 않음
        await sender.CheckAsync();
        Assert.Equal((false, false, false), (sender.State.On, sender.State.LedFound, sender.State.PcFound));

        sender.Toggle();
        Assert.False(sender.State.On);
    }

    [Theory]
    [InlineData("\"protocol\":1,", ReceiverStatus.Ready)]
    [InlineData("\"protocol\":2,", ReceiverStatus.Incompatible)]
    [InlineData("\"protocol\":10,", ReceiverStatus.Incompatible)]
    [InlineData("", ReceiverStatus.Incompatible)]
    public async Task Detects_receivers_with_a_different_protocol(string protocol, ReceiverStatus expected)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var serve = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            _ = await client.GetStream().ReadAsync(new byte[4096]);
            var body = $$"""{"app":"wsremote-receiver",{{protocol}}"slideShow":true}""";
            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"));
        });

        var status = await new LanClient().CheckReceiverAsync((IPEndPoint)listener.LocalEndpoint, CancellationToken.None);
        await serve;
        listener.Stop();
        Assert.Equal(expected, status);
    }

    [Fact]
    public async Task Rejects_requests_without_the_app_header()
    {
        var (server, show) = Receiver();
        using var _ = server;
        using var http = new HttpClient();
        var response = await http.PostAsync($"http://127.0.0.1:{server.Port}/next", null);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(1, show.Slide);
    }
}
