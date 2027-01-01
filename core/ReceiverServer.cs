using System.Net;
using System.Net.Sockets;
using System.Text;

namespace WorshipStudio.Remote;

/// <summary>
/// 수신 프로그램의 HTTP 서버 (GET /status · POST /next · POST /previous) 와 자동 찾기 응답.
/// HttpListener 는 Windows 에서 관리자 권한 등록이 필요해 TcpListener 로 필요한 만큼만 처리
/// </summary>
public sealed class ReceiverServer(ISlideShow slideShow, int port = Protocol.ReceiverPort, int discoveryPort = Protocol.DiscoveryPort) : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private TcpListener? listener;
    private UdpClient? discovery;

    /// <summary>넘기기 신호를 처리한 뒤 알림 (방향, 성공 여부)</summary>
    public event Action<Direction, bool>? Received;

    public int Port { get; private set; } = port;
    public int DiscoveryPort { get; private set; } = discoveryPort;

    public void Start()
    {
        listener = new TcpListener(IPAddress.Any, Port);
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        discovery = new UdpClient(new IPEndPoint(IPAddress.Any, DiscoveryPort));
        DiscoveryPort = ((IPEndPoint)discovery.Client.LocalEndPoint!).Port;
        _ = AcceptAsync();
        _ = AnswerAsync();
    }

    private async Task AnswerAsync()
    {
        var answer = Encoding.ASCII.GetBytes($"{Protocol.DiscoveryAnswer} {Port}");
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var question = await discovery!.ReceiveAsync(stop.Token);
                if (Encoding.ASCII.GetString(question.Buffer) == Protocol.DiscoveryQuestion)
                    await discovery.SendAsync(answer, question.RemoteEndPoint, stop.Token);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { /* 상대가 먼저 닫은 경우 등 - 계속 받음 */ }
        }
    }

    private async Task AcceptAsync()
    {
        while (!stop.IsCancellationRequested)
        {
            try { _ = HandleAsync(await listener!.AcceptTcpClientAsync(stop.Token)); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { }
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using var _ = client;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var stream = client.GetStream();
            var buffer = new byte[8192];
            var length = 0;
            string head;
            do
            {
                var read = await stream.ReadAsync(buffer.AsMemory(length), limit.Token);
                if (read == 0) return;
                length += read;
                head = Encoding.ASCII.GetString(buffer, 0, length);
            } while (!head.Contains("\r\n\r\n") && length < buffer.Length);

            var (status, body) = Route(head);
            var payload = Encoding.UTF8.GetBytes(body);
            var header = $"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(header), limit.Token);
            await stream.WriteAsync(payload, limit.Token);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException) { }
    }

    private (string Status, string Body) Route(string head)
    {
        var lines = head.Split("\r\n");
        var request = lines[0].Split(' ');
        if (request.Length < 2) return ("400 Bad Request", "{}");
        if (!lines.Any(l => l.StartsWith(Protocol.Header + ":", StringComparison.OrdinalIgnoreCase)))
            return ("403 Forbidden", "{}");

        if (request[0] == "GET" && request[1] == "/status")
            return ("200 OK", $$"""{"app":"wsremote-receiver","protocol":{{Protocol.Version}},"slideShow":{{(Safe(slideShow.IsRunning) ? "true" : "false")}}}""");

        Direction? direction = (request[0], request[1]) switch
        {
            ("POST", "/next") => Direction.Next,
            ("POST", "/previous") => Direction.Previous,
            _ => null,
        };
        if (direction is not { } d) return ("404 Not Found", "{}");

        var moved = Safe(() => slideShow.Move(d));
        Received?.Invoke(d, moved);
        return moved ? ("200 OK", "{}") : ("409 Conflict", "{}");
    }

    private static bool Safe(Func<bool> action)
    {
        try { return action(); }
        catch { return false; }
    }

    public void Dispose()
    {
        stop.Cancel();
        listener?.Stop();
        discovery?.Dispose();
    }
}
