using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace DataSheetMaker
{
    /// <summary>
    /// Renders the datasheet Markdown to a PDF with PDFsharp.
    /// Supports: # title, ## / ### headings, paragraphs, bullet and numbered lists (nested),
    /// tables, **bold**, *italic*, `code`, [links](url), horizontal rules and > quotes.
    /// A "References" section is skipped.
    /// </summary>
    public class MarkdownPdfExporter
    {
        // ---------- layout constants ----------
        private const double Margin = 40;
        private const double BodySize = 10;
        private const double TableSize = 9;
        private const double ListIndent = 14;      // indent per list level
        private const double MarkerWidth = 12;     // space reserved for "•" / "1."
        private const double CellPadX = 5;
        private const double CellPadY = 3;
        private const double MaxImageHeight = 180;

        private static readonly XPdfFontOptions FontOptions = new XPdfFontOptions(PdfFontEncoding.Unicode);
        private static readonly XColor TextColor = XColor.FromArgb(30, 30, 30);
        private static readonly XColor RuleColor = XColor.FromArgb(60, 60, 60);
        private static readonly XColor GridColor = XColor.FromArgb(170, 170, 170);
        private static readonly XColor HeaderFill = XColor.FromArgb(232, 232, 232);
        private static readonly XColor StripeFill = XColor.FromArgb(247, 247, 247);

        private readonly XBrush _textBrush = new XSolidBrush(TextColor);
        private readonly XPen _rulePen = new XPen(RuleColor, 0.8);
        private readonly XPen _gridPen = new XPen(GridColor, 0.5);

        private PdfDocument _doc = null!;
        private PdfPage _page = null!;
        private XGraphics _gfx = null!;
        private double _y;

        private double ContentWidth => _page.Width.Point - 2 * Margin;
        private double Bottom => _page.Height.Point - Margin;

        // ===================== PUBLIC =====================

        public void Export(string markdown, string? imagePath, string pdfPath)
        {
            _doc = new PdfDocument();
            _doc.Info.Title = "Product Datasheet";
            _page = _doc.AddPage();
            _gfx = XGraphics.FromPdfPage(_page);
            _y = Margin;

            try
            {
                string[] lines = (markdown ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

                // Title = first "# " line; everything before it is ignored (usually empty).
                string title = "Datasheet";
                int start = 0;
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("# "))
                    {
                        title = StripInline(t.Substring(2).Trim());
                        start = i + 1;
                        break;
                    }
                }

                DrawTitle(title);
                DrawImage(imagePath);
                RenderBody(lines, start);
            }
            finally
            {
                _gfx.Dispose();
            }

            _doc.Save(pdfPath);
            _doc.Close();
        }

        // ===================== BLOCKS =====================

        private static readonly Regex HrRegex = new Regex(@"^(\*\s*){3,}$|^(-\s*){3,}$|^(_\s*){3,}$");
        private static readonly Regex BulletRegex = new Regex(@"^([-*+])\s+(.*)$");
        private static readonly Regex NumberRegex = new Regex(@"^(\d{1,3})[.)]\s+(.*)$");
        private static readonly Regex TableSepRegex = new Regex(@"^\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?$");

        private void RenderBody(string[] lines, int start)
        {
            bool skippingReferences = false;
            var listIndents = new List<int>();   // indent (in spaces) of each open list level
            bool lastWasBlank = false;

            for (int i = start; i < lines.Length; i++)
            {
                string raw = lines[i].TrimEnd();
                string text = raw.Trim();

                if (text.Length == 0)
                {
                    if (!skippingReferences && !lastWasBlank)
                        _y += BodySize * 0.5;
                    lastWasBlank = true;
                    continue;
                }
                lastWasBlank = false;

                // ---- headings ----
                if (text.StartsWith("#"))
                {
                    int level = text.TakeWhile(c => c == '#').Count();
                    string headerText = StripInline(text.Substring(level).Trim());

                    skippingReferences = headerText.Equals("References", StringComparison.OrdinalIgnoreCase) ||
                                         headerText.Equals("Reference", StringComparison.OrdinalIgnoreCase);
                    if (skippingReferences) continue;

                    listIndents.Clear();
                    DrawHeading(headerText, level <= 2);
                    continue;
                }

                if (skippingReferences) continue;

                // ---- table: this line and the next one is a |---| separator ----
                if (text.StartsWith("|") && i + 1 < lines.Length && TableSepRegex.IsMatch(lines[i + 1].Trim()))
                {
                    var rows = new List<List<string>> { SplitTableRow(text) };
                    int j = i + 2;
                    while (j < lines.Length && lines[j].Trim().StartsWith("|"))
                    {
                        rows.Add(SplitTableRow(lines[j].Trim()));
                        j++;
                    }
                    listIndents.Clear();
                    DrawTable(rows);
                    i = j - 1;
                    continue;
                }

                // ---- horizontal rule ----
                if (HrRegex.IsMatch(text))
                {
                    listIndents.Clear();
                    EnsureSpace(10);
                    _y += 4;
                    _gfx.DrawLine(_gridPen, Margin, _y, Margin + ContentWidth, _y);
                    _y += 6;
                    continue;
                }

                // ---- list items ----
                int indent = CountIndent(raw);
                var bullet = BulletRegex.Match(text);
                var number = NumberRegex.Match(text);
                if (bullet.Success || number.Success)
                {
                    while (listIndents.Count > 0 && indent < listIndents[^1]) listIndents.RemoveAt(listIndents.Count - 1);
                    if (listIndents.Count == 0 || indent > listIndents[^1]) listIndents.Add(indent);
                    int depth = Math.Min(listIndents.Count - 1, 4);

                    string marker = bullet.Success ? (depth % 2 == 0 ? "•" : "–") : number.Groups[1].Value + ".";
                    string itemText = bullet.Success ? bullet.Groups[2].Value : number.Groups[2].Value;
                    DrawListItem(marker, itemText, depth);
                    continue;
                }

                // ---- quote ----
                if (text.StartsWith(">"))
                {
                    listIndents.Clear();
                    DrawParagraph(text.TrimStart('>').Trim(), ListIndent, italic: true);
                    continue;
                }

                // ---- plain paragraph line ----
                // A line indented under a list item continues that item.
                double paraIndent = 0;
                if (listIndents.Count > 0 && indent > 0)
                    paraIndent = (listIndents.Count - 1) * ListIndent + MarkerWidth;
                else
                    listIndents.Clear();

                DrawParagraph(text, paraIndent, italic: false);
            }
        }

        private void DrawTitle(string title)
        {
            var fonts = new FontSet(16, boldBase: true);
            var lines = Layout(ParseInline(title), fonts, ContentWidth);
            double lh = fonts.LineHeight(_gfx);
            foreach (var line in lines)
            {
                DrawLine(line, Margin, _y, lh);
                _y += lh;
            }
            _y += 2;
            _gfx.DrawLine(new XPen(RuleColor, 1.2), Margin, _y, Margin + ContentWidth, _y);
            _y += 14;
        }

        private void DrawImage(string? imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
                return;

            using var img = XImage.FromFile(imagePath);
            double imgW = img.PixelWidth > 0 ? img.PixelWidth : ContentWidth;
            double imgH = img.PixelHeight > 0 ? img.PixelHeight : MaxImageHeight;

            double scale = MaxImageHeight / imgH;
            double drawW = imgW * scale;
            double drawH = imgH * scale;
            if (drawW > ContentWidth)
            {
                double ws = ContentWidth / drawW;
                drawW *= ws;
                drawH *= ws;
            }

            EnsureSpace(drawH + 20);
            double x = Margin + (ContentWidth - drawW) / 2.0;
            _gfx.DrawImage(img, x, _y, drawW, drawH);
            _y += drawH + 16;
        }

        private void DrawHeading(string text, bool major)
        {
            var fonts = new FontSet(major ? 12.5 : 10.5, boldBase: true);
            double lh = fonts.LineHeight(_gfx);
            var lines = Layout(ParseInline(text), fonts, ContentWidth);

            double before = major ? 10 : 6;
            // Keep the heading with at least two lines of what follows.
            EnsureSpace(before + lines.Count * lh + 4 + new FontSet(BodySize).LineHeight(_gfx) * 2);
            if (_y > Margin) _y += before;

            foreach (var line in lines)
            {
                DrawLine(line, Margin, _y, lh);
                _y += lh;
            }

            if (major)
            {
                _y += 1.5;
                _gfx.DrawLine(_rulePen, Margin, _y, Margin + ContentWidth, _y);
                _y += 6;
            }
            else
            {
                _y += 3;
            }
        }

        private void DrawParagraph(string text, double indent, bool italic)
        {
            var fonts = new FontSet(BodySize, italicBase: italic);
            double lh = fonts.LineHeight(_gfx);
            foreach (var line in Layout(ParseInline(text), fonts, ContentWidth - indent))
            {
                EnsureSpace(lh);
                DrawLine(line, Margin + indent, _y, lh);
                _y += lh;
            }
            _y += 1.5;
        }

        private void DrawListItem(string marker, string text, int depth)
        {
            var fonts = new FontSet(BodySize);
            double lh = fonts.LineHeight(_gfx);
            double markerX = Margin + depth * ListIndent;
            double textX = markerX + MarkerWidth + (marker.Length > 2 ? 6 : 0);
            var lines = Layout(ParseInline(text), fonts, Margin + ContentWidth - textX);

            for (int n = 0; n < lines.Count; n++)
            {
                EnsureSpace(lh);
                if (n == 0)
                    _gfx.DrawString(marker, fonts.Regular, _textBrush, new XRect(markerX, _y, MarkerWidth + 6, lh), XStringFormats.TopLeft);
                DrawLine(lines[n], textX, _y, lh);
                _y += lh;
            }
            _y += 1.5;
        }

        // ===================== TABLES =====================

        private static List<string> SplitTableRow(string line)
        {
            string t = line.Trim();
            if (t.StartsWith("|")) t = t.Substring(1);
            if (t.EndsWith("|") && !t.EndsWith("\\|")) t = t.Substring(0, t.Length - 1);

            // Split on pipes that are not escaped as \|
            var cells = new List<string>();
            var sb = new StringBuilder();
            for (int i = 0; i < t.Length; i++)
            {
                if (t[i] == '\\' && i + 1 < t.Length && t[i + 1] == '|') { sb.Append('|'); i++; }
                else if (t[i] == '|') { cells.Add(sb.ToString().Trim()); sb.Clear(); }
                else sb.Append(t[i]);
            }
            cells.Add(sb.ToString().Trim());
            return cells;
        }

        private void DrawTable(List<List<string>> rows)
        {
            int cols = rows.Max(r => r.Count);
            foreach (var r in rows) while (r.Count < cols) r.Add(string.Empty);

            var bodyFonts = new FontSet(TableSize);
            var headFonts = new FontSet(TableSize, boldBase: true);
            double lh = bodyFonts.LineHeight(_gfx);
            double width = ContentWidth;

            // Natural (unwrapped) width of each column.
            var natural = new double[cols];
            for (int c = 0; c < cols; c++)
            {
                foreach (var (r, idx) in rows.Select((r, idx) => (r, idx)))
                {
                    var f = idx == 0 ? headFonts : bodyFonts;
                    double w = ParseInline(r[c]).Sum(run => _gfx.MeasureString(run.Text, f.For(run)).Width) + 2 * CellPadX + 1;
                    natural[c] = Math.Max(natural[c], w);
                }
                natural[c] = Math.Max(natural[c], 30);
            }

            // Fit columns to page width: short columns keep their size, long ones share what's left.
            var widths = new double[cols];
            double fair = width / cols;
            double used = 0;
            var flexible = new List<int>();
            for (int c = 0; c < cols; c++)
            {
                if (natural[c] <= fair) { widths[c] = natural[c]; used += natural[c]; }
                else flexible.Add(c);
            }
            if (flexible.Count > 0)
            {
                double remaining = width - used;
                double flexNatural = flexible.Sum(c => natural[c]);
                foreach (int c in flexible)
                    widths[c] = Math.Min(natural[c], remaining * natural[c] / flexNatural);
            }
            // Stretch to full width so tables line up with the heading rules.
            double total = widths.Sum();
            for (int c = 0; c < cols; c++) widths[c] *= width / total;

            _y += 2;
            for (int r = 0; r < rows.Count; r++)
            {
                bool isHeader = r == 0;
                var fonts = isHeader ? headFonts : bodyFonts;
                var cellLines = new List<List<Line>>();
                for (int c = 0; c < cols; c++)
                    cellLines.Add(Layout(ParseInline(rows[r][c]), fonts, widths[c] - 2 * CellPadX));
                double rowH = cellLines.Max(l => Math.Max(1, l.Count)) * lh + 2 * CellPadY;

                if (_y + rowH > Bottom)
                {
                    NewPage();
                    if (!isHeader) DrawTableRow(rows[0], widths, headFonts, lh, isHeader: true, stripe: false);
                }
                DrawTableRow(rows[r], widths, fonts, lh, isHeader, stripe: !isHeader && r % 2 == 0, cellLines, rowH);
            }
            _y += 6;
        }

        private void DrawTableRow(List<string> cells, double[] widths, FontSet fonts, double lh, bool isHeader, bool stripe,
                                  List<List<Line>>? cellLines = null, double rowH = 0)
        {
            if (cellLines == null)
            {
                cellLines = cells.Select((t, c) => Layout(ParseInline(t), fonts, widths[c] - 2 * CellPadX)).ToList();
                rowH = cellLines.Max(l => Math.Max(1, l.Count)) * lh + 2 * CellPadY;
            }

            double x = Margin;
            for (int c = 0; c < widths.Length; c++)
            {
                var rect = new XRect(x, _y, widths[c], rowH);
                if (isHeader) _gfx.DrawRectangle(new XSolidBrush(HeaderFill), rect);
                else if (stripe) _gfx.DrawRectangle(new XSolidBrush(StripeFill), rect);
                _gfx.DrawRectangle(_gridPen, rect);

                double ty = _y + CellPadY;
                foreach (var line in cellLines[c])
                {
                    DrawLine(line, x + CellPadX, ty, lh);
                    ty += lh;
                }
                x += widths[c];
            }
            _y += rowH;
        }

        // ===================== INLINE TEXT =====================

        private record Run(string Text, bool Bold, bool Italic, bool Code);
        private record Seg(string Text, XFont Font, double Width);
        private class Line : List<Seg> { }

        private class FontSet
        {
            public XFont Regular, Bold, Italic, BoldItalic, Code;
            private readonly bool _boldBase, _italicBase;

            public FontSet(double size, bool boldBase = false, bool italicBase = false)
            {
                _boldBase = boldBase;
                _italicBase = italicBase;
                Regular = new XFont("Arial", size, XFontStyle.Regular, FontOptions);
                Bold = new XFont("Arial", size, XFontStyle.Bold, FontOptions);
                Italic = new XFont("Arial", size, XFontStyle.Italic, FontOptions);
                BoldItalic = new XFont("Arial", size, XFontStyle.BoldItalic, FontOptions);
                Code = new XFont("Courier New", size, XFontStyle.Regular, FontOptions);
            }

            public XFont For(Run r)
            {
                if (r.Code) return Code;
                bool b = r.Bold || _boldBase, i = r.Italic || _italicBase;
                return b && i ? BoldItalic : b ? Bold : i ? Italic : Regular;
            }

            public double LineHeight(XGraphics g) => g.MeasureString("Ag", Regular).Height * 1.12;
        }

        /// <summary>Removes Markdown inline markers, leaving plain text.</summary>
        private static string StripInline(string text) => string.Concat(ParseInline(text).Select(r => r.Text));

        /// <summary>Splits text into runs for **bold**, __bold__, *italic*, `code` and [link](url) (link text kept).</summary>
        private static List<Run> ParseInline(string text)
        {
            var runs = new List<Run>();
            var sb = new StringBuilder();
            bool bold = false, italic = false;

            void Flush()
            {
                if (sb.Length > 0) runs.Add(new Run(sb.ToString(), bold, italic, false));
                sb.Clear();
            }

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];

                // backslash escape: \* \_ \` \| \[ etc.
                if (ch == '\\' && i + 1 < text.Length && "\\`*_{}[]()#+-.!|>".IndexOf(text[i + 1]) >= 0)
                {
                    sb.Append(text[i + 1]);
                    i++;
                    continue;
                }

                // inline code
                if (ch == '`')
                {
                    int end = text.IndexOf('`', i + 1);
                    if (end > i)
                    {
                        Flush();
                        runs.Add(new Run(text.Substring(i + 1, end - i - 1), bold, italic, true));
                        i = end;
                        continue;
                    }
                }

                // link [text](url) -> text
                if (ch == '[')
                {
                    var m = Regex.Match(text.Substring(i), @"^\[([^\]]*)\]\([^)]*\)");
                    if (m.Success)
                    {
                        sb.Append(m.Groups[1].Value);
                        i += m.Length - 1;
                        continue;
                    }
                }

                // bold ** or __
                if ((ch == '*' || ch == '_') && i + 1 < text.Length && text[i + 1] == ch)
                {
                    string marker = new string(ch, 2);
                    bool closes = bold;
                    bool opens = !bold && text.IndexOf(marker, i + 2, StringComparison.Ordinal) > i + 2;
                    if (closes || opens)
                    {
                        Flush();
                        bold = !bold;
                        i++;
                        continue;
                    }
                }

                // italic *text* (single asterisk, not touching a space on the inside)
                if (ch == '*')
                {
                    bool closes = italic && i > 0 && text[i - 1] != ' ';
                    bool opens = !italic && i + 1 < text.Length && text[i + 1] != ' ' &&
                                 text.IndexOf('*', i + 1) > i + 1;
                    if (closes || opens)
                    {
                        Flush();
                        italic = !italic;
                        continue;
                    }
                }

                sb.Append(ch);
            }
            Flush();
            return runs;
        }

        /// <summary>Word-wraps runs into lines that fit the given width.</summary>
        private List<Line> Layout(List<Run> runs, FontSet fonts, double width)
        {
            var lines = new List<Line>();
            var current = new Line();
            double x = 0;

            // Break runs into words and spaces, keeping each piece's font.
            var tokens = new List<(string Text, XFont Font)>();
            foreach (var run in runs)
            {
                var font = fonts.For(run);
                foreach (Match m in Regex.Matches(run.Text, @"\s+|[^\s]+"))
                    tokens.Add((m.Value.Length > 0 && char.IsWhiteSpace(m.Value[0]) ? " " : m.Value, font));
            }

            void NewLine()
            {
                // drop trailing space
                while (current.Count > 0 && current[^1].Text == " ") current.RemoveAt(current.Count - 1);
                lines.Add(current);
                current = new Line();
                x = 0;
            }

            foreach (var (tokText, font) in tokens)
            {
                bool isSpace = tokText == " ";
                if (isSpace && current.Count == 0) continue; // no leading spaces on a line

                double w = _gfx.MeasureString(tokText, font).Width;
                if (isSpace)
                {
                    current.Add(new Seg(" ", font, w));
                    x += w;
                    continue;
                }

                if (x + w > width && current.Count > 0)
                    NewLine();

                if (w > width)
                {
                    // A single word wider than the line (e.g. a long URL): split it by characters.
                    var piece = new StringBuilder();
                    foreach (char c in tokText)
                    {
                        string next = piece.ToString() + c;
                        if (_gfx.MeasureString(next, font).Width > width - x && piece.Length > 0)
                        {
                            current.Add(new Seg(piece.ToString(), font, _gfx.MeasureString(piece.ToString(), font).Width));
                            NewLine();
                            piece.Clear();
                        }
                        piece.Append(c);
                    }
                    double pw = _gfx.MeasureString(piece.ToString(), font).Width;
                    current.Add(new Seg(piece.ToString(), font, pw));
                    x += pw;
                    continue;
                }

                current.Add(new Seg(tokText, font, w));
                x += w;
            }

            if (current.Count > 0 || lines.Count == 0) NewLine();
            return lines;
        }

        private void DrawLine(Line line, double x, double y, double lineHeight)
        {
            // Draw neighbouring segments that share a font as one string, spaces included,
            // so the PDF keeps real space characters (copy/paste, search and text extraction need them).
            int i = 0;
            while (i < line.Count)
            {
                var font = line[i].Font;
                var text = new StringBuilder();
                double width = 0;
                while (i < line.Count && line[i].Font == font)
                {
                    text.Append(line[i].Text);
                    width += line[i].Width;
                    i++;
                }
                // Invisible trailing space at the end of each line/cell, so text extractors
                // don't glue the last word onto the next line or table cell.
                if (i == line.Count) text.Append(' ');
                _gfx.DrawString(text.ToString(), font, _textBrush, new XRect(x, y, width + 1, lineHeight), XStringFormats.TopLeft);
                x += width;
            }
        }

        // ===================== PAGES =====================

        private void EnsureSpace(double needed)
        {
            if (_y + needed > Bottom) NewPage();
        }

        private void NewPage()
        {
            _gfx.Dispose();
            _page = _doc.AddPage();
            _gfx = XGraphics.FromPdfPage(_page);
            _y = Margin;
        }

        private static int CountIndent(string line)
        {
            int n = 0;
            foreach (char c in line)
            {
                if (c == ' ') n++;
                else if (c == '\t') n += 4;
                else break;
            }
            return n;
        }
    }
}
