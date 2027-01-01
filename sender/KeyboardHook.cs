using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WorshipStudio.Remote;

/// <summary>
/// 다른 창이 앞에 있어도 포인터의 PageDown · PageUp 을 감지. 키는 가로채지 않고 그대로 전달.
/// 길게 눌러 반복되는 입력은 한 번으로 봄
/// </summary>
internal sealed class KeyboardHook : IDisposable
{
    private const int KeyDown = 0x100, KeyUp = 0x101, SysKeyDown = 0x104;
    private const int PageUp = 0x21, PageDown = 0x22;

    private delegate IntPtr Proc(int code, IntPtr message, IntPtr data);
    private readonly Proc proc; // 가비지 수집되지 않도록 보관
    private readonly IntPtr hook;
    private readonly HashSet<int> held = [];

    public event Action<Direction>? Pressed;

    public KeyboardHook()
    {
        proc = OnKey;
        hook = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, proc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var key = Marshal.ReadInt32(data);
            if (key is PageUp or PageDown)
            {
                if (message is KeyDown or SysKeyDown && held.Add(key))
                    Pressed?.Invoke(key == PageDown ? Direction.Next : Direction.Previous);
                else if (message == KeyUp) held.Remove(key);
            }
        }
        return CallNextHookEx(hook, code, message, data);
    }

    public void Dispose() => UnhookWindowsHookEx(hook);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int id, Proc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
}
