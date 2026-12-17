using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace LinguaLite.Ui;

/// <summary>
/// 轻量 Markdown 渲染器（纯 WPF、零第三方依赖）：把译文里的 Markdown 排成一个 FlowDocument。
/// <para>支持：标题（ATX / Setext）、段落与硬换行、行内代码、围栏代码块、引用、有序/无序/嵌套列表、
/// 任务列表、表格（含对齐）、分割线、链接与自动链接、图片占位、加粗/斜体/删除线、反斜杠转义。</para>
/// <para>不追求 CommonMark 100% 合规——目标是把大模型输出的常见 Markdown 排版得好看；
/// 解析不了的行一律当普通段落，不会丢字。</para>
/// </summary>
public static class MarkdownView
{
    private const string MonoFont = "Cascadia Mono, Consolas, Courier New, monospace";

    private static readonly Regex HeadingRegex = new(@"^\s{0,3}(#{1,6})(?:\s+(.*?))?\s*$", RegexOptions.Compiled);
    private static readonly Regex ListMarkerRegex = new(@"^(\s*)([-*+]|\d{1,9}[.)])[ \t]+(.*)$", RegexOptions.Compiled);

    private const string Escapable = "\\`*_{}[]()<>#+-.!|~";

    private static readonly Brush CodeBackground = Theme.FieldBg;
    private static readonly FontFamily MonoFamily = new(MonoFont);

    public static FlowDocument Render(string markdown, double fontSize = 15)
    {
        var doc = new FlowDocument
        {
            FontFamily = Theme.TextFont,
            FontSize = fontSize,
            Foreground = Theme.TextPrimary,
            PagePadding = new Thickness(0),
            TextAlignment = TextAlignment.Left,
        };

        if (string.IsNullOrWhiteSpace(markdown)) return doc;

        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        // 不像 Markdown 的普通译文按原样显示：保留换行，不把单个换行吞成空格
        if (!LooksLikeMarkdown(markdown))
        {
            AddPlainText(doc.Blocks, lines, fontSize);
            return doc;
        }

        AddBlocks(doc.Blocks, lines, fontSize);
        return doc;
    }

    /// <summary>粗判一段文字是不是 Markdown（给「要不要提示用户点预览」用，不做严格校验）。</summary>
    public static bool LooksLikeMarkdown(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return Regex.IsMatch(text, @"(?m)^\s{0,3}(#{1,6}\s|[-*+]\s|\d+[.)]\s|>\s|```|~~~)")
               || Regex.IsMatch(text, @"(?m)^(=+|-+)\s*$")
               || Regex.IsMatch(text, @"(\*\*|__)[^\s*_].+?(\*\*|__)")
               || Regex.IsMatch(text, @"`[^`\n]+`")
               || Regex.IsMatch(text, @"!?\[[^\]]+\]\([^)]+\)")
               || Regex.IsMatch(text, @"(?m)^\s*\|.*\|\s*$");
    }

    public static Uri? SafeUri(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeMailto)
            return null;
        return uri;
    }

    private static void OpenExternal(string url)
    {
        try
        {
            if (SafeUri(url) is null) return;
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch
        {
            // 打不开浏览器不算错误，译文还在
        }
    }

    // ---------------------------------------------------------------- 块级

    /// <summary>普通文本（不是 Markdown）：按原样逐行排版，空行分段，保留用户/模型的每一个换行。</summary>
    private static void AddPlainText(BlockCollection blocks, string[] lines, double fontSize)
    {
        Paragraph? current = null;

        foreach (var raw in lines)
        {
            if (raw.Trim().Length == 0)
            {
                if (current is not null) { blocks.Add(current); current = null; }
                continue;
            }

            if (current is null)
            {
                current = new Paragraph { Margin = new Thickness(0, 0, 0, 10), LineHeight = Math.Round(fontSize * 1.6) };
            }
            else
            {
                current.Inlines.Add(new LineBreak());
            }

            current.Inlines.Add(new Run(raw.TrimEnd()));
        }

        if (current is not null) blocks.Add(current);
    }

    private static void AddBlocks(BlockCollection blocks, string[] lines, double fontSize, int depth = 0)
    {
        int i = 0;
        while (i < lines.Length)
        {
            string raw = lines[i];
            string trimmed = raw.Trim();
            if (trimmed.Length == 0) { i++; continue; }

            // 围栏代码块
            if (TryFence(trimmed, out char fenceChar, out int fenceLen))
            {
                var code = new List<string>();
                i++;
                while (i < lines.Length)
                {
                    string t = lines[i].TrimStart();
                    if (IsClosingFence(t, fenceChar, fenceLen)) { i++; break; }
                    code.Add(lines[i]);
                    i++;
                }
                AddCodeBlock(blocks, code, fontSize);
                continue;
            }

            // ATX 标题
            var heading = HeadingRegex.Match(raw);
            if (heading.Success)
            {
                int level = heading.Groups[1].Value.Length;
                string text = heading.Groups[2].Success ? heading.Groups[2].Value.Trim() : "";
                text = Regex.Replace(text, @"\s+#+\s*$", "").Trim();
                AddHeading(blocks, level, text, fontSize);
                i++;
                continue;
            }

            // 分割线
            if (IsHr(trimmed))
            {
                blocks.Add(HorizontalRule());
                i++;
                continue;
            }

            // 引用
            if (trimmed.StartsWith(">"))
            {
                var inner = new List<string>();
                while (i < lines.Length)
                {
                    string l = lines[i];
                    string lt = l.TrimStart();
                    if (lt.StartsWith(">"))
                    {
                        string rest = lt.Length > 1 ? lt[1..] : "";
                        if (rest.StartsWith(" ")) rest = rest[1..];
                        inner.Add(rest);
                        i++;
                    }
                    else if (lt.Length == 0) break;
                    else if (inner.Count > 0 && !IsBlockStart(lines, i)) { inner.Add(l); i++; }
                    else break;
                }

                var section = new Section
                {
                    BorderBrush = Theme.Line,
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(12, 2, 0, 2),
                    Margin = new Thickness(0, 4, 0, 10),
                    Foreground = Theme.TextSecondary,
                };
                AddBlocks(section.Blocks, inner.ToArray(), fontSize, depth);
                if (section.Blocks.Count > 0) blocks.Add(section);
                continue;
            }

            // 表格
            if (trimmed.Contains('|') && i + 1 < lines.Length && IsTableSeparator(lines[i + 1]))
            {
                i = AddTable(blocks, lines, i, fontSize);
                continue;
            }

            // 列表
            if (ListMarkerRegex.IsMatch(raw) && TryParseList(lines, ref i, blocks, fontSize, depth)) continue;

            // 段落（含 Setext 标题）
            var paraLines = new List<string>();
            bool setext = false;
            int setextLevel = 0;
            while (i < lines.Length)
            {
                string l = lines[i];
                if (l.Trim().Length == 0) break;

                if (paraLines.Count > 0)
                {
                    string lt = l.Trim();
                    if (Regex.IsMatch(lt, @"^=+\s*$")) { setext = true; setextLevel = 1; i++; break; }
                    if (Regex.IsMatch(lt, @"^-+\s*$")) { setext = true; setextLevel = 2; i++; break; }
                    if (IsBlockStart(lines, i)) break;
                }

                paraLines.Add(l);
                i++;
            }

            if (setext && paraLines.Count > 0)
                AddHeading(blocks, setextLevel, string.Join(" ", paraLines.Select(x => x.Trim())), fontSize);
            else if (paraLines.Count > 0)
                AddParagraph(blocks, paraLines, fontSize, compact: depth > 0);
        }
    }

    private static bool IsBlockStart(string[] lines, int i)
    {
        string t = lines[i].TrimStart();
        if (t.Length == 0) return false;
        if (t.StartsWith("```") || t.StartsWith("~~~")) return true;
        if (Regex.IsMatch(t, @"^#{1,6}(\s|$)")) return true;
        if (t.StartsWith(">")) return true;
        if (IsHr(t.Trim())) return true;
        if (ListMarkerRegex.IsMatch(lines[i])) return true;
        if (i + 1 < lines.Length && t.Contains('|') && IsTableSeparator(lines[i + 1])) return true;
        return false;
    }

    private static bool IsHr(string trimmed)
        => Regex.IsMatch(trimmed, @"^(?:-\s*){3,}$|^(?:\*\s*){3,}$|^(?:_\s*){3,}$");

    private static bool TryFence(string trimmed, out char ch, out int len)
    {
        ch = '\0';
        len = 0;
        if (trimmed.Length < 3) return false;

        char c = trimmed[0];
        if (c != '`' && c != '~') return false;

        int n = 0;
        while (n < trimmed.Length && trimmed[n] == c) n++;
        if (n < 3) return false;
        if (c == '`' && trimmed[n..].Contains('`')) return false;

        ch = c;
        len = n;
        return true;
    }

    private static bool IsClosingFence(string trimmed, char ch, int len)
    {
        int n = 0;
        while (n < trimmed.Length && trimmed[n] == ch) n++;
        return n >= len && trimmed[n..].Trim().Length == 0;
    }

    private static void AddHeading(BlockCollection blocks, int level, string text, double fontSize)
    {
        double[] scale = { 1.8, 1.5, 1.28, 1.14, 1.06, 1.0 };
        double size = Math.Round(fontSize * scale[Math.Clamp(level - 1, 0, 5)], 1);

        var para = new Paragraph
        {
            FontSize = size,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, level <= 2 ? 14 : 10, 0, level <= 2 ? 8 : 5),
            LineHeight = Math.Round(size * 1.45),
        };

        if (level <= 2)
        {
            para.BorderBrush = Theme.Line;
            para.BorderThickness = new Thickness(0, 0, 0, 1);
            para.Padding = new Thickness(0, 0, 0, 4);
        }

        AddInlines(para.Inlines, text, size);
        blocks.Add(para);
    }

    private static void AddParagraph(BlockCollection blocks, List<string> lines, double fontSize, bool compact = false)
    {
        var para = new Paragraph
        {
            // 列表里的段落用紧凑间距，不然每一项之间会空出一大截
            Margin = new Thickness(0, 0, 0, compact ? 2 : 10),
            LineHeight = Math.Round(fontSize * (compact ? 1.5 : 1.6)),
        };

        for (int idx = 0; idx < lines.Count; idx++)
        {
            string raw = lines[idx];
            bool hardBreak = raw.EndsWith("  ", StringComparison.Ordinal) || raw.EndsWith("\\", StringComparison.Ordinal);
            string line = hardBreak && raw.EndsWith("\\", StringComparison.Ordinal) ? raw[..^1] : raw;
            line = line.Trim();
            if (line.Length == 0) continue;

            AddInlines(para.Inlines, line, fontSize);

            if (idx < lines.Count - 1)
            {
                if (hardBreak) { para.Inlines.Add(new LineBreak()); continue; }

                string next = lines[idx + 1].Trim();
                if (next.Length == 0) continue;

                // 软换行：中文之间不补空格，西文之间补一个空格
                char last = line[^1];
                char first = next[0];
                if (!IsCjk(last) && !IsCjk(first)) para.Inlines.Add(new Run(" "));
            }
        }

        blocks.Add(para);
    }

    private static Block HorizontalRule() => new BlockUIContainer(new Border
    {
        Height = 1,
        Background = Theme.Line,
        Margin = new Thickness(0, 8, 0, 8),
    });

    private static void AddCodeBlock(BlockCollection blocks, List<string> codeLines, double fontSize)
    {
        double codeSize = Math.Max(11, fontSize - 2.5);

        var section = new Section
        {
            Background = CodeBackground,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 4, 0, 12),
            FontFamily = MonoFamily,
            FontSize = codeSize,
        };

        var para = new Paragraph
        {
            Margin = new Thickness(0),
            LineHeight = Math.Round(codeSize * 1.55),
        };

        for (int i = 0; i < codeLines.Count; i++)
        {
            if (i > 0) para.Inlines.Add(new LineBreak());
            para.Inlines.Add(new Run(ExpandTabs(codeLines[i], 4)));
        }

        section.Blocks.Add(para);
        blocks.Add(section);
    }

    private static string ExpandTabs(string line, int width)
    {
        if (!line.Contains('\t')) return line;
        var sb = new StringBuilder();
        int col = 0;
        foreach (char ch in line)
        {
            if (ch == '\t')
            {
                int pad = width - (col % width);
                sb.Append(' ', pad);
                col += pad;
            }
            else
            {
                sb.Append(ch);
                col++;
            }
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- 列表

    private static readonly Regex TaskRegex = new(@"^\[([ xX])\]\s+(.*)$", RegexOptions.Compiled);

    private static bool TryParseList(string[] lines, ref int i, BlockCollection blocks, double fontSize, int depth)
    {
        var first = ListMarkerRegex.Match(lines[i]);
        if (!first.Success) return false;

        int baseIndent = IndentWidth(first.Groups[1].Value);
        bool ordered = char.IsDigit(first.Groups[2].Value[0]);
        string firstMarker = first.Groups[2].Value;
        int contentIndent = baseIndent + firstMarker.Length + 1;

        var list = new List
        {
            MarkerStyle = ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Margin = depth == 0 ? new Thickness(0, 2, 0, 10) : new Thickness(0, 2, 0, 2),
        };
        bool hasTaskItem = false;

        if (ordered && int.TryParse(firstMarker.TrimEnd('.', ')'), out int startNumber) && startNumber > 1)
            list.StartIndex = startNumber;

        while (i < lines.Length)
        {
            var m = ListMarkerRegex.Match(lines[i]);
            if (!m.Success) break;
            if (IndentWidth(m.Groups[1].Value) != baseIndent) break;
            if (char.IsDigit(m.Groups[2].Value[0]) != ordered) break;

            string firstText = m.Groups[3].Value;
            var task = TaskRegex.Match(firstText);
            if (task.Success)
            {
                hasTaskItem = true;
                firstText = (task.Groups[1].Value == " " ? "☐ " : "☑ ") + task.Groups[2].Value;
            }

            var itemLines = new List<string> { firstText };
            i++;

            while (i < lines.Length)
            {
                string l = lines[i];

                if (l.Trim().Length == 0)
                {
                    int k = i;
                    while (k < lines.Length && lines[k].Trim().Length == 0) k++;
                    if (k >= lines.Length) { i = k; break; }

                    var nextMarker = ListMarkerRegex.Match(lines[k]);
                    int nextIndent = IndentWidth(LeadingSpaces(lines[k]));
                    if (nextMarker.Success && nextIndent == baseIndent && char.IsDigit(nextMarker.Groups[2].Value[0]) == ordered)
                    {
                        i = k;
                        break;
                    }
                    if (nextIndent > baseIndent) { itemLines.Add(""); i = k; continue; }

                    i = k;
                    break;
                }

                int indent = IndentWidth(LeadingSpaces(l));
                if (indent <= baseIndent) break;

                itemLines.Add(StripIndent(l, Math.Min(indent, contentIndent)));
                i++;
            }

            var item = new ListItem();
            AddBlocks(item.Blocks, itemLines.ToArray(), fontSize, depth + 1);
            list.ListItems.Add(item);
        }

        // 任务列表不要圆点：前面已经有 ☐ / ☑ 了
        if (hasTaskItem) list.MarkerStyle = TextMarkerStyle.None;

        if (list.ListItems.Count > 0) blocks.Add(list);
        return true;
    }

    private static string LeadingSpaces(string line)
    {
        int n = 0;
        while (n < line.Length && (line[n] == ' ' || line[n] == '\t')) n++;
        return line[..n];
    }

    private static int IndentWidth(string whitespace)
    {
        int width = 0;
        foreach (char ch in whitespace) width += ch == '\t' ? 4 : 1;
        return width;
    }

    private static string StripIndent(string line, int columns)
    {
        int consumed = 0, pos = 0;
        while (pos < line.Length && consumed < columns)
        {
            if (line[pos] == ' ') { consumed++; pos++; }
            else if (line[pos] == '\t') { consumed += 4; pos++; }
            else break;
        }
        return line[pos..];
    }

    // ---------------------------------------------------------------- 表格

    private static bool IsTableSeparator(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || !line.Contains('|')) return false;
        foreach (var cell in SplitRow(line))
            if (!Regex.IsMatch(cell.Trim(), @"^:?-{1,}:?$")) return false;
        return true;
    }

    private static List<string> SplitRow(string line)
    {
        var cells = new List<string>();
        var sb = new StringBuilder();
        string s = line.Trim();

        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\\' && i + 1 < s.Length && s[i + 1] == '|') { sb.Append('|'); i++; continue; }
            if (c == '|') { cells.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(c);
        }
        cells.Add(sb.ToString());

        // 去掉行首/行尾竖线切出来的空壳
        if (s.StartsWith("|")) cells.RemoveAt(0);
        if (s.EndsWith("|") && cells.Count > 0) cells.RemoveAt(cells.Count - 1);
        return cells;
    }

    private static int AddTable(BlockCollection blocks, string[] lines, int start, double fontSize)
    {
        var header = SplitRow(lines[start]).Select(c => c.Trim()).ToList();
        var separators = SplitRow(lines[start + 1]).Select(c => c.Trim()).ToList();

        var alignments = new List<string>();
        foreach (var sep in separators)
        {
            bool left = sep.StartsWith(":");
            bool right = sep.EndsWith(":");
            alignments.Add(left && right ? "center" : right ? "right" : "left");
        }

        int columns = Math.Max(header.Count, alignments.Count);
        while (header.Count < columns) header.Add("");
        while (alignments.Count < columns) alignments.Add("left");

        var rows = new List<List<string>>();
        int k = start + 2;
        for (; k < lines.Length; k++)
        {
            string l = lines[k];
            if (l.Trim().Length == 0 || !l.Contains('|')) break;

            var cells = SplitRow(l).Select(c => c.Trim()).ToList();
            while (cells.Count < columns) cells.Add("");
            if (cells.Count > columns) cells = cells.Take(columns).ToList();
            rows.Add(cells);
        }

        var table = new Table
        {
            CellSpacing = 0,
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 4, 0, 12),
        };

        for (int c = 0; c < columns; c++) table.Columns.Add(new TableColumn());

        var group = new TableRowGroup();

        var headRow = new TableRow();
        for (int c = 0; c < columns; c++) headRow.Cells.Add(MakeCell(header[c], alignments[c], fontSize, isHeader: true));
        group.Rows.Add(headRow);

        foreach (var row in rows)
        {
            var tr = new TableRow();
            for (int c = 0; c < columns; c++) tr.Cells.Add(MakeCell(row[c], alignments[c], fontSize, isHeader: false));
            group.Rows.Add(tr);
        }

        table.RowGroups.Add(group);
        blocks.Add(table);
        return k;
    }

    private static TableCell MakeCell(string text, string alignment, double fontSize, bool isHeader)
    {
        double size = Math.Max(11, fontSize - 0.5);
        var para = new Paragraph
        {
            Margin = new Thickness(0),
            FontSize = size,
            FontWeight = isHeader ? FontWeights.SemiBold : FontWeights.Normal,
            LineHeight = Math.Round(size * 1.5),
        };
        AddInlines(para.Inlines, text, size);

        var cell = new TableCell
        {
            Padding = new Thickness(8, 5, 8, 5),
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 0, 1, 1),
            Background = isHeader ? Theme.FieldBg : null,
            TextAlignment = alignment switch
            {
                "center" => TextAlignment.Center,
                "right" => TextAlignment.Right,
                _ => TextAlignment.Left,
            },
        };
        cell.Blocks.Add(para);
        return cell;
    }

    // ---------------------------------------------------------------- 行内

    private static void AddInlines(InlineCollection target, string text, double fontSize, bool allowLinks = true)
    {
        var literal = new StringBuilder();
        int i = 0;

        while (i < text.Length)
        {
            char c = text[i];

            if (c == '\\' && i + 1 < text.Length && Escapable.Contains(text[i + 1]))
            {
                literal.Append(text[i + 1]);
                i += 2;
                continue;
            }

            if (c == '`')
            {
                int run = CountRun(text, i, '`');
                int close = FindBacktickClose(text, i + run, run);
                if (close > i)
                {
                    FlushLiteral(target, literal);
                    string code = text[(i + run)..close];
                    if (code.Length >= 2 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0) code = code[1..^1];
                    target.Add(MakeCodeSpan(code, fontSize));
                    i = close + run;
                    continue;
                }
            }

            if (c == '!' && i + 1 < text.Length && text[i + 1] == '[' && TryParseLink(text, i + 1, out var alt, out _, out var imageAfter))
            {
                FlushLiteral(target, literal);
                target.Add(MakeImageInline(alt));
                i = imageAfter;
                continue;
            }

            if (allowLinks && c == '[' && TryParseLink(text, i, out var label, out var url, out var after))
            {
                FlushLiteral(target, literal);
                target.Add(MakeLink(label, url, fontSize));
                i = after;
                continue;
            }

            if (allowLinks && c == '<')
            {
                int close = text.IndexOf('>', i + 1);
                if (close > i + 1)
                {
                    string inside = text[(i + 1)..close];
                    if (IsAutoLink(inside))
                    {
                        FlushLiteral(target, literal);
                        string shown = inside.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? inside[7..] : inside;
                        target.Add(MakeLink(shown, inside, fontSize));
                        i = close + 1;
                        continue;
                    }
                }
            }

            if ((c == '*' || c == '_') && IsEmphasisOpen(text, i))
            {
                int run = CountRun(text, i, c);
                int use = run >= 3 ? 3 : run >= 2 ? 2 : 1;
                string marker = new string(c, use);
                int close = FindEmphasisClose(text, i + use, marker);

                if (close > i)
                {
                    FlushLiteral(target, literal);
                    string inner = text[(i + use)..close];
                    var span = new Span();
                    if (use >= 2) span.FontWeight = FontWeights.Bold;
                    if (use == 1 || use == 3) span.FontStyle = FontStyles.Italic;
                    AddInlines(span.Inlines, inner, fontSize);
                    target.Add(span);
                    i = close + use;
                    continue;
                }
            }

            if (allowLinks && (c == 'h' || c == 'H') && IsUrlStart(text, i))
            {
                int end = i;
                while (end < text.Length && !char.IsWhiteSpace(text[end]) && "<>()（）[]{}，。；、".IndexOf(text[end]) < 0) end++;
                while (end > i && ".,;:!?、。".IndexOf(text[end - 1]) >= 0) end--;

                if (end > i + 8)
                {
                    string bare = text[i..end];
                    if (SafeUri(bare) is not null)
                    {
                        FlushLiteral(target, literal);
                        target.Add(MakeLink(bare, bare, fontSize));
                        i = end;
                        continue;
                    }
                }
            }

            if (c == '~' && i + 1 < text.Length && text[i + 1] == '~')
            {
                int close = text.IndexOf("~~", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    FlushLiteral(target, literal);
                    var span = new Span { TextDecorations = TextDecorations.Strikethrough };
                    AddInlines(span.Inlines, text[(i + 2)..close], fontSize);
                    target.Add(span);
                    i = close + 2;
                    continue;
                }
            }

            literal.Append(c);
            i++;
        }

        FlushLiteral(target, literal);
    }

    private static void FlushLiteral(InlineCollection target, StringBuilder literal)
    {
        if (literal.Length == 0) return;

        string text = literal.ToString();
        literal.Clear();
        if (text.Contains('&')) text = WebUtility.HtmlDecode(text);
        target.Add(new Run(text));
    }

    private static Run MakeCodeSpan(string code, double fontSize) => new(code)
    {
        FontFamily = MonoFamily,
        FontSize = Math.Max(11, fontSize - 1.5),
        Background = CodeBackground,
        Foreground = Theme.AccentText,
    };

    private static Inline MakeImageInline(string alt)
    {
        alt = alt.Trim();
        string label = alt.Length == 0 ? "［图片］" : $"［图片：{alt}］";
        return new Run(label) { Foreground = Theme.TextMuted, FontStyle = FontStyles.Italic };
    }

    private static Inline MakeLink(string label, string url, double fontSize)
    {
        var uri = SafeUri(url);
        if (uri is null)
        {
            var span = new Span();
            AddInlines(span.Inlines, label, fontSize, allowLinks: false);
            return span;
        }

        var link = new Hyperlink
        {
            NavigateUri = uri,
            Foreground = Theme.AccentText,
            TextDecorations = TextDecorations.Underline,
            ToolTip = url,
            Cursor = Cursors.Hand,
        };
        link.RequestNavigate += (_, e) =>
        {
            e.Handled = true;
            OpenExternal(url);
        };
        AddInlines(link.Inlines, label, fontSize, allowLinks: false);
        return link;
    }

    private static int CountRun(string text, int start, char c)
    {
        int n = 0;
        while (start + n < text.Length && text[start + n] == c) n++;
        return n;
    }

    private static int FindBacktickClose(string text, int from, int run)
    {
        int i = from;
        while (i < text.Length)
        {
            if (text[i] != '`') { i++; continue; }
            int n = 0;
            while (i + n < text.Length && text[i + n] == '`') n++;
            if (n == run && i > from) return i;
            i += n;
        }
        return -1;
    }

    private static bool IsEmphasisOpen(string s, int i)
    {
        char c = s[i];
        if (i + 1 >= s.Length) return false;
        if (char.IsWhiteSpace(s[i + 1])) return false;
        if (c == '_' && i > 0 && char.IsLetterOrDigit(s[i - 1])) return false;
        return true;
    }

    private static int FindEmphasisClose(string s, int from, string marker)
    {
        for (int i = from; i <= s.Length - marker.Length; i++)
        {
            if (s[i] != marker[0]) continue;
            if (string.CompareOrdinal(s, i, marker, 0, marker.Length) != 0) continue;
            if (i == from) continue;
            if (char.IsWhiteSpace(s[i - 1])) continue;

            if (marker.Length == 1)
            {
                if (i > 0 && s[i - 1] == marker[0]) continue;
                if (i + 1 < s.Length && s[i + 1] == marker[0]) continue;
            }

            return i;
        }
        return -1;
    }

    private static bool IsUrlStart(string text, int i)
        => text.AsSpan(i).StartsWith("http://", StringComparison.OrdinalIgnoreCase)
           || text.AsSpan(i).StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    private static bool IsAutoLink(string inside)    {
        if (string.IsNullOrWhiteSpace(inside) || inside.Contains(' ')) return false;
        if (inside.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            inside.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            inside.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            return true;
        return Regex.IsMatch(inside, @"^[\w.+-]+@[\w-]+(\.[\w-]+)+$");
    }

    private static bool TryParseLink(string s, int open, out string label, out string url, out int after)
    {
        label = "";
        url = "";
        after = open;

        int depth = 0;
        int closeBracket = -1;
        for (int i = open; i < s.Length; i++)
        {
            char ch = s[i];
            if (ch == '\\') { i++; continue; }
            if (ch == '[') depth++;
            else if (ch == ']')
            {
                depth--;
                if (depth == 0) { closeBracket = i; break; }
            }
        }

        if (closeBracket < 0 || closeBracket + 1 >= s.Length || s[closeBracket + 1] != '(') return false;

        int j = closeBracket + 2;
        int paren = 1;
        int end = -1;
        bool inAngle = false;

        for (; j < s.Length; j++)
        {
            char ch = s[j];
            if (ch == '\\') { j++; continue; }
            if (ch == '<' && paren == 1) { inAngle = true; continue; }
            if (ch == '>' && inAngle) { inAngle = false; continue; }
            if (inAngle) continue;
            if (ch == '(') paren++;
            else if (ch == ')')
            {
                paren--;
                if (paren == 0) { end = j; break; }
            }
        }

        if (end < 0) return false;

        label = s[(open + 1)..closeBracket];
        string destination = s[(closeBracket + 2)..end].Trim();

        if (destination.StartsWith("<"))
        {
            int gt = destination.IndexOf('>');
            if (gt < 0) return false;
            url = destination[1..gt];
        }
        else
        {
            int space = destination.IndexOfAny(new[] { ' ', '\t' });
            url = space > 0 ? destination[..space] : destination;
        }

        after = end + 1;
        return url.Length > 0;
    }

    private static bool IsCjk(char ch) => ch >= 0x2E80;
}
