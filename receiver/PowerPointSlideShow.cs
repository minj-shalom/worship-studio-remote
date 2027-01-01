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

        object? application = null;
        try
        {
            // 파워포인트는 하나만 실행되므로 실행 중인 것에 연결됨
            application = Activator.CreateInstance(Type.GetTypeFromProgID("PowerPoint.Application", true)!);
            dynamic powerPoint = application!;
            if (powerPoint.SlideShowWindows.Count == 0) return false;
            action(powerPoint.SlideShowWindows[1].View);
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return false;
        }
        finally
        {
            if (application is not null) Marshal.ReleaseComObject(application);
        }
    }
}
