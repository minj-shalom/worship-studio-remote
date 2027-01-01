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
        if (!HasPowerPointWindow()) return false;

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

    /// <summary>
    /// 화면에 창이 있는 파워포인트가 있는지 확인.
    /// 프로세스만 확인하면, 닫히는 중인 파워포인트를 보고 COM 으로 새 파워포인트를 띄우고
    /// 그것이 닫히는 동안 또 띄우기를 끝없이 반복함. COM 으로 띄운 파워포인트에는 보이는 창이 없음
    /// </summary>
    private static bool HasPowerPointWindow()
    {
        var ids = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName("POWERPNT"))
            using (process) ids.Add(process.Id);
        if (ids.Count == 0) return false;

        var found = false;
        EnumWindows((window, _) =>
        {
            _ = GetWindowThreadProcessId(window, out var id);
            found = IsWindowVisible(window) && ids.Contains(id);
            return !found; // 찾으면 그만 훑음
        }, IntPtr.Zero);
        return found;
    }

    private delegate bool WindowCallback(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr window, out int processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);
}
