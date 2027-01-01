using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WorshipStudio.Remote;

/// <summary>실행 중인 파워포인트의 슬라이드 쇼를 COM 으로 조작. COM 호출은 화면(STA) 스레드에서 함</summary>
internal sealed class PowerPointSlideShow(Control ui) : ISlideShow
{
    public bool IsRunning() => OnSlideShow(_ => { });

    public bool Move(Direction direction) => OnSlideShow(view =>
    {
        if (direction == Direction.Next) view.Next();
        else view.Previous();
    });

    private bool OnSlideShow(Action<dynamic> action) => ui.InvokeRequired ? (bool)ui.Invoke(() => Run(action)) : Run(action);

    private static bool Run(Action<dynamic> action)
    {
        // 파워포인트가 꺼져 있을 때 새로 띄우지 않도록 먼저 확인
        var processes = Process.GetProcessesByName("POWERPNT");
        foreach (var process in processes) process.Dispose();
        if (processes.Length == 0) return false;

        // 받아 온 COM 객체를 하나라도 잡고 있으면 파워포인트를 닫아도 프로세스가 남으므로 모두 놓음
        object? application = null, windows = null, window = null, view = null;
        try
        {
            // 파워포인트는 하나만 실행되므로 실행 중인 것에 연결됨
            application = Activator.CreateInstance(Type.GetTypeFromProgID("PowerPoint.Application", true)!);
            windows = ((dynamic)application!).SlideShowWindows;
            if (((dynamic)windows!).Count == 0) return false;
            window = ((dynamic)windows)[1];
            view = ((dynamic)window!).View;
            action(view!);
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return false;
        }
        finally
        {
            foreach (var com in new[] { view, window, windows, application })
                if (com is not null) Marshal.ReleaseComObject(com);
        }
    }
}
