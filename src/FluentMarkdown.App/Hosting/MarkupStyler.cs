using FluentMarkdown.App.Theming;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace FluentMarkdown.App.Hosting;

/// <summary>
/// 编辑器内的 Markdown 语法着色：只改字符格式，不动文本、不进食输入法组合期。
/// 每次先整篇复位再重新着色，因此删除标记后不会留下旧样式。
/// </summary>
internal static class MarkupStyler
{
    /// <summary>上一次着色时段光标所在的行号，用于判断光标移动后是否需要重新着色光标行。</summary>
    public static int LastCursorLine { get; private set; } = -1;

    /// <summary>计算字符偏移所在的行号（从 0 开始）。</summary>
    public static int LineOf(string text, int position)
    {
        position = Math.Clamp(position, 0, text.Length);
        var line = 0;
        for (var i = 0; i < position; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    public static void Apply(RichEditBox box, Palette palette)
    {
        try
        {
            new Pass(box, palette).Run();
        }
        catch
        {
            // 着色失败不能影响输入本身。
        }
    }

    private sealed class Pass
    {
        private readonly RichEditTextDocument _doc;
        private readonly float _base;
        private readonly Color _text;
        private readonly Color _markup;
        private readonly Color _accent;
        private readonly Color _codeBack;
        private readonly Color _secondary;
        private readonly Color _cursorLine;

        public Pass(RichEditBox box, Palette palette)
        {
            _doc = box.Document;
            _base = _doc.GetDefaultCharacterFormat().Size;
            if (_base <= 0)
            {
                _base = (float)Metrics.EditorFontSize;
            }

            _text = Parse(palette.TextPrimary);
            _markup = Parse(palette.Markup);
            _accent = Parse(palette.Accent);
            _codeBack = Parse(palette.Code);
            _secondary = Parse(palette.TextSecondary);

            // RichEdit 的字符背景色不走 alpha 混合：直接写带透明度的颜色会按原色实心绘制，
            // 所以先在调色板层面把“强调色 5%”叠到编辑区底色上，再以不透明色写入 TOM。
            var surface = BlendOver(Parse(palette.Panel), Parse(palette.Base));
            _cursorLine = BlendOver(Parse(palette.CursorLine), surface);
        }

        public void Run()
        {
            _doc.GetText(TextGetOptions.None, out var raw);
            var text = EditorBridge.Normalize(raw);
            if (text.Length == 0 || text.Length > 120_000)
            {
                LastCursorLine = -1;
                return;
            }

            var selectionStart = _doc.Selection.StartPosition;
            var selectionEnd = _doc.Selection.EndPosition;

            _doc.BeginUndoGroup();
            _doc.BatchDisplayUpdates();
            try
            {
                Reset(text.Length);
                ApplyCursorLine(text, selectionStart);
                LastCursorLine = LineOf(text, selectionStart);

                var lineStart = 0;
                var inFence = false;
                while (lineStart <= text.Length)
                {
                    var lineEnd = text.IndexOf('\n', lineStart);
                    if (lineEnd < 0)
                    {
                        lineEnd = text.Length;
                    }

                    if (lineEnd > lineStart)
                    {
                        StyleLine(text.Substring(lineStart, lineEnd - lineStart), lineStart, ref inFence);
                    }

                    if (lineEnd >= text.Length)
                    {
                        break;
                    }

                    lineStart = lineEnd + 1;
                }
            }
            finally
            {
                _doc.ApplyDisplayUpdates();
                try
                {
                    _doc.Selection.SetRange(selectionStart, selectionEnd);
                }
                catch
                {
                    // 选区在极端情况下可能已越界，忽略即可。
                }

                _doc.EndUndoGroup();
            }
        }

        private void Reset(int length)
        {
            Format(0, length, format =>
            {
                format.Name = Fonts.Text;
                format.Size = _base;
                format.Bold = FormatEffect.Off;
                format.Italic = FormatEffect.Off;
                format.Strikethrough = FormatEffect.Off;
                format.Underline = UnderlineType.None;
                format.ForegroundColor = _text;
                format.BackgroundColor = TextConstants.AutoColor;
            });
        }

        /// <summary>给光标所在行铺一层强调色淡底（设计稿：光标行 5% 强调色底色）。</summary>
        private void ApplyCursorLine(string text, int cursor)
        {
            if (text.Length == 0)
            {
                return;
            }

            cursor = Math.Clamp(cursor, 0, text.Length);
            var lineStart = cursor == 0 ? 0 : text.LastIndexOf('\n', cursor - 1) + 1;
            var lineEnd = text.IndexOf('\n', cursor);
            if (lineEnd < 0)
            {
                lineEnd = text.Length;
            }

            if (lineEnd > lineStart)
            {
                Format(lineStart, lineEnd, format => format.BackgroundColor = _cursorLine);
            }
        }

        private void StyleLine(string line, int offset, ref bool inFence)
        {
            var indent = 0;
            while (indent < line.Length && line[indent] == ' ')
            {
                indent++;
            }

            if (indent + 2 < line.Length &&
                line[indent] == '`' && line[indent + 1] == '`' && line[indent + 2] == '`')
            {
                inFence = !inFence;
                Marker(offset + indent, offset + line.Length);
                return;
            }

            if (inFence)
            {
                Format(offset, offset + line.Length, format =>
                {
                    format.Name = Fonts.Code;
                    format.Size = _base * 0.92f;
                    format.ForegroundColor = _secondary;
                });
                return;
            }

            var hashes = 0;
            while (hashes < line.Length && hashes < 6 && line[hashes] == '#')
            {
                hashes++;
            }

            if (hashes > 0 && (hashes == line.Length || line[hashes] == ' '))
            {
                var scale = hashes switch
                {
                    1 => 1.55f,
                    2 => 1.28f,
                    3 => 1.13f,
                    _ => 1.06f,
                };

                Format(offset, offset + line.Length, format =>
                {
                    format.Name = Fonts.Display;
                    format.Size = _base * scale;
                    format.Bold = FormatEffect.On;
                    format.ForegroundColor = _text;
                });

                Marker(offset, offset + hashes);
                return;
            }

            var inlineStart = 0;

            var i = indent;
            var quoted = false;
            while (i < line.Length && line[i] == '>')
            {
                quoted = true;
                Marker(offset + i, offset + i + 1);
                i++;
                if (i < line.Length && line[i] == ' ')
                {
                    Marker(offset + i, offset + i + 1);
                    i++;
                }
            }

            if (quoted)
            {
                inlineStart = i;
            }
            else
            {
                var j = indent;
                if (j + 1 < line.Length && line[j] is '-' or '*' or '+' && line[j + 1] == ' ')
                {
                    Marker(offset + j, offset + j + 1);
                    inlineStart = j + 2;
                }
                else
                {
                    var k = j;
                    while (k < line.Length && char.IsDigit(line[k]))
                    {
                        k++;
                    }

                    if (k > j && k + 1 < line.Length && line[k] == '.' && line[k + 1] == ' ')
                    {
                        Marker(offset + j, offset + k + 1);
                        inlineStart = k + 2;
                    }
                }
            }

            Inline(line, offset, inlineStart);
        }

        private void Inline(string line, int offset, int start)
        {
            var i = Math.Max(start, 0);
            while (i < line.Length)
            {
                var c = line[i];

                if (c == '\\')
                {
                    i += 2;
                    continue;
                }

                if (c == '`')
                {
                    var close = line.IndexOf('`', i + 1);
                    if (close > i)
                    {
                        Marker(offset + i, offset + i + 1);
                        Format(offset + i + 1, offset + close, format =>
                        {
                            format.Name = Fonts.Code;
                            format.Size = _base * 0.92f;
                            format.BackgroundColor = _codeBack;
                            format.ForegroundColor = _text;
                        });
                        Marker(offset + close, offset + close + 1);
                        i = close + 1;
                        continue;
                    }

                    i++;
                    continue;
                }

                if (c == '*' && i + 1 < line.Length && line[i + 1] == '*')
                {
                    var close = line.IndexOf("**", i + 2, StringComparison.Ordinal);
                    if (close > i + 2)
                    {
                        Marker(offset + i, offset + i + 2);
                        Format(offset + i + 2, offset + close, format => format.Bold = FormatEffect.On);
                        Marker(offset + close, offset + close + 2);
                        i = close + 2;
                        continue;
                    }
                }

                if (c == '~' && i + 1 < line.Length && line[i + 1] == '~')
                {
                    var close = line.IndexOf("~~", i + 2, StringComparison.Ordinal);
                    if (close > i + 2)
                    {
                        Marker(offset + i, offset + i + 2);
                        Format(offset + i + 2, offset + close, format =>
                        {
                            format.Strikethrough = FormatEffect.On;
                            format.ForegroundColor = _secondary;
                        });
                        Marker(offset + close, offset + close + 2);
                        i = close + 2;
                        continue;
                    }
                }

                if (c == '*')
                {
                    var close = line.IndexOf('*', i + 1);
                    if (close > i + 1)
                    {
                        Marker(offset + i, offset + i + 1);
                        Format(offset + i + 1, offset + close, format => format.Italic = FormatEffect.On);
                        Marker(offset + close, offset + close + 1);
                        i = close + 1;
                        continue;
                    }
                }

                if (c == '[')
                {
                    var middle = line.IndexOf(']', i + 1);
                    if (middle > i + 1 && middle + 1 < line.Length && line[middle + 1] == '(')
                    {
                        var close = line.IndexOf(')', middle + 2);
                        if (close > middle + 2)
                        {
                            Marker(offset + i, offset + i + 1);
                            Format(offset + i + 1, offset + middle, format => format.ForegroundColor = _accent);
                            Marker(offset + middle, offset + close + 1);
                            i = close + 1;
                            continue;
                        }
                    }
                }

                i++;
            }
        }

        private void Marker(int start, int end) =>
            Format(start, end, format =>
            {
                format.Name = Fonts.Code;
                format.Size = _base * 0.92f;
                format.ForegroundColor = _markup;
            });

        private void Format(int start, int end, Action<ITextCharacterFormat> apply)
        {
            if (end <= start || start < 0)
            {
                return;
            }

            var range = _doc.GetRange(start, end);
            var format = range.CharacterFormat;
            apply(format);
            range.CharacterFormat = format;
        }
    }

    private static Color BlendOver(Color foreground, Color background)
    {
        var alpha = foreground.A / 255.0;
        return Color.FromArgb(
            255,
            (byte)Math.Round((foreground.R * alpha) + (background.R * (1 - alpha))),
            (byte)Math.Round((foreground.G * alpha) + (background.G * (1 - alpha))),
            (byte)Math.Round((foreground.B * alpha) + (background.B * (1 - alpha))));
    }

    private static Color Parse(string hex)
    {
        var value = hex.TrimStart('#');
        if (value.Length == 8)
        {
            return Color.FromArgb(
                Convert.ToByte(value[..2], 16),
                Convert.ToByte(value.Substring(2, 2), 16),
                Convert.ToByte(value.Substring(4, 2), 16),
                Convert.ToByte(value.Substring(6, 2), 16));
        }

        if (value.Length == 6)
        {
            return Color.FromArgb(
                255,
                Convert.ToByte(value[..2], 16),
                Convert.ToByte(value.Substring(2, 2), 16),
                Convert.ToByte(value.Substring(4, 2), 16));
        }

        return Microsoft.UI.Colors.Transparent;
    }
}