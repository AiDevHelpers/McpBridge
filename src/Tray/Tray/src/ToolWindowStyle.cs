using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AiDevHelpers.Tray;

/// <summary>Hides a window from Alt-Tab: a tool window, not an app window. WPF's ShowInTaskbar=false does not do this.</summary>
public static class ToolWindowStyle
{
    private const int GwlExStyle = -20;
    private const int WsExAppWindow = 0x00040000;
    private const int WsExToolWindow = 0x00000080;

    /// <summary>The extended style with the tool-window bit set and the app-window bit cleared; other bits are kept.</summary>
    public static int Apply(int exStyle) => (exStyle & ~WsExAppWindow) | WsExToolWindow;

    /// <summary>Applies the style to a window once its handle exists.</summary>
    public static void Hide(Window window)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        var current = GetWindowLong(handle, GwlExStyle);
        SetWindowLong(handle, GwlExStyle, Apply(current));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
