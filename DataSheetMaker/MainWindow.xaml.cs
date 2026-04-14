using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using HtmlAgilityPack;

// PDF text extraction
using UglyToad.PdfPig;

// PdfSharp export
using PdfSharp.Pdf;
using PdfSharp.Drawing;
using PdfDocument = PdfSharp.Pdf.PdfDocument;

// API KEY
using System.Runtime.InteropServices;
using System.ComponentModel;


namespace DataSheetMaker
{
    public partial class MainWindow : Window
    {
        private static readonly HttpClient _httpClient = new HttpClient();

        public MainWindow()
        {
            InitializeComponent();
        }

        // ===================== UI EVENTS =====================

        private async void BtnGenerate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                bool useClaude = (CbAiProvider.SelectedIndex == 1);

                string credentialName = useClaude ? "Anthropic_API_Key" : "OpenAI_API_Key";
                string apiKey = GetWindowsCredentialSecret(credentialName);
                if (string.IsNullOrWhiteSpace(apiKey))
                {
                    MessageBox.Show($"Windows Credential '{credentialName}' was not found (Generic Credential).",
                        "Missing API Key", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                string url = TbUrl.Text.Trim();
                string productName = TbProductName.Text.Trim();
                string notes = TbNotes.Text.Trim();
                string pdfPath = TbPdfPath.Text.Trim();

                if (string.IsNullOrWhiteSpace(url) && string.IsNullOrWhiteSpace(pdfPath))
                {
                    MessageBox.Show("Enter a Product URL or select a Source PDF.",
                        "Missing Source", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                BtnGenerate.IsEnabled = false;
                BtnExportPdf.IsEnabled = false;
                TbOutput.Text = string.Empty;

                string sourceText;

                if (!string.IsNullOrWhiteSpace(pdfPath))
                {
                    TbStatus.Text = "Reading source PDF...";
                    sourceText = GetPdfText(pdfPath);
                    if (string.IsNullOrWhiteSpace(sourceText))
                        MessageBox.Show("Could not extract text from the PDF (it may be scanned).",
                            "PDF Text Empty", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    TbStatus.Text = "Downloading product page...";
                    sourceText = await GetProductPageTextAsync(url);
                }

                TbStatus.Text = "Generating datasheet...";
                string prompt = BuildPrompt(url, productName, notes, sourceText);
                string markdown = useClaude
                    ? await CallClaudeAsync(apiKey, prompt)
                    : await CallOpenAiAsync(apiKey, prompt);

                TbOutput.Text = markdown;
                TbStatus.Text = "Done.";
                BtnExportPdf.IsEnabled = true;
            }
            catch (Exception ex)
            {
                TbStatus.Text = "Error.";
                MessageBox.Show(ex.Message, "Generate Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnGenerate.IsEnabled = true;
            }
        }

        private void BtnBrowsePdf_Click(object sender, RoutedEventArgs e)
        {
            var ofd = new OpenFileDialog
            {
                Title = "Select Source PDF",
                Filter = "PDF Files (*.pdf)|*.pdf"
            };

            if (ofd.ShowDialog() == true)
                TbPdfPath.Text = ofd.FileName;
        }

        private void BtnClearPdf_Click(object sender, RoutedEventArgs e)
        {
            TbPdfPath.Text = string.Empty;
        }

        private void BtnBrowseImage_Click(object sender, RoutedEventArgs e)
        {
            var ofd = new OpenFileDialog
            {
                Title = "Select Product Image",
                Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All Files (*.*)|*.*"
            };

            if (ofd.ShowDialog() == true)
                TbImagePath.Text = ofd.FileName;
        }

        private void BtnClearImage_Click(object sender, RoutedEventArgs e)
        {
            TbImagePath.Text = string.Empty;
        }

        private void BtnExportPdf_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string markdown = TbOutput.Text;
                if (string.IsNullOrWhiteSpace(markdown))
                {
                    MessageBox.Show("There is no datasheet text to export.",
                        "Nothing to export", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var sfd = new SaveFileDialog
                {
                    Title = "Save Datasheet PDF",
                    Filter = "PDF Files (*.pdf)|*.pdf",
                    FileName = string.IsNullOrWhiteSpace(TbProductName.Text)
                        ? "Datasheet.pdf"
                        : $"{SanitizeFileName(TbProductName.Text)}.pdf"
                };

                if (sfd.ShowDialog() != true)
                    return;

                ExportMarkdownToPdf(markdown, TbImagePath.Text.Trim(), sfd.FileName);

                MessageBox.Show($"PDF saved to:\n{sfd.FileName}", "Export complete",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "PDF Export Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ===================== OPENAI =====================

        private async Task<string> CallOpenAiAsync(string apiKey, string prompt)
        {
            var requestUri = "https://api.openai.com/v1/chat/completions";

            var requestBody = new
            {
                model = "gpt-4.1-mini",
                messages = new object[]
                {
                    new { role = "system", content = "You are an expert AV/IT datasheet generator." },
                    new { role = "user", content = prompt }
                },
                temperature = 0.2
            };

            string json = JsonConvert.SerializeObject(requestBody);

            using var req = new HttpRequestMessage(HttpMethod.Post, requestUri);
            req.Headers.Add("Authorization", $"Bearer {apiKey}");
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");

            using HttpResponseMessage resp = await _httpClient.SendAsync(req);
            string respJson = await resp.Content.ReadAsStringAsync();

            if (!resp.IsSuccessStatusCode)
                throw new Exception($"OpenAI API error ({(int)resp.StatusCode}): {respJson}");

            var obj = JObject.Parse(respJson);
            var content = (string?)obj["choices"]?[0]?["message"]?["content"];
            if (string.IsNullOrWhiteSpace(content))
                throw new Exception("OpenAI API returned an empty response.");

            return content.Trim();
        }

        private async Task<string> CallClaudeAsync(string apiKey, string prompt)
        {
            var requestUri = "https://api.anthropic.com/v1/messages";

            var requestBody = new
            {
                model = "claude-sonnet-4-6",
                max_tokens = 4096,
                system = "You are an expert AV/IT datasheet generator.",
                messages = new object[]
                {
                    new { role = "user", content = prompt }
                }
            };

            string json = JsonConvert.SerializeObject(requestBody);

            using var req = new HttpRequestMessage(HttpMethod.Post, requestUri);
            req.Headers.Add("x-api-key", apiKey);
            req.Headers.Add("anthropic-version", "2023-06-01");
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");

            using HttpResponseMessage resp = await _httpClient.SendAsync(req);
            string respJson = await resp.Content.ReadAsStringAsync();

            if (!resp.IsSuccessStatusCode)
                throw new Exception($"Anthropic API error ({(int)resp.StatusCode}): {respJson}");

            var obj = JObject.Parse(respJson);
            var content = (string?)obj["content"]?[0]?["text"];
            if (string.IsNullOrWhiteSpace(content))
                throw new Exception("Anthropic API returned an empty response.");

            return content.Trim();
        }

        // ===================== SOURCES =====================

        private async Task<string> GetProductPageTextAsync(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return string.Empty;

            try
            {
                string html = await _httpClient.GetStringAsync(url);

                var doc = new HtmlDocument();
                doc.LoadHtml(html);
                string text = doc.DocumentNode.InnerText ?? string.Empty;

                text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();

                int maxChars = 12000;
                if (text.Length > maxChars) text = text.Substring(0, maxChars);

                return text;
            }
            catch
            {
                return string.Empty;
            }
        }

        private string GetPdfText(string pdfPath)
        {
            if (string.IsNullOrWhiteSpace(pdfPath) || !System.IO.File.Exists(pdfPath))
                return string.Empty;

            try
            {
                var sb = new StringBuilder();

                using (var document = UglyToad.PdfPig.PdfDocument.Open(pdfPath))
                {
                    foreach (var page in document.GetPages())
                    {
                        sb.AppendLine(page.Text);
                    }
                }

                string text = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim();

                int maxChars = 12000;
                if (text.Length > maxChars) text = text.Substring(0, maxChars);

                return text;
            }
            catch
            {
                return string.Empty;
            }
        }

        // ===================== PROMPT =====================

        private string BuildPrompt(string url, string productName, string notes, string sourceText)
        {
            var sb = new StringBuilder();

            sb.AppendLine("You are a professional AV/IT product datasheet generator.");
            sb.AppendLine("Create a clean, unbranded one- or two-page style datasheet as MARKDOWN ONLY.");
            sb.AppendLine();
            sb.AppendLine("Rules:");
            sb.AppendLine("- Use headings (##) and bullet lists.");
            sb.AppendLine("- No logos, no marketing fluff.");
            sb.AppendLine("- Do NOT include external links.");
            sb.AppendLine("- Do NOT invent specs not present in the provided source text.");
            sb.AppendLine("- If a spec is missing, write 'Not specified'.");
            sb.AppendLine("- Do NOT include a References section.");
            sb.AppendLine();

            if (!string.IsNullOrWhiteSpace(url))
                sb.AppendLine($"Source URL: {url}");

            if (!string.IsNullOrWhiteSpace(productName))
                sb.AppendLine($"Product Name (override): {productName}");

            if (!string.IsNullOrWhiteSpace(notes))
            {
                sb.AppendLine();
                sb.AppendLine("User requirements:");
                sb.AppendLine(notes);
            }

            if (!string.IsNullOrWhiteSpace(sourceText))
            {
                sb.AppendLine();
                sb.AppendLine("Use ONLY the following source text for facts/specs:");
                sb.AppendLine("---- BEGIN SOURCE TEXT ----");
                sb.AppendLine(sourceText);
                sb.AppendLine("---- END SOURCE TEXT ----");
            }

            sb.AppendLine();
            sb.AppendLine("Output format:");
            sb.AppendLine("1) First line must be: # {Product Name}");
            sb.AppendLine("2) Then:");
            sb.AppendLine("   ## Overview");
            sb.AppendLine("   ## Key Features");
            sb.AppendLine("   ## Technical Specifications");
            sb.AppendLine("   ## Applications / Use Cases");
            sb.AppendLine("   ## Ordering Information (if applicable)");
            sb.AppendLine();
            sb.AppendLine("Only respond with markdown.");

            return sb.ToString();
        }

        // ===================== PDF EXPORT =====================

        private void ExportMarkdownToPdf(string markdown, string imagePath, string pdfPath)
        {
            var doc = new PdfDocument();
            doc.Info.Title = "Product Datasheet";

            double margin = 40;

            PdfPage page = doc.AddPage();
            XGraphics gfx = XGraphics.FromPdfPage(page);

            double contentWidth = page.Width - 2 * margin;
            double y = margin;

            var titleFont = new XFont("Arial", 16, XFontStyle.Bold);
            var headerFont = new XFont("Arial", 12, XFontStyle.Bold);
            var bodyFont = new XFont("Arial", 10);

            double titleLineHeight = gfx.MeasureString("Ag", titleFont).Height;
            double headerLineHeight = gfx.MeasureString("Ag", headerFont).Height;
            double bodyLineHeight = gfx.MeasureString("Ag", bodyFont).Height;

            string[] lines = (markdown ?? string.Empty).Replace("\r\n", "\n").Split('\n');

            string title = "Datasheet";
            int startIndex = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith("# "))
                {
                    title = t.Substring(2).Trim();
                    startIndex = i + 1;
                    break;
                }
            }

            double BottomLimit() => page.Height - margin;

            void NewPage()
            {
                gfx.Dispose();
                page = doc.AddPage();
                gfx = XGraphics.FromPdfPage(page);
                contentWidth = page.Width - 2 * margin;
                y = margin;
            }

            // Title (first page)
            double titleBaselineY = y + titleLineHeight;
            gfx.DrawString(title, titleFont, XBrushes.Black, new XPoint(margin, titleBaselineY));
            double titleLineY = titleBaselineY + 2;
            gfx.DrawLine(XPens.Black, margin, titleLineY, page.Width - margin, titleLineY);
            y = titleLineY + 15;

            // Image under title
            double maxImageHeight = 180;

            if (!string.IsNullOrWhiteSpace(imagePath) && System.IO.File.Exists(imagePath))
            {
                using (var img = XImage.FromFile(imagePath))
                {
                    double imgW = img.PixelWidth > 0 ? img.PixelWidth : contentWidth;
                    double imgH = img.PixelHeight > 0 ? img.PixelHeight : maxImageHeight;

                    double scale = maxImageHeight / imgH;
                    double drawW = imgW * scale;
                    double drawH = imgH * scale;

                    if (drawW > contentWidth)
                    {
                        double ws = contentWidth / drawW;
                        drawW *= ws;
                        drawH *= ws;
                    }

                    if (y + drawH + 20 > BottomLimit())
                        NewPage();

                    double x = margin + (contentWidth - drawW) / 2.0;
                    gfx.DrawImage(img, x, y, drawW, drawH);
                    y += drawH + 20;
                }
            }

            bool skippingReferences = false;

            for (int i = startIndex; i < lines.Length; i++)
            {
                string tight = lines[i].Trim();

                if (string.IsNullOrWhiteSpace(tight))
                {
                    if (!skippingReferences)
                    {
                        y += bodyLineHeight * 0.6;
                        if (y > BottomLimit()) NewPage();
                    }
                    continue;
                }

                if (tight.StartsWith("#"))
                {
                    string headerText = tight.TrimStart('#').Trim();

                    if (headerText.Equals("References", StringComparison.OrdinalIgnoreCase) ||
                        headerText.Equals("Reference", StringComparison.OrdinalIgnoreCase))
                    {
                        skippingReferences = true;
                        continue;
                    }

                    skippingReferences = false;

                    if (y + headerLineHeight * 2 > BottomLimit())
                        NewPage();

                    y += bodyLineHeight * 0.8;

                    double headerBaselineY = y + headerLineHeight;
                    gfx.DrawString(headerText, headerFont, XBrushes.Black, new XPoint(margin, headerBaselineY));

                    double underlineY = headerBaselineY + 2;
                    gfx.DrawLine(XPens.Black, margin, underlineY, page.Width - margin, underlineY);

                    y = underlineY + bodyLineHeight * 0.4;
                    continue;
                }

                if (skippingReferences)
                    continue;

                string bodyLineText = tight;

                if (bodyLineText.StartsWith("- "))
                    bodyLineText = "• " + bodyLineText.Substring(2).TrimStart();
                else if (bodyLineText.StartsWith("* "))
                    bodyLineText = "• " + bodyLineText.Substring(2).TrimStart();

                y = DrawWrappedText(bodyLineText, bodyFont, margin, contentWidth, y, margin, doc, ref page, ref gfx, bodyLineHeight);

                if (y > BottomLimit())
                    NewPage();
            }

            gfx.Dispose();
            doc.Save(pdfPath);
            doc.Close();
        }

        private double DrawWrappedText(string text, XFont font,
                                       double x, double width,
                                       double y, double margin,
                                       PdfDocument doc,
                                       ref PdfPage page,
                                       ref XGraphics gfx,
                                       double lineHeight)
        {
            if (string.IsNullOrWhiteSpace(text))
                return y;

            string[] words = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var lineBuilder = new StringBuilder();

            foreach (var word in words)
            {
                string candidate = lineBuilder.Length == 0 ? word : lineBuilder + " " + word;
                double candidateWidth = gfx.MeasureString(candidate, font).Width;

                if (candidateWidth > width && lineBuilder.Length > 0)
                {
                    double bottom = page.Height - margin;
                    if (y + lineHeight > bottom)
                    {
                        gfx.Dispose();
                        page = doc.AddPage();
                        gfx = XGraphics.FromPdfPage(page);
                        y = margin;
                    }

                    gfx.DrawString(lineBuilder.ToString(), font, XBrushes.Black, new XPoint(x, y + lineHeight));
                    y += lineHeight;

                    lineBuilder.Clear();
                    lineBuilder.Append(word);
                }
                else
                {
                    if (lineBuilder.Length > 0) lineBuilder.Append(' ');
                    lineBuilder.Append(word);
                }
            }

            if (lineBuilder.Length > 0)
            {
                double bottom = page.Height - margin;
                if (y + lineHeight > bottom)
                {
                    gfx.Dispose();
                    page = doc.AddPage();
                    gfx = XGraphics.FromPdfPage(page);
                    y = margin;
                }

                gfx.DrawString(lineBuilder.ToString(), font, XBrushes.Black, new XPoint(x, y + lineHeight));
                y += lineHeight;
            }

            return y + lineHeight * 0.1;
        }

        // ===================== UTIL =====================

        private string SanitizeFileName(string name)
        {
            foreach (var c in System.IO.Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name;
        }

        // ===================== WINDOWS CREDENTIAL MANAGER =====================

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CredRead(string target, uint type, int reservedFlag, out IntPtr credentialPtr);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern void CredFree(IntPtr cred);

        private const uint CRED_TYPE_GENERIC = 1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CREDENTIAL
        {
            public uint Flags;
            public uint Type;
            public string TargetName;
            public string Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias;
            public string UserName;
        }

        private static string? GetWindowsCredentialSecret(string targetName)
        {
            if (!CredRead(targetName, CRED_TYPE_GENERIC, 0, out IntPtr credPtr) || credPtr == IntPtr.Zero)
                return null;

            try
            {
                var cred = Marshal.PtrToStructure<CREDENTIAL>(credPtr);

                if (cred.CredentialBlob == IntPtr.Zero || cred.CredentialBlobSize == 0)
                    return null;

                // Generic credentials store secret as raw bytes; OpenAI keys are plain text.
                return Marshal.PtrToStringUni(cred.CredentialBlob, (int)cred.CredentialBlobSize / 2)?.Trim();
            }
            finally
            {
                CredFree(credPtr);
            }
        }

    }
}
