using System;
using System.Threading;
using System.Windows.Threading;

namespace TaskbarCalendar.Services;

/// <summary>
/// 周期性刷新任务栏时钟区域，供钩子线程无锁读取。
/// 任务栏会随分辨率、DPI、小任务栏按钮、Explorer 重启而移动，所以不能只定位一次。
/// 定位依赖 UI Automation，任务栏菜单打开时 Explorer 的 UIA 响应会阻塞数秒，
/// 因此定位必须放在后台线程，不能占用 UI 线程（低级鼠标钩子回调运行在 UI 线程上）。
/// </summary>
public sealed class ClockBoundsMonitor : IDisposable
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);

    private readonly Dispatcher Dispatcher;
    private readonly Timer RefreshTimer;

    private int IsRefreshing;
    private int IsDisposed;

    private ClockSnapshot? _snapshot_field;

    /// <summary>
    /// 时钟区域发生变化时触发。
    /// </summary>
    public event EventHandler? BoundsChanged;

    public ClockBoundsMonitor()
    {
        Dispatcher = Dispatcher.CurrentDispatcher;
        RefreshTimer = new Timer(_ => Refresh(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>
    /// 读取最近一次定位结果。
    /// </summary>
    public bool TryGet(out ClockBounds _bounds)
    {
        ClockSnapshot? _snapshot = Volatile.Read(ref _snapshot_field);
        if (_snapshot is null)
        {
            _bounds = default;
            return false;
        }

        _bounds = _snapshot.Bounds;
        return true;
    }

    public void Start()
    {
        Refresh();
        RefreshTimer.Change(RefreshInterval, RefreshInterval);
    }

    public void Stop()
    {
        RefreshTimer.Change(Timeout.Infinite, Timeout.Infinite);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref IsDisposed, 1) != 0)
        {
            return;
        }

        RefreshTimer.Dispose();
    }

    private void Refresh()
    {
        if (Volatile.Read(ref IsDisposed) != 0)
        {
            return;
        }

        // - 上一次定位还没返回（例如 Explorer 的 UIA 卡住）时跳过本次，避免堆线程
        if (Interlocked.CompareExchange(ref IsRefreshing, 1, 0) != 0)
        {
            return;
        }

        try
        {
            ClockBounds? _bounds = TaskbarClockLocator.Locate();
            ClockSnapshot? _old = Volatile.Read(ref _snapshot_field);

            if (_bounds is null)
            {
                if (_old is not null)
                {
                    Volatile.Write(ref _snapshot_field, null);
                    RaiseBoundsChanged();
                }

                return;
            }

            if (_old is not null && _old.Bounds == _bounds.Value)
            {
                return;
            }

            Volatile.Write(ref _snapshot_field, new ClockSnapshot(_bounds.Value));
            RaiseBoundsChanged();
        }
        finally
        {
            Volatile.Write(ref IsRefreshing, 0);
        }
    }

    private void RaiseBoundsChanged()
    {
        if (Volatile.Read(ref IsDisposed) != 0)
        {
            return;
        }

        // - 可能来自定时器后台线程，统一切回创建时的 UI 线程
        if (Dispatcher.CheckAccess())
        {
            BoundsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (Volatile.Read(ref IsDisposed) == 0)
            {
                BoundsChanged?.Invoke(this, EventArgs.Empty);
            }
        }));
    }

    private sealed class ClockSnapshot
    {
        public ClockSnapshot(ClockBounds _bounds)
        {
            Bounds = _bounds;
        }

        public ClockBounds Bounds { get; }
    }
}
