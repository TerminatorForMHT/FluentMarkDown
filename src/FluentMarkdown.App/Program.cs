using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using FluentMarkdown.App;

// M0：Mica 窗口 + 自绘标题栏 + 圆角卡片布局的启动验证。
ReactorApp.Run<Shell>(new WindowSpec
{
    Title = "Fluent Markdown",
    Width = 1440,
    Height = 900,
    MinWidth = 900,
    MinHeight = 640,
    Backdrop = BackdropChoice.Of(BackdropKind.Mica),
    CornerStyle = WindowCornerStyle.Rounded,
});
