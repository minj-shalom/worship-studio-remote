using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace WorshipStudio.Remote;

public enum ReceiverStatus { Unreachable, Incompatible, NoSlideShow, Ready }

/// <summary>송신 프로그램이 내부망의 두 컴퓨터를 찾고 말을 거는 부분</summary>
public interface ILanClient
{
    Task<IPEndPoint?> FindReceiverAsync(CancellationToken token);
    Task<IPAddress?> FindProPresenterAsync(int port, CancellationToken token);
    Task<ReceiverStatus> CheckReceiverAsync(IPEndPoint receiver, CancellationToken token);
    Task<bool> CheckProPresenterAsync(IPEndPoint led, CancellationToken token);
    Task<bool> MoveReceiverAsync(IPEndPoint receiver, Direction direction);
    Task<bool> MoveProPresenterAsync(IPEndPoint led, Direction direction);
}

public sealed class LanClient : ILanClient
{
    private readonly HttpClient http = new(new SocketsHttpHandler
    {
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromMilliseconds(800),
    })
    { Timeout = TimeSpan.FromSeconds(1.5) };

    private readonly int discoveryPort;
    private readonly IReadOnlyList<IPAddress>? discoveryTargets;
    private readonly IReadOnlyList<IPAddress>? scanTargets;

    /// <param name="discoveryTargets">지정하지 않으면 연결된 네트워크 전체에 물음 (테스트에서만 지정)</param>
    /// <param name="scanTargets">지정하지 않으면 같은 대역의 모든 주소를 확인 (테스트에서만 지정)</param>
    public LanClient(int discoveryPort = Protocol.DiscoveryPort, IReadOnlyList<IPAddress>? discoveryTargets = null, IReadOnlyList<IPAddress>? scanTargets = null)
    {
        this.discoveryPort = discoveryPort;
        this.discoveryTargets = discoveryTargets;
        this.scanTargets = scanTargets;
    }

    /// <summary>연결된 네트워크의 IPv4 주소와 서브넷 마스크 - 공유기가 있는 연결을 앞에 둠</summary>
    public static IEnumerable<(IPAddress Address, IPAddress Mask)> LocalNetworks() =>
        from nic in NetworkInterface.GetAllNetworkInterfaces()
        where nic.OperationalStatus == OperationalStatus.Up && nic.NetworkInterfaceType != NetworkInterfaceType.Loopback
        let properties = nic.GetIPProperties()
        orderby properties.GatewayAddresses.Count descending
        from address in properties.UnicastAddresses
        where address.Address.AddressFamily == AddressFamily.InterNetwork
            && !address.Address.ToString().StartsWith("169.254.")
        select (address.Address, address.IPv4Mask);

    public async Task<IPEndPoint?> FindReceiverAsync(CancellationToken token)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true };
        var question = Encoding.ASCII.GetBytes(Protocol.DiscoveryQuestion);
        var targets = discoveryTargets ?? LocalNetworks()
            .Select(n => new IPAddress(n.Address.GetAddressBytes().Zip(n.Mask.GetAddressBytes(), (a, m) => (byte)(a | ~m)).ToArray()))
            .Append(IPAddress.Broadcast).Distinct().ToList();
        foreach (var target in targets)
        {
            try { await udp.SendAsync(question, new IPEndPoint(target, discoveryPort), token); }
            catch (SocketException) { /* 이 네트워크로는 보낼 수 없음 */ }
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(1.5));
        try
        {
            while (true)
            {
                var answer = await udp.ReceiveAsync(limit.Token);
                var words = Encoding.ASCII.GetString(answer.Buffer).Split(' ');
                if (words.Length == 3 && $"{words[0]} {words[1]}" == Protocol.DiscoveryAnswer && int.TryParse(words[2], out var port) && port is > 0 and < 65536)
                    return new IPEndPoint(answer.RemoteEndPoint.Address, port);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    public async Task<IPAddress?> FindProPresenterAsync(int port, CancellationToken token)
    {
        var hosts = scanTargets ?? LocalNetworks()
            .SelectMany(n =>
            {
                var bytes = n.Address.GetAddressBytes();
                return Enumerable.Range(1, 254).Select(i => new IPAddress([bytes[0], bytes[1], bytes[2], (byte)i]));
            })
            .Distinct().ToList();

        using var found = CancellationTokenSource.CreateLinkedTokenSource(token);
        IPAddress? result = null;
        try
        {
            await Parallel.ForEachAsync(hosts, new ParallelOptions { MaxDegreeOfParallelism = 64, CancellationToken = found.Token }, async (host, ct) =>
            {
                var target = new IPEndPoint(host, port);
                if (!await IsOpenAsync(target, ct) || !await CheckProPresenterAsync(target, ct)) return;
                Interlocked.CompareExchange(ref result, host, null);
                await found.CancelAsync();
            });
        }
        catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); }
        return result;
    }

    private static async Task<bool> IsOpenAsync(IPEndPoint target, CancellationToken token)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMilliseconds(600));
        try
        {
            await socket.ConnectAsync(target, limit.Token);
            return true;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            return false;
        }
    }

    public async Task<ReceiverStatus> CheckReceiverAsync(IPEndPoint receiver, CancellationToken token)
    {
        var body = await GetAsync($"http://{receiver}/status", token);
        if (body is null || !body.Contains("wsremote-receiver")) return ReceiverStatus.Unreachable;
        if (!Regex.IsMatch(body, $"\"protocol\":{Protocol.Version}[,}}]")) return ReceiverStatus.Incompatible;
        return body.Contains("\"slideShow\":true") ? ReceiverStatus.Ready : ReceiverStatus.NoSlideShow;
    }

    /// <summary>읽기만 하는 주소로 ProPresenter 인지 확인 (슬라이드는 움직이지 않음)</summary>
    public async Task<bool> CheckProPresenterAsync(IPEndPoint led, CancellationToken token) =>
        (await GetAsync($"http://{led}/version", token))?.Contains("api_version") == true
        || (await GetAsync($"http://{led}/v1/presentation/slide_index", token))?.Contains("presentation_index") == true;

    public Task<bool> MoveReceiverAsync(IPEndPoint receiver, Direction direction) =>
        SendAsync(HttpMethod.Post, $"http://{receiver}/{Word(direction)}");

    public Task<bool> MoveProPresenterAsync(IPEndPoint led, Direction direction) =>
        SendAsync(HttpMethod.Get, $"http://{led}/v1/trigger/{Word(direction)}");

    private static string Word(Direction direction) => direction == Direction.Next ? "next" : "previous";

    private static HttpRequestMessage Request(HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add(Protocol.Header, "1");
        return request;
    }

    private async Task<string?> GetAsync(string url, CancellationToken token)
    {
        try
        {
            using var response = await http.SendAsync(Request(HttpMethod.Get, url), token);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(token) : null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>한 번만 보냄 - 다시 보내면 두 장이 넘어갈 수 있음</summary>
    private async Task<bool> SendAsync(HttpMethod method, string url)
    {
        try
        {
            using var response = await http.SendAsync(Request(method, url));
            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException) { return false; }
    }
}
