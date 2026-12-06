using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GameHelper.Infrastructure.Notifications;

namespace GameHelper.Desktop;

/// <summary>Transient, mouse-transparent WPF reminder. The game keeps keyboard and controller focus.</summary>
internal sealed class BreakOverlayWindow : Window
{
    private const int ExtendedStyle = -20;
    private const int NoActivateAndClickThrough = 0x08000000 | 0x00000020;
    private const uint MoveWithoutActivating = 0x0001 | 0x0004 | 0x0010;
    private const int Inset = 24;

    private BreakOverlayWindow(BreakOverlayRequest reminder)
    {
        Title = "GameHelper · 休息提醒";
        Width = 316;
        Height = 116;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        AllowsTransparency = true; // A layered window with WS_EX_TRANSPARENT passes input to other processes.
        Background = Brushes.Transparent;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;

        var accent = new SolidColorBrush(Color.FromRgb(115, 224, 191));
        var copy = new StackPanel();
        copy.Children.Add(new TextBlock { Text = "GAMEHELPER  /  休息提醒", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = accent });
        copy.Children.Add(new TextBlock { Text = "该休息一下了", Margin = new(0, 5, 0, 3), FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
        copy.Children.Add(new TextBlock { Text = $"已玩 {reminder.PlayMinutes:N0} 分钟 · 建议休息 {reminder.BreakMinutes:N0} 分钟",
            FontSize = 14, Foreground = new SolidColorBrush(Color.FromRgb(211, 226, 233)) });
        Content = new Border { CornerRadius = new(12), Padding = new(18, 12, 18, 12), BorderThickness = new(1),
            BorderBrush = new SolidColorBrush(Color.FromRgb(67, 107, 107)), Background = new SolidColorBrush(Color.FromRgb(17, 32, 42)),
            Child = copy, IsHitTestVisible = false };
    }

    internal static void Present(Application app, BreakOverlayRequest reminder)
    {
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (!reminder.IsFresh(Environment.TickCount64) || !IsCurrentGame(reminder)) { app.Shutdown(); return; }

        // Play independently: a genuine exclusive fullscreen game may not show desktop windows at all.
        var playing = reminder.Sound && PlaySound(Path.Combine(AppContext.BaseDirectory, "Assets", "break-chime.wav"), 0, 0x00020003);
        if (reminder.Sound && !playing) Trace.TraceWarning("Could not play break chime");
        var window = new BreakOverlayWindow(reminder);
        var monitor = MonitorFromWindow(reminder.GameWindow, 2);
        try
        {
            window.PrepareOnMonitor(monitor);
            if (IsCurrentGame(reminder) && reminder.IsFresh(Environment.TickCount64)) window.Show();
        }
        catch (Win32Exception ex) { Trace.TraceWarning("Could not position break overlay: {0}", ex); }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(125) };
        timer.Tick += (_, _) =>
        {
            if (reminder.IsFresh(Environment.TickCount64) && IsCurrentGame(reminder) &&
                MonitorFromWindow(reminder.GameWindow, 2) == monitor) return;
            app.Shutdown();
        };
        app.Exit += (_, _) =>
        {
            timer.Stop();
            if (playing) PlaySound(null, 0, 0);
        };
        timer.Start();
    }

    private static bool IsCurrentGame(BreakOverlayRequest reminder) => GetForegroundWindow() == reminder.GameWindow &&
        GetWindowThreadProcessId(reminder.GameWindow, out var pid) != 0 && pid == reminder.GameProcessId;

    private void PrepareOnMonitor(nint monitor)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) throw new Win32Exception(Marshal.GetLastWin32Error());
        var handle = new WindowInteropHelper(this).EnsureHandle();
        var style = GetWindowLong(handle, ExtendedStyle);
        if (SetWindowLong(handle, ExtendedStyle, style | NoActivateAndClickThrough) == 0 && Marshal.GetLastPInvokeError() != 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        // Move the hidden HWND first, so its DPI is measured on the destination, including negative screen coordinates.
        Move(handle, info.Bounds.Left + Inset, info.Bounds.Top + Inset);
        var scale = GetDpiForWindow(handle) / 96.0;
        Move(handle, Math.Max(info.Bounds.Left, info.Bounds.Right - (int)Math.Ceiling((Width + Inset) * scale)),
            info.Bounds.Top + (int)Math.Ceiling(Inset * scale));
    }

    private static void Move(nint handle, int x, int y)
    {
        if (!SetWindowPos(handle, 0, x, y, 0, 0, MoveWithoutActivating | 0x0020))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { internal int Size; internal Rect Bounds, Work; internal uint Flags; }
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)] private static extern int SetWindowLong(nint hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PlaySound(string? sound, nint module, uint flags);
}
