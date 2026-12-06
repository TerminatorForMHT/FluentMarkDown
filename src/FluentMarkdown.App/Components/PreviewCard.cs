using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

/// <summary>预览卡片：Markdig 生成 HTML，由 WebView2 承载，外观 token 与卡片一致。</summary>
internal static class PreviewCard
{
    public static Element Render(Palette p) =>
        Prim.CardSurface(
            WebView2()
                .Set(view => view.DefaultBackgroundColor = Microsoft.UI.Colors.Transparent)
                .OnMount(element => PreviewBridge.Attach((WebView2)element)),
            p,
            p.PanelStrong);
}
