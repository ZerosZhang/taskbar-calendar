using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using TaskbarCalendar.Interop;
using TaskbarCalendar.Services;

namespace TaskbarCalendar.Views;

/// <summary>
/// 覆盖在任务栏时钟上的透明窗口。
/// 既可作为 <see cref="ClockHitTestMode.Overlay"/> 的点击命中层，也常驻显示时钟高亮与待办角标。
/// </summary>
public partial class ClockHitOverlayWindow : Window
{
    // - 窗口相对高亮框向外扩出的逻辑像素，留给描边发光与角标
    private const double PadLeft = 6;
    private const double PadTop = 18;
    private const double PadRight = 6;
    private const double PadBottom = 6;

    // - Windows 时钟悬停高亮框相对 UI Automation 矩形的偏移：左右各外扩约 3px，上下各内缩约 5/6px
    private const double PillExpandX = 3;
    private const double PillInsetTop = 5;
    private const double PillInsetBottom = 6;

    public event EventHandler? Clicked;

    /// <summary>
    /// 设为 true 后鼠标点击穿透窗口，交给下层（鼠标钩子 / 系统时钟）处理。
    /// </summary>
    public bool IsClickThrough { get; set; }

    /// <summary>
    /// 为描边与角标预留外扩空间；纯点击命中层应设为 false，保持与时钟矩形一致。
    /// </summary>
    public bool ExpandForVisuals { get; set; } = true;

    public ClockHitOverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += ClockHitOverlayWindow_SourceInitialized;
    }

    /// <summary>
    /// 更新待办角标；高亮描边常驻，数量为 0 时只隐藏角标。
    /// </summary>
    public void UpdateCount(int _count)
    {
        Root.Visibility = Visibility.Visible;
        if (_count <= 0)
        {
            Badge.Visibility = Visibility.Collapsed;
            return;
        }

        BadgeText.Text = _count > 99 ? "99+" : $"{_count}项";
        Badge.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// 按物理像素把窗口贴到时钟矩形上（含发光与角标的留白）。
    /// </summary>
    public void MoveTo(ClockBounds _bounds)
    {
        if (IsVisible is false)
        {
            Show();
        }

        double _scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int _pad_left = ExpandForVisuals ? (int)Math.Round(PadLeft * _scale) : 0;
        int _pad_top = ExpandForVisuals ? (int)Math.Round(PadTop * _scale) : 0;
        int _pad_right = ExpandForVisuals ? (int)Math.Round(PadRight * _scale) : 0;
        int _pad_bottom = ExpandForVisuals ? (int)Math.Round(PadBottom * _scale) : 0;
        int _expand_x = ExpandForVisuals ? (int)Math.Round(PillExpandX * _scale) : 0;
        int _inset_top = ExpandForVisuals ? (int)Math.Round(PillInsetTop * _scale) : 0;
        int _inset_bottom = ExpandForVisuals ? (int)Math.Round(PillInsetBottom * _scale) : 0;

        IntPtr _hwnd = new WindowInteropHelper(this).Handle;

        // - 认任务栏为所有者，窗口会始终压在任务栏之上，任务栏点击或重绘都不会盖住它
        IntPtr _taskbar = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (_taskbar != IntPtr.Zero)
        {
            NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWLP_HWNDPARENT, _taskbar);
        }

        NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST,
            _bounds.Left - _expand_x - _pad_left,
            _bounds.Top + _inset_top - _pad_top,
            _bounds.Width + _expand_x * 2 + _pad_left + _pad_right,
            _bounds.Height - _inset_top - _inset_bottom + _pad_top + _pad_bottom,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    private void ClockHitOverlayWindow_SourceInitialized(object? _sender, EventArgs _args)
    {
        IntPtr _hwnd = new WindowInteropHelper(this).Handle;
        long _style = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();

        // - 不进入 Alt+Tab、不抢焦点
        _style |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        if (IsClickThrough)
        {
            _style |= NativeMethods.WS_EX_TRANSPARENT;
        }

        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(_style));
    }

    private void Root_MouseLeftButtonDown(object _sender, MouseButtonEventArgs _e)
    {
        Clicked?.Invoke(this, EventArgs.Empty);
    }
}
