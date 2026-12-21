using System.Globalization;
using FluentMarkdown.App.Theming;
using FluentMarkdown.Core;

namespace FluentMarkdown.App.Hosting;

/// <summary>预览文档：Markdig 产出正文，外观由这里的一套 CSS token 决定。</summary>
internal static class PreviewDocument
{
    /// <summary>预览专属虚拟主机名：映射到当前文档所在目录，供本地图片引用。</summary>
    public const string VirtualHostName = "fmd.local";

    public const string VirtualHostBase = "https://fmd.local/";

    public static string Build(string markdown, Palette palette, string? documentDirectory = null, bool highContrast = false)
    {
        var body = MarkdownHtml.ToBody(markdown);
        if (!string.IsNullOrEmpty(documentDirectory))
        {
            body = MarkdownImages.RewriteLocalSources(body, VirtualHostBase, documentDirectory);
        }

        return Template
            .Replace("__THEME__", palette.IsDark ? "dark" : "light")
            .Replace("__THEME_STYLE__", BuildThemeStyle(palette, highContrast))
            .Replace("__BODY__", body);
    }

    /// <summary>
    /// 由当前色板生成预览 CSS token：正文/强调/代码底/分隔线等全部取自主题调色板，
    /// 切换主题或深浅色时随界面同步更新；高对比模式下改用不透明系统色，保证可读性。
    /// </summary>
    private static string BuildThemeStyle(Palette p, bool highContrast)
    {
        string calloutBg;
        string calloutBorder;
        string thumb;
        if (highContrast)
        {
            calloutBg = Css(p.Code);
            calloutBorder = Css(p.Divider);
            thumb = Css(p.TextPrimary);
        }
        else
        {
            calloutBg = Alpha(p.Accent, p.IsDark ? 0.07 : 0.06);
            calloutBorder = Alpha(p.Accent, p.IsDark ? 0.18 : 0.16);
            thumb = Alpha(p.TextPrimary, p.IsDark ? 0.22 : 0.20);
        }

        var tokens =
            $"--bg:{Css(p.Card)};--text:{Css(p.TextPrimary)};--secondary:{Css(p.TextSecondary)};" +
            $"--tertiary:{Css(p.TextTertiary)};--accent:{Css(p.Accent)};--code:{Css(p.Code)};" +
            $"--divider:{Css(p.Divider)};--selection:{Css(p.Selection)};--thumb:{thumb};" +
            $"--hover:{Css(p.Hover)};--callout-bg:{calloutBg};--callout-border:{calloutBorder};";
        return $":root{{{tokens}}}";
    }

    /// <summary>把调色板中的 #RRGGBB / #AARRGGBB 转成 CSS 可识别的颜色。</summary>
    private static string Css(string hex)
    {
        if (!TryParseHex(hex, out var alpha, out var r, out var g, out var b))
        {
            return hex;
        }

        return alpha == 255
            ? $"#{r:X2}{g:X2}{b:X2}"
            : $"rgba({r},{g},{b},{(alpha / 255.0).ToString("0.###", CultureInfo.InvariantCulture)})";
    }

    /// <summary>取 #RRGGBB 的 RGB 分量并叠加指定透明度。</summary>
    private static string Alpha(string hex, double alpha)
    {
        if (!TryParseHex(hex, out _, out var r, out var g, out var b))
        {
            return hex;
        }

        return $"rgba({r},{g},{b},{alpha.ToString("0.###", CultureInfo.InvariantCulture)})";
    }

    private static bool TryParseHex(string hex, out byte alpha, out byte r, out byte g, out byte b)
    {
        alpha = 255;
        r = 0;
        g = 0;
        b = 0;
        var value = hex.TrimStart('#');
        try
        {
            if (value.Length == 6)
            {
                r = Convert.ToByte(value[..2], 16);
                g = Convert.ToByte(value.Substring(2, 2), 16);
                b = Convert.ToByte(value.Substring(4, 2), 16);
                return true;
            }

            if (value.Length == 8)
            {
                alpha = Convert.ToByte(value[..2], 16);
                r = Convert.ToByte(value.Substring(2, 2), 16);
                g = Convert.ToByte(value.Substring(4, 2), 16);
                b = Convert.ToByte(value.Substring(6, 2), 16);
                return true;
            }
        }
        catch
        {
            // 非法十六进制颜色交给 CSS 原样处理。
        }

        return false;
    }

    private const string Template = """
<!DOCTYPE html>
<html lang="zh-CN" class="__THEME__">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src * data: file:; style-src 'unsafe-inline'; script-src 'unsafe-inline'">
<style>
__THEME_STYLE__
* { box-sizing: border-box; }
html, body { background: transparent; }
/* 页面底色交给固定定位的圆角背板：html/body 保持透明，四角由背板圆角裁出；
   这样即使 WebView2 合成层裁切出现偏差，卡片圆角外也不会露出直角底色。 */
body::before {
  content: "";
  position: fixed;
  inset: 0;
  z-index: -1;
  background: var(--bg);
  border-radius: 7px;
  pointer-events: none;
}
body {
  margin: 0 auto;
  width: calc(100% - 48px);
  padding: 28px 0 90px 0;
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
  border-radius: 8px;
  padding: 2px 5px;
}
pre {
  background: var(--code);
  border-radius: 8px;
  margin: 0 0 1em;
  overflow: hidden;
  line-height: 1.8;
}
pre code {
  display: block;
  background: none;
  border-radius: 0;
  padding: 12px 16px;
  overflow-x: auto;
  font-size: 12.5px;
}
.code-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  height: 30px;
  padding: 0 8px 0 16px;
  border-bottom: 1px solid var(--divider);
  font-family: "Cascadia Code", Consolas, monospace;
  font-size: 11px;
  color: var(--tertiary);
}
.code-header button {
  appearance: none;
  background: transparent;
  border: none;
  color: var(--tertiary);
  font-family: "Segoe UI Variable Text", "Microsoft YaHei UI", sans-serif;
  font-size: 11px;
  padding: 2px 6px;
  border-radius: 8px;
  cursor: pointer;
  opacity: 0;
  transition: opacity 120ms ease, background 120ms ease;
}
.code-header:hover button, .code-header button:focus-visible { opacity: 1; }
.code-header button:hover { background: var(--hover); color: var(--text); }
blockquote {
  margin: 0 0 1em;
  padding: 2px 0 2px 18px;
  border-left: 2px solid var(--accent);
  color: var(--secondary);
}
blockquote p:last-child { margin-bottom: 0; }
.callout {
  display: flex;
  gap: 10px;
  margin: 0 0 1em;
  padding: 12px 14px;
  border-radius: 8px;
  background: var(--callout-bg);
  border: 1px solid var(--callout-border);
}
.callout-icon { flex: none; display: inline-flex; margin-top: 5px; color: var(--accent); }
.callout-icon svg { width: 15px; height: 15px; display: block; }
.callout-body { min-width: 0; }
.callout-body p:last-child { margin-bottom: 0; }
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
<script>
(function () {
  document.querySelectorAll('pre').forEach(function (pre) {
    var code = pre.querySelector('code');
    var lang = '';
    if (code) {
      var m = /language-([\w+#-]+)/.exec(code.className || '');
      if (m) lang = m[1];
    }
    var header = document.createElement('div');
    header.className = 'code-header';
    var label = document.createElement('span');
    label.textContent = lang || 'text';
    var btn = document.createElement('button');
    btn.type = 'button';
    btn.textContent = '复制';
    btn.addEventListener('click', function () {
      var text = code ? code.textContent : '';
      if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage(JSON.stringify({ type: 'copy', text: text }));
      }
      btn.textContent = '已复制';
      setTimeout(function () { btn.textContent = '复制'; }, 1200);
    });
    header.appendChild(label);
    header.appendChild(btn);
    pre.insertBefore(header, pre.firstChild);
  });
})();
var suppressScrollNotifyUntil = 0;
var lastScrollNotify = 0;
window.__syncScroll = function (ratio) {
  // 程序化滚动不当作“用户在预览侧滚动”，避免触发暂停同步。
  suppressScrollNotifyUntil = Date.now() + 300;
  var doc = document.documentElement;
  var max = Math.max(0, doc.scrollHeight - window.innerHeight);
  window.scrollTo(0, Math.max(0, Math.min(1, ratio)) * max);
};
window.addEventListener('scroll', function () {
  if (Date.now() < suppressScrollNotifyUntil) {
    return;
  }
  var now = Date.now();
  if (now - lastScrollNotify < 120) {
    return;
  }
  lastScrollNotify = now;
  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.postMessage(JSON.stringify({ type: 'userScroll' }));
  }
}, { passive: true });
</script>
</body>
</html>
""";
}
