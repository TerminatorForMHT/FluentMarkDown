using System.Globalization;
using System.Net;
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

        return Compose(body, palette, highContrast, "预览", string.Empty);
    }

    /// <summary>导出独立 HTML：本地图片改为绝对 file:// 地址，填入标题并套用独立页面样式。</summary>
    public static string BuildForExport(string markdown, Palette palette, string? documentDirectory, string? title, bool highContrast = false)
    {
        var body = MarkdownHtml.ToBody(markdown);
        if (!string.IsNullOrEmpty(documentDirectory))
        {
            try
            {
                var root = Path.GetFullPath(documentDirectory);
                var baseUri = new Uri(root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar);
                body = MarkdownImages.RewriteLocalSources(body, baseUri.AbsoluteUri, documentDirectory);
            }
            catch
            {
                // 目录非法时保留原始图片地址。
            }
        }

        var safeTitle = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(title) ? "文档" : title);
        return Compose(body, palette, highContrast, safeTitle, ExportStyle);
    }

    private static string Compose(string body, Palette palette, bool highContrast, string encodedTitle, string extraStyle) =>
        Template
            .Replace("__THEME__", palette.IsDark ? "dark" : "light")
            .Replace("__THEME_STYLE__", BuildThemeStyle(palette, highContrast))
            .Replace("__EXTRA_STYLE__", extraStyle)
            .Replace("__TITLE__", encodedTitle)
            .Replace("__BODY__", body);

    /// <summary>导出页专用覆盖样式：铺满页面底色、取消预览卡片的圆角背板并限制正文宽度。</summary>
    private const string ExportStyle = """
html, body { background: var(--bg); }
body::before { display: none; }
body { width: auto; max-width: 920px; margin: 0 auto; padding: 40px 48px 90px 48px; }
""";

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
<title>__TITLE__</title>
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
h1, h2, h3, h4, h5, h6 { scroll-margin-top: 24px; }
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
ul.contains-task-list, ol.contains-task-list { list-style: none; padding-left: 4px; }
li.task-list-item { margin-left: 0; }
li.task-list-item > input[type="checkbox"] {
  accent-color: var(--accent);
  width: 14px;
  height: 14px;
  vertical-align: -2px;
  margin: 0 7px 0 0;
  cursor: pointer;
}
li.task-list-item:has(> input[type="checkbox"]:checked) { color: var(--tertiary); }
__EXTRA_STYLE__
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
      } else if (navigator.clipboard && navigator.clipboard.writeText) {
        // 导出页在普通浏览器打开时没有 WebView2 宿主，改用浏览器剪贴板。
        navigator.clipboard.writeText(text).catch(function () {});
      } else {
        var area = document.createElement('textarea');
        area.value = text;
        area.style.position = 'fixed';
        area.style.opacity = '0';
        document.body.appendChild(area);
        area.select();
        try { document.execCommand('copy'); } catch (e) {}
        document.body.removeChild(area);
      }
      btn.textContent = '已复制';
      setTimeout(function () { btn.textContent = '复制'; }, 1200);
    });
    header.appendChild(label);
    header.appendChild(btn);
    pre.insertBefore(header, pre.firstChild);
  });
})();
(function () {
  // 只有宿主内嵌的预览才接管任务勾选与链接跳转；导出页保持静态。
  var host = window.chrome && window.chrome.webview;
  if (!host) return;
  document.querySelectorAll('.contains-task-list input[type="checkbox"]').forEach(function (box, index) {
    box.removeAttribute('disabled');
    box.addEventListener('change', function () {
      host.postMessage(JSON.stringify({ type: 'toggleTask', index: index }));
    });
  });
  document.querySelectorAll('a[href]').forEach(function (anchor) {
    anchor.addEventListener('click', function (event) {
      var href = anchor.getAttribute('href') || '';
      if (!href) return;
      if (href.charAt(0) === '#') {
        // 文档内锚点：滚动到对应标题（与目录链接、标题 id 配套）。
        event.preventDefault();
        var id = href.slice(1);
        try { id = decodeURIComponent(id); } catch (e) {}
        var target = document.getElementById(id) || document.getElementsByName(id)[0];
        if (target) target.scrollIntoView({ behavior: 'smooth', block: 'start' });
        return;
      }
      event.preventDefault();
      host.postMessage(JSON.stringify({ type: 'openLink', href: href }));
    });
  });
})();
var suppressScrollNotifyUntil = 0;
var lastScrollNotify = 0;
var syncTarget = null;
var syncRaf = 0;
var syncLast = 0;
function scrollMax() {
  var doc = document.documentElement;
  return Math.max(0, doc.scrollHeight - window.innerHeight);
}
function stopSmoothSync() {
  if (syncRaf) {
    cancelAnimationFrame(syncRaf);
    syncRaf = 0;
  }
  syncTarget = null;
  syncLast = 0;
}
function stepSmoothSync(now) {
  syncRaf = 0;
  if (syncTarget === null) return;
  var targetY = syncTarget * scrollMax();
  var currentY = window.scrollY || document.documentElement.scrollTop || 0;
  var delta = targetY - currentY;
  if (Math.abs(delta) < 0.5) {
    window.scrollTo(0, targetY);
    stopSmoothSync();
    suppressScrollNotifyUntil = Date.now() + 200;
    return;
  }
  var dt = syncLast ? Math.min(64, now - syncLast) : 16;
  syncLast = now;
  // 指数缓动（时间常数约 70ms）：帧率波动时手感一致，编辑侧连续滚动时稳定追踪。
  var nextY = currentY + delta * (1 - Math.exp(-dt / 70));
  suppressScrollNotifyUntil = Date.now() + 200;
  window.scrollTo(0, nextY);
  syncRaf = requestAnimationFrame(stepSmoothSync);
}
window.__syncScroll = function (ratio, animate) {
  // 程序化滚动不当作“用户在预览侧滚动”，避免触发暂停同步。
  suppressScrollNotifyUntil = Date.now() + 300;
  var target = Math.max(0, Math.min(1, ratio));
  if (!animate) {
    stopSmoothSync();
    window.scrollTo(0, target * scrollMax());
    return;
  }
  syncTarget = target;
  if (!syncRaf) {
    syncLast = 0;
    syncRaf = requestAnimationFrame(stepSmoothSync);
  }
};
window.addEventListener('scroll', function () {
  if (Date.now() < suppressScrollNotifyUntil) {
    return;
  }
  // 用户主动滚动（滚轮 / 触控板 / 滚动条）：中止联动动画，把控制权交还用户。
  stopSmoothSync();
  var now = Date.now();
  if (now - lastScrollNotify < 120) {
    return;
  }
  lastScrollNotify = now;
  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.postMessage(JSON.stringify({ type: 'userScroll' }));
  }
}, { passive: true });
function interruptSmoothSync() {
  stopSmoothSync();
  suppressScrollNotifyUntil = 0;
}
window.addEventListener('wheel', interruptSmoothSync, { passive: true });
window.addEventListener('touchstart', interruptSmoothSync, { passive: true });
window.addEventListener('pointerdown', interruptSmoothSync, { passive: true, capture: true });
</script>
</body>
</html>
""";
}
