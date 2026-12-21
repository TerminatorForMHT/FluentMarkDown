using FluentMarkdown.App.Hosting;
using FluentMarkdown.App.Theming;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace FluentMarkdown.App;

/// <summary>预览卡片：Markdig 生成 HTML，由 WebView2 承载；卡片底色用主题纸面色（默认浅色为纯白），与预览正文 token 一致。</summary>
internal static class PreviewCard
{
    public static Element Render(Palette p, Action<FrameworkElement>? onMount = null) =>
        Prim.CardSurface(
                WebView2()
                    .AutomationName("Markdown 预览区")
                    .Set(view => view.DefaultBackgroundColor = Microsoft.UI.Colors.Transparent)
                    .OnMount(element => PreviewBridge.Attach((WebView2)element)),
                p,
                p.Card)
            .OnMount(fe =>
            {
                if (fe is FrameworkElement host)
                {
                    onMount?.Invoke(host);
                }
            });
}
