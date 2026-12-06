using FluentMarkdown.Core;

namespace FluentMarkdown.App.Hosting;

/// <summary>预览文档：Markdig 产出正文，外观由这里的一套 CSS token 决定。</summary>
internal static class PreviewDocument
{
    public static string Build(string markdown, bool dark) =>
        Template
            .Replace("__THEME__", dark ? "dark" : "light")
            .Replace("__BODY__", MarkdownHtml.ToBody(markdown));

    private const string Template = """
<!DOCTYPE html>
<html lang="zh-CN" class="__THEME__">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<style>
:root {
  --text: #1A1A1A;
  --secondary: #5A5A5A;
  --tertiary: #8B8B8B;
  --accent: #0F6CBD;
  --code: #F4F4F4;
  --divider: rgba(0,0,0,.10);
  --selection: rgba(15,108,189,.16);
  --thumb: rgba(0,0,0,.20);
}
html.dark {
  --text: #EDEDED;
  --secondary: #B0B0B0;
  --tertiary: #8A8A8A;
  --accent: #60CDFF;
  --code: #171717;
  --divider: rgba(255,255,255,.14);
  --selection: rgba(96,205,255,.24);
  --thumb: rgba(255,255,255,.22);
}
* { box-sizing: border-box; }
html, body { background: transparent; }
body {
  margin: 0;
  padding: 20px 24px 60px 20px;
  font-family: "Segoe UI Variable Text", "Microsoft YaHei UI", "Microsoft YaHei", sans-serif;
  font-size: 15.5px;
  line-height: 1.88;
  letter-spacing: .008em;
  color: var(--text);
  overflow-wrap: break-word;
  scrollbar-width: thin;
  scrollbar-color: var(--thumb) transparent;
}
::selection { background: var(--selection); }
h1, h2, h3, h4 {
  font-family: "Segoe UI Variable Display", "Segoe UI Variable Text", "Microsoft YaHei UI", sans-serif;
  color: var(--text);
}
h1 { font-size: 30px; line-height: 1.3; font-weight: 600; letter-spacing: -.018em; margin: 0 0 12px; }
h2 { font-size: 19px; line-height: 1.45; font-weight: 600; letter-spacing: -.008em; margin: 38px 0 12px; }
h3 { font-size: 16px; line-height: 1.5; font-weight: 600; margin: 28px 0 10px; }
h4, h5, h6 { font-size: 14px; font-weight: 600; margin: 22px 0 8px; }
p { margin: 0 0 1em; }
strong { font-weight: 600; }
a { color: var(--accent); text-decoration: none; }
a:hover { text-decoration: underline; }
code {
  font-family: "Cascadia Code", Consolas, monospace;
  font-size: 12.5px;
  background: var(--code);
  border-radius: 4px;
  padding: 2px 5px;
}
pre {
  background: var(--code);
  border-radius: 8px;
  padding: 14px 16px;
  margin: 0 0 1em;
  overflow-x: auto;
  line-height: 1.8;
}
pre code { background: none; padding: 0; font-size: 12.5px; }
blockquote {
  margin: 0 0 1em;
  padding: 2px 0 2px 18px;
  border-left: 2px solid var(--accent);
  color: var(--secondary);
}
blockquote p:last-child { margin-bottom: 0; }
ul, ol { margin: 0 0 1em; padding-left: 22px; }
li { margin: 4px 0; }
li > p { margin: 0; }
table { width: 100%; border-collapse: collapse; margin: 0 0 1em; font-size: 14px; }
th, td { text-align: left; padding: 6px 10px; border-bottom: 1px solid var(--divider); }
th { font-size: 12.5px; font-weight: 600; color: var(--secondary); }
hr { border: 0; border-top: 1px solid var(--divider); margin: 30px 0; }
img { max-width: 100%; border-radius: 8px; }
del { color: var(--tertiary); }
</style>
</head>
<body>
__BODY__
</body>
</html>
""";
}
