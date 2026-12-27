using Microsoft.UI.Dispatching;

namespace FluentMarkdown.App.Hosting;

/// <summary>
/// TOM 包装对象（RichEditBox.Document 的区间 / 格式 / 选区）的释放时机管理。
/// 这些是界面线程的 COM 对象：托管包装被 GC 回收时，底层引用在终结器线程上释放；而文本引擎把每个
/// 区间对象登记在文档内部，界面线程创建 / 使用区间的同时终结器线程在销毁区间，会破坏引擎状态
/// （随机表现为 WinUIEdit 访问违例、coreclr 访问违例或 0xC0000409）。整篇着色一次要创建上千个
/// 区间和格式对象，紧接着的下一遍着色很容易撞上还没释放完的上一遍。
/// 这里把用完即弃的包装对象登记保活，等到界面线程不碰 TOM 时再强制 GC 并等终结器跑完，
/// 让所有释放都发生在那个时刻。
/// </summary>
internal static class TomObjects
{
    private static readonly List<object> Pinned = [];
    private static DispatcherQueueTimer? _flushTimer;

    /// <summary>登记一个用完即弃的 TOM 包装对象，推迟到下一次 Flush 再释放。</summary>
    public static void Keep(object item) => Pinned.Add(item);

    /// <summary>
    /// 立即释放全部登记对象：强制 GC 并等待终结器结束。
    /// 只能在界面线程不处于任何 TOM 调用之中时调用（定时器回调、事件处理之外的业务代码）。
    /// </summary>
    public static void Flush()
    {
        if (Pinned.Count == 0)
        {
            return;
        }

        Pinned.Clear();
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    /// <summary>零散 TOM 调用之后延后释放：800ms 内没有新调用才执行，避免每移一次光标就 GC。</summary>
    public static void FlushLater()
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is null)
        {
            Flush();
            return;
        }

        if (_flushTimer is null)
        {
            _flushTimer = queue.CreateTimer();
            _flushTimer.IsRepeating = false;
            _flushTimer.Interval = TimeSpan.FromMilliseconds(800);
            _flushTimer.Tick += (_, _) => Flush();
        }

        _flushTimer.Stop();
        _flushTimer.Start();
    }
}
