namespace WorshipStudio.Remote;

/// <summary>송신 · 수신 프로그램이 함께 지키는 약속</summary>
public static class Protocol
{
    /// <summary>수신 프로그램의 HTTP 포트 (TCP)</summary>
    public const int ReceiverPort = 8765;
    /// <summary>수신 프로그램을 찾는 포트 (UDP)</summary>
    public const int DiscoveryPort = 8766;
    /// <summary>ProPresenter Network 포트의 기본 약속 값 - 송신 프로그램의 고급 설정에서 바꿀 수 있음</summary>
    public const int DefaultProPresenterPort = 50001;

    /// <summary>통신 방식이 서로 맞지 않게 바뀌면 올림 - 다르면 송신 프로그램이 업데이트를 안내</summary>
    public const int Version = 1;
    // 찾기 문구는 버전이 달라도 바꾸지 않음 (서로 찾아야 "업데이트 필요"를 알릴 수 있음)
    public const string DiscoveryQuestion = "WSREMOTE? 1";
    public const string DiscoveryAnswer = "WSREMOTE! 1";
    /// <summary>이 헤더가 없는 요청은 거절 - 웹 페이지가 몰래 보내는 요청을 막음</summary>
    public const string Header = "X-WSRemote";
}

public enum Direction { Next, Previous }

/// <summary>수신 프로그램이 조작하는 슬라이드 쇼</summary>
public interface ISlideShow
{
    bool IsRunning();
    /// <returns>넘길 슬라이드 쇼가 없으면 false</returns>
    bool Move(Direction direction);
}

public sealed record LogEntry(string Time, Direction Direction, bool Led, bool Pc);
