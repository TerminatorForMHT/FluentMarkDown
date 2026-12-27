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

    /// <summary>上一次带着文末滚动余量的末段起始偏移及当时正文长度，用于下次着色时清掉旧余量。</summary>
    private static RichEditBox? _paddedBox;
    private static int _paddedStart = -1;
    private static int _paddedLength = -1;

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
        if (!ReferenceEquals(_paddedBox, box))
        {
            _paddedBox = box;
            _paddedStart = -1;
            _paddedLength = -1;
        }

        try
        {
            new Pass(EditorBridge.Document, palette).Run();
        }
        catch
        {
            // 着色失败不能影响输入本身。
        }
        finally
        {
            // 本遍创建的上千个区间 / 格式对象在这里统一释放，不留到终结器线程与下一遍着色并发（见 TomObjects）。
            TomObjects.Flush();
        }
    }

    /// <summary>
    /// 仅光标行变化（移动光标、点按、大纲跳转）时只改新旧两行的底色。
    /// 整篇重新着色实测可达数百毫秒，滚动或点按时会卡住界面，这里把代价降到两次区间格式化。
    /// </summary>
    public static void MoveCursorLine(RichEditBox box, Palette palette)
    {
        if (!ReferenceEquals(_paddedBox, box))
        {
            Apply(box, palette);
            return;
        }

        try
        {
            var doc = EditorBridge.Document;
            var selection = EditorBridge.SelectionRange;
            doc.GetText(TextGetOptions.None, out var raw);
            var text = EditorBridge.Normalize(raw);
            if (text.Length == 0 || text.Length > 120_000)
            {
                LastCursorLine = -1;
                return;
            }

            var selectionStart = selection.StartPosition;
            var selectionEnd = selection.EndPosition;
            var nextLine = LineOf(text, selectionStart);
            if (nextLine == LastCursorLine)
            {
                return;
            }

            var cursorLine = CursorLineColor(palette);
            var previous = LastCursorLine;
            var (newStart, newEnd) = LineBounds(text, nextLine);
            var (oldStart, oldEnd) = previous >= 0 ? LineBounds(text, previous) : (-1, -1);

            doc.BeginUndoGroup();
            doc.BatchDisplayUpdates();
            try
            {
                if (oldEnd > oldStart)
                {
                    SetBackground(oldStart, oldEnd, TextConstants.AutoColor);
                }

                if (newEnd > newStart)
                {
                    SetBackground(newStart, newEnd, cursorLine);
                }

                LastCursorLine = nextLine;
            }
            finally
            {
                doc.ApplyDisplayUpdates();
                try
                {
                    selection.SetRange(selectionStart, selectionEnd);
                }
                catch
                {
                    // 选区在极端情况下可能已越界，忽略即可。
                }

                doc.EndUndoGroup();
            }
        }
        catch
        {
            // 光标行底色失败不影响输入本身。
        }

        TomObjects.FlushLater();
    }

    private static (int Start, int End) LineBounds(string text, int lineIndex)
    {
        var start = 0;
        for (var line = 0; line < lineIndex; line++)
        {
            var next = text.IndexOf('\n', start);
            if (next < 0)
            {
                return (-1, -1);
            }

            start = next + 1;
        }

        var end = text.IndexOf('\n', start);
        return (start, end < 0 ? text.Length : end);
    }

    private static void SetBackground(int start, int end, Color color)
    {
        var range = EditorBridge.Document.GetRange(start, end);
        var format = range.CharacterFormat;
        format.BackgroundColor = color;
        range.CharacterFormat = format;
        TomObjects.Keep(range);
        TomObjects.Keep(format);
    }

    private static Color CursorLineColor(Palette palette)
    {
        // RichEdit 的字符背景色不走 alpha 混合：直接写带透明度的颜色会按原色实心绘制，
        // 因此光标行的“强调色 5%”底色先叠加到编辑区底色上，再以不透明色写入 TOM。
        var surface = BlendOver(Parse(palette.Panel), Parse(palette.Base));
        return BlendOver(Parse(palette.CursorLine), surface);
    }

    private sealed class Pass
    {
        private readonly RichEditTextDocument _doc;
        private readonly float _base;
        private readonly Color _text;
        private readonly Color _markup;
        private readonly Color _accent;
        private readonly Color _secondary;
        private readonly Color _cursorLine;

        public Pass(RichEditTextDocument doc, Palette palette)
        {
            _doc = doc;
            var defaultFormat = _doc.GetDefaultCharacterFormat();
            TomObjects.Keep(defaultFormat);
            _base = defaultFormat.Size;
            if (_base <= 0)
            {
                _base = (float)Metrics.EditorFontSize;
            }

            _text = Parse(palette.TextPrimary);
            _markup = Parse(palette.Markup);
            _accent = Parse(palette.Accent);
            _secondary = Parse(palette.TextSecondary);

            // RichEdit 的字符背景色不走 alpha 混合：直接写带透明度的颜色会按原色实心绘制，
            // 而且会铺满整行行框（含段后距），实色底在深色下会变成一块块醒目的“小黑块”。
            // 因此光标行的“强调色 5%”底色先按低透明度叠到编辑区底色上，再以不透明色写入 TOM；
            // 行内代码不铺背景，仅靠等宽字体与灰色反引号标记区分（见 Inline）。
            _cursorLine = CursorLineColor(palette);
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

            var selection = EditorBridge.SelectionRange;
            var selectionStart = selection.StartPosition;
            var selectionEnd = selection.EndPosition;

            _doc.BeginUndoGroup();
            _doc.BatchDisplayUpdates();
            try
            {
                Reset(text.Length);
                ApplyCursorLine(text, selectionStart);
                LastCursorLine = LineOf(text, selectionStart);
                ApplyBottomSpace(text);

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
                    selection.SetRange(selectionStart, selectionEnd);
                }
                catch
                {
                    // 选区在极端情况下可能已越界，忽略即可。
                }

                _doc.EndUndoGroup();
            }
        }

        /// <summary>
        /// RichEditBox 的 Padding 会收缩内部滚动视口，底边距不能拿来当文末留白，
        /// 否则正文会在控件底部上方被截断。滚动余量改为写在最后一段的段后距上：
        /// 每次着色先清掉旧末段（可能因插入/删除而移位）的余量，再给当前末段补上，
        /// 让最后一行可以滚到视口中部（打字机模式）。
        /// </summary>
        private void ApplyBottomSpace(string text)
        {
            try
            {
                var defaultParagraph = _doc.GetDefaultParagraphFormat();
                TomObjects.Keep(defaultParagraph);
                var normal = defaultParagraph.SpaceAfter;
                if (normal < 0)
                {
                    normal = 0;
                }

                var lastStart = text.LastIndexOf('\n') + 1;
                var prevStart = lastStart >= 2 ? text.LastIndexOf('\n', lastStart - 2) + 1 : 0;

                if (_paddedStart >= 0)
                {
                    SetSpaceAfter(_paddedStart, normal, text.Length);
                    var delta = text.Length - _paddedLength;
                    if (delta != 0)
                    {
                        SetSpaceAfter(_paddedStart + delta, normal, text.Length);
                    }
                }

                if (prevStart != lastStart)
                {
                    SetSpaceAfter(prevStart, normal, text.Length);
                }

                SetSpaceAfter(lastStart, (float)(Metrics.EditorBottomSpace * 72.0 / 96.0), text.Length);
                _paddedStart = lastStart;
                _paddedLength = text.Length;
            }
            catch
            {
                // 段后距失败不影响正文着色。
            }
        }

        private void SetSpaceAfter(int paragraphOffset, float points, int length)
        {
            var offset = Math.Clamp(paragraphOffset, 0, length);
            var range = _doc.GetRange(offset, offset);
            var format = range.ParagraphFormat;
            format.SpaceAfter = points;
            range.ParagraphFormat = format;
            TomObjects.Keep(range);
            TomObjects.Keep(format);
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
                        // 不写 BackgroundColor：RichEdit 的字符背景会铺满整行行框（含段后距），
                        // 在深色下形成醒目的大色块，行内代码仅靠等宽字体与灰色标记区分。
                        Format(offset + i + 1, offset + close, format =>
                        {
                            format.Name = Fonts.Code;
                            format.Size = _base * 0.92f;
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
            TomObjects.Keep(range);
            TomObjects.Keep(format);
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