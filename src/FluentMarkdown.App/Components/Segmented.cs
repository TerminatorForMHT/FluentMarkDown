using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Windows.Foundation;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;

internal sealed record SegmentedProps(
    Palette P,
    IReadOnlyList<string> Items,
    int SelectedIndex,
    Action<int> OnSelect,
    string AutomationPrefix = "切换到",
    string AutomationSuffix = "",
    Func<int, string>? AutomationFor = null,
    double FontSize = 12.5,
    double Height = 32,
    double HorizontalPadding = 12,
    double TrackRadius = Metrics.Radius,
    double ItemRadius = Metrics.Radius,
    bool Bold = false,
    string? TrackFill = null,
    string? IndicatorFill = null,
    string? IndicatorBorder = null,
    string? ActiveText = null,
    string? InactiveText = null,
    string? HoverFill = null);

/// <summary>
/// Fluent 分段控件（多选项按钮）：圆角轨道 + Composition 驱动的滑动选中块。
/// 选中变化时指示块以合成 Translation 滑向新选项（200 ms 标准曲线），宽度贴合选中项并随布局
/// （不等长文案、尺寸变化）直接校正；文字当前态由叠加层 Opacity 交叉淡化（160 ms）；
/// 首次挂载与尺寸变化直接定位，不播放过渡。
/// </summary>
internal sealed class Segmented : Component<SegmentedProps>
{
    private const int SlideMs = 200;
    private const int FadeMs = 160;

    private FrameworkElement? _root;
    private FrameworkElement? _thumb;
    private FrameworkElement?[] _items = [];
    private FrameworkElement?[] _activeLayers = [];
    private bool _initialized;
    private int _lastSelected;

    public override Element Render()
    {
        var p = Props.P;
        var items = Props.Items;
        var count = items.Count;
        if (count == 0)
        {
            return Empty();
        }

        var selected = CurrentIndex;
        var (hoverIndex, setHoverIndex) = UseState(-1);
        if (_activeLayers.Length != count)
        {
            _activeLayers = new FrameworkElement?[count];
        }

        if (_items.Length != count)
        {
            _items = new FrameworkElement?[count];
        }

        // 状态切换：指示块平移 + 文字当前态交叉淡化；首次挂载由 OnMount / SizeChanged 直接定位。
        UseEffect(
            () =>
            {
                var index = CurrentIndex;
                var animate = _initialized && _lastSelected != index;
                _initialized = true;
                _lastSelected = index;
                Apply(index, animate);
            },
            selected);

        var trackFill = Props.TrackFill ?? p.Hover;
        var hoverFill = Props.HoverFill ?? p.Hairline;
        var activeColor = Props.ActiveText ?? p.TextPrimary;
        var inactiveColor = Props.InactiveText ?? p.TextSecondary;

        // 选项按列排布：星列在收缩布局下按内容宽度分配（支持不等长文案），撑满时等分。
        var columns = new GridSize[count];
        for (var i = 0; i < count; i++)
        {
            columns[i] = GridSize.Star();
        }

        // 指示块独立浮在选项层之下（先加入 → 位于文字下方），宽度与位移由代码按选中项实测几何定位，
        // 不占用选项列，因此不等长文案也能准确贴合。
        var thumb = Border(Empty())
            .CornerRadius(Props.ItemRadius)
            .Background(Props.IndicatorFill ?? p.PanelStrong)
            .WithBorder(Props.IndicatorBorder ?? p.Hairline, 1)
            .IsHitTestVisible(false)
            .HAlign(HorizontalAlignment.Left)
            .VAlign(VerticalAlignment.Stretch)
            .OnMount(AttachThumb)
            .OnUnmount(DetachThumb)
            .Grid(row: 0, column: 0)
            .WithKey("thumb");

        var itemElements = new List<Element>(count);

        for (var i = 0; i < count; i++)
        {
            var index = i;
            var active = index == selected;
            var label = items[index];

            TextBlockElement MakeLabel(string color)
            {
                var text = TextBlock(label)
                    .FontFamily(Fonts.Text)
                    .FontSize(Props.FontSize)
                    .Foreground(color)
                    .Center();
                return Props.Bold ? text.SemiBold() : text;
            }

            Element baseText = MakeLabel(inactiveColor).Grid(row: 0, column: 0);
            Element activeText = MakeLabel(activeColor)
                .Grid(row: 0, column: 0)
                .OnMount(fe => AttachActiveLayer(index, fe));

            itemElements.Add(
                Border(Grid(
                        columns: [GridSize.Star()],
                        rows: [GridSize.Star()],
                        baseText,
                        activeText))
                    .Background(hoverIndex == index && !active ? hoverFill : p.Clear)
                    .CornerRadius(Props.ItemRadius)
                    .Padding(left: Props.HorizontalPadding, top: 0, right: Props.HorizontalPadding, bottom: 0)
                    .Interactive(pressedScale: 0.97f)
                    .OnPointerEntered((_, _) => setHoverIndex(index))
                    .OnPointerExited((_, _) => setHoverIndex(-1))
                    .Clickable(() => Props.OnSelect(index))
                    .AutomationName(AutomationLabel(index))
                    .OnMount(fe => AttachItem(index, fe))
                    .OnUnmount(fe => DetachItem(index, fe))
                    .Grid(row: 0, column: index)
                    .WithKey("item:" + index));
        }

        var itemsHost = Grid(
                columns: columns,
                rows: [GridSize.Star()],
                itemElements.ToArray())
            .Grid(row: 0, column: 0)
            .WithKey("items");

        return Border(Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Star()],
                thumb,
                itemsHost)
            .OnMount(AttachRoot)
            .OnUnmount(DetachRoot))
            .Height(Props.Height)
            .CornerRadius(Props.TrackRadius)
            .Background(trackFill)
            .Padding(2);
    }

    private int CurrentIndex
    {
        get
        {
            var count = Props.Items.Count;
            return count == 0 ? 0 : Math.Clamp(Props.SelectedIndex, 0, count - 1);
        }
    }

    private string AutomationLabel(int index) =>
        Props.AutomationFor is { } factory
            ? factory(index)
            : $"{Props.AutomationPrefix}{Props.Items[index]}{Props.AutomationSuffix}";

    private void Apply(int index, bool animate)
    {
        Position(index, animate);

        for (var i = 0; i < _activeLayers.Length; i++)
        {
            if (_activeLayers[i] is { } layer)
            {
                Motion.FadeTo(layer, i == index ? 1f : 0f, FadeMs, animate);
            }
        }
    }

    /// <summary>把指示块的宽度与 X 位移对齐到当前选项的实际布局几何（支持不等宽选项）。</summary>
    private void Position(int index, bool animate)
    {
        if (_root is null
            || _thumb is null
            || index < 0
            || index >= _items.Length
            || _items[index] is not { } item)
        {
            return;
        }

        var width = item.ActualWidth;
        if (width <= 0)
        {
            return; // 首次布局尚未完成，等 SizeChanged 再定位。
        }

        double left;
        try
        {
            left = item.TransformToVisual(_root).TransformPoint(new Point(0, 0)).X;
        }
        catch
        {
            return;
        }

        if (double.IsNaN(_thumb.Width) || Math.Abs(_thumb.Width - width) > 0.01)
        {
            _thumb.Width = width;
        }

        Motion.TranslateX(_thumb, (float)left, SlideMs, animate);
    }

    private void AttachRoot(FrameworkElement element)
    {
        _root = element;
        element.SizeChanged += OnLayoutSizeChanged;
        Position(CurrentIndex, animate: false);
    }

    private void DetachRoot(FrameworkElement element)
    {
        element.SizeChanged -= OnLayoutSizeChanged;
        if (ReferenceEquals(_root, element))
        {
            _root = null;
        }
    }

    private void AttachThumb(FrameworkElement element)
    {
        _thumb = element;
        Position(CurrentIndex, animate: false);
    }

    private void DetachThumb(FrameworkElement element)
    {
        if (ReferenceEquals(_thumb, element))
        {
            _thumb = null;
        }
    }

    private void AttachItem(int index, FrameworkElement element)
    {
        if (index < 0 || index >= _items.Length)
        {
            return;
        }

        if (_items[index] is { } previous && !ReferenceEquals(previous, element))
        {
            previous.SizeChanged -= OnLayoutSizeChanged;
        }

        _items[index] = element;
        element.SizeChanged += OnLayoutSizeChanged;
        Position(CurrentIndex, animate: false);
    }

    private void DetachItem(int index, FrameworkElement element)
    {
        element.SizeChanged -= OnLayoutSizeChanged;
        if (index >= 0 && index < _items.Length && ReferenceEquals(_items[index], element))
        {
            _items[index] = null;
        }
    }

    private void OnLayoutSizeChanged(object sender, SizeChangedEventArgs args) =>
        Position(CurrentIndex, animate: false);

    private void AttachActiveLayer(int index, FrameworkElement element)
    {
        if (index < _activeLayers.Length)
        {
            _activeLayers[index] = element;
        }

        Motion.FadeTo(element, index == CurrentIndex ? 1f : 0f, 0, animate: false);
    }
}
