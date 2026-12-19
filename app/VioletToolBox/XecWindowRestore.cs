using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace WpfApp1;

/// <summary>
/// XECTool 启动兜底：若进程继承到 SW_SHOWMINIMIZED（某些快捷方式/启动器会这样），
/// 在 WPF Loaded / ContentRendered 后直接对 HWND 调用 ShowWindow(SW_RESTORE)，
/// 保证主界面总是正常显示。
/// </summary>
internal static class XecWindowRestore
{
    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    public static void EnsureNormal(Window window)
    {
        try
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
                return;
            ShowWindow(handle, SwRestore);
            SetForegroundWindow(handle);
        }
        catch
        {
            // 恢复失败不影响程序主体。
        }
    }
}
