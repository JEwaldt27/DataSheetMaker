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
                Logger.Info($"Generate clicked. Provider: {(useClaude ? "Claude" : "OpenAI")}");

                string credentialName = useClaude ? "Anthropic_API_Key" : "OpenAI_API_Key";
                string? apiKey = GetWindowsCredentialSecret(credentialName);
                if (string.IsNullOrWhiteSpace(apiKey))
                {
                    Logger.Warn($"Windows Credential '{credentialName}' was not found or is empty.");
                    MessageBox.Show($"Windows Credential '{credentialName}' was not found (Generic Credential).",
                        "Missing API Key", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                Logger.Info($"API key found in Windows Credential '{credentialName}' (length {apiKey.Length}; value not logged).");

                string url = TbUrl.Text.Trim();
                string productName = TbProductName.Text.Trim();
                string notes = TbNotes.Text.Trim();
                string pdfPath = TbPdfPath.Text.Trim();

                Logger.Info($"Input - Product URL: '{url}'");
                Logger.Info($"Input - Product Name: '{productName}'");
                Logger.Info($"Input - Source PDF: '{pdfPath}'");
                Logger.Info($"Input - Image: '{TbImagePath.Text.Trim()}'");
                Logger.Block("EXTRA NOTES", notes);

                if (string.IsNullOrWhiteSpace(url) && string.IsNullOrWhiteSpace(pdfPath))
                {
                    Logger.Warn("No Product URL or Source PDF given; generation stopped.");
                    MessageBox.Show("Enter a Product URL or select a Source PDF.",
                        "Missing Source", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                SetBusy(true);
                TbOutput.Text = string.Empty;

                string sourceText;

                if (!string.IsNullOrWhiteSpace(pdfPath))
                {
                    if (!string.IsNullOrWhiteSpace(url))
                        Logger.Info("Both a URL and a PDF were given; using the PDF and ignoring the URL.");

                    TbStatus.Text = "Reading source PDF...";
                    sourceText = GetPdfText(pdfPath);
                    if (string.IsNullOrWhiteSpace(sourceText))
                    {
                        Logger.Warn("No text could be extracted from the PDF.");
                        MessageBox.Show("Could not extract text from the PDF (it may be scanned).",
                            "PDF Text Empty", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                else
                {
                    TbStatus.Text = "Downloading product page...";
                    sourceText = await GetProductPageTextAsync(url);
                    if (string.IsNullOrWhiteSpace(sourceText))
                        Logger.Warn("No text was obtained from the product page; the AI will have no source text.");
                }

                Logger.Block("SOURCE TEXT", sourceText);

                TbStatus.Text = "Generating datasheet...";
                string prompt = BuildPrompt(url, productName, notes, sourceText);
                Logger.Block("PROMPT", prompt);

                string markdown = useClaude
                    ? await CallClaudeAsync(apiKey, prompt)
                    : await CallOpenAiAsync(apiKey, prompt);

                Logger.Block("DATASHEET MARKDOWN", markdown);

                TbOutput.Text = markdown;
                TbStatus.Text = "Done. Review the Markdown, then export to PDF.";
                Logger.Info("Generate finished successfully.");
            }
            catch (Exception ex)
            {
                Logger.Error("Generate failed.", ex);
                TbStatus.Text = "Something went wrong – see the error message.";
                MessageBox.Show(ex.Message, "Generate Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        /// <summary>Disables Generate and shows the progress bar while a datasheet is being generated.</summary>
        private void SetBusy(bool busy)
        {
            BtnGenerate.IsEnabled = !busy;
            PbBusy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            UpdateOutputState();
        }

        private void TbOutput_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            UpdateOutputState();
        }

        /// <summary>Shows the empty-state hint and enables Copy / Export only when there is Markdown.</summary>
        private void UpdateOutputState()
        {
            if (EmptyState == null || BtnCopy == null || BtnExportPdf == null) return; // still loading
            bool hasText = !string.IsNullOrWhiteSpace(TbOutput.Text);
            EmptyState.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
            BtnCopy.IsEnabled = hasText;
            BtnExportPdf.IsEnabled = hasText && BtnGenerate.IsEnabled;
        }

        private void BtnCopy_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(TbOutput.Text);
                TbStatus.Text = "Markdown copied to the clipboard.";
                Logger.Info("Markdown copied to clipboard.");
            }
            catch (Exception ex)
            {
                Logger.Error("Copy to clipboard failed.", ex);
                MessageBox.Show(ex.Message, "Copy Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>Shows a thumbnail of the selected product image (or hides it when cleared).</summary>
        private void UpdateImagePreview()
        {
            string path = TbImagePath.Text.Trim();
            if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
            {
                ImgPreview.Source = null;
                ImgPreviewFrame.Visibility = Visibility.Collapsed;
                return;
            }

            try
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; // don't lock the file
                bmp.UriSource = new Uri(path);
                bmp.DecodePixelHeight = 220;
                bmp.EndInit();
                bmp.Freeze();
                ImgPreview.Source = bmp;
                ImgPreviewFrame.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                Logger.Warn($"Could not show image preview for '{path}': {ex.Message}");
                ImgPreview.Source = null;
                ImgPreviewFrame.Visibility = Visibility.Collapsed;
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
            {
                TbPdfPath.Text = ofd.FileName;
                Logger.Info($"Source PDF selected: '{ofd.FileName}'");
            }
        }

        private void BtnClearPdf_Click(object sender, RoutedEventArgs e)
        {
            TbPdfPath.Text = string.Empty;
            Logger.Info("Source PDF cleared.");
        }

        private void BtnBrowseImage_Click(object sender, RoutedEventArgs e)
        {
            var ofd = new OpenFileDialog
            {
                Title = "Select Product Image",
                Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All Files (*.*)|*.*"
            };

            if (ofd.ShowDialog() == true)
            {
                TbImagePath.Text = ofd.FileName;
                Logger.Info($"Image selected: '{ofd.FileName}'");
                UpdateImagePreview();
            }
        }

        private void BtnClearImage_Click(object sender, RoutedEventArgs e)
        {
            TbImagePath.Text = string.Empty;
            Logger.Info("Image cleared.");
            UpdateImagePreview();
        }

        private void BtnSettings_Click(object sender, RoutedEventArgs e)
        {
            new SettingsWindow { Owner = this }.ShowDialog();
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
                {
                    Logger.Info("PDF export cancelled.");
                    return;
                }

                Logger.Info($"Exporting PDF to '{sfd.FileName}' (image: '{TbImagePath.Text.Trim()}').");
                Logger.Block("MARKDOWN BEING EXPORTED", markdown);
                new MarkdownPdfExporter().Export(markdown, TbImagePath.Text.Trim(), sfd.FileName);
                Logger.Info("PDF export finished successfully.");

                MessageBox.Show($"PDF saved to:\n{sfd.FileName}", "Export complete",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Logger.Error("PDF export failed.", ex);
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

            Logger.Info($"Calling OpenAI: POST {requestUri}, model {requestBody.model}, request size {json.Length} chars.");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using HttpResponseMessage resp = await _httpClient.SendAsync(req);
            string respJson = await resp.Content.ReadAsStringAsync();
            Logger.Info($"OpenAI responded {(int)resp.StatusCode} {resp.StatusCode} in {sw.ElapsedMilliseconds} ms.");
            Logger.Block("OPENAI RAW RESPONSE", respJson);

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
                model = "claude-opus-5-5",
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

            Logger.Info($"Calling Anthropic: POST {requestUri}, model {requestBody.model}, max_tokens {requestBody.max_tokens}, request size {json.Length} chars.");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using HttpResponseMessage resp = await _httpClient.SendAsync(req);
            string respJson = await resp.Content.ReadAsStringAsync();
            Logger.Info($"Anthropic responded {(int)resp.StatusCode} {resp.StatusCode} in {sw.ElapsedMilliseconds} ms.");
            Logger.Block("ANTHROPIC RAW RESPONSE", respJson);

            if (!resp.IsSuccessStatusCode)
                throw new Exception($"Anthropic API error ({(int)resp.StatusCode}): {respJson}");

            // The response can hold several content blocks (e.g. a "thinking" block before the
            // answer), so join every "text" block instead of assuming the first block is the answer.
            var obj = JObject.Parse(respJson);
            var textBlocks = (obj["content"] as JArray ?? new JArray())
                .Where(b => (string?)b["type"] == "text")
                .Select(b => (string?)b["text"]);
            string content = string.Join("\n", textBlocks);
            if (string.IsNullOrWhiteSpace(content))
                throw new Exception($"Anthropic API returned no text (stop_reason: {(string?)obj["stop_reason"] ?? "unknown"}).");

            return content.Trim();
        }

        // ===================== SOURCES =====================

        private async Task<string> GetProductPageTextAsync(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return string.Empty;

            try
            {
                Logger.Info($"Downloading product page: {url}");
                string html = await _httpClient.GetStringAsync(url);
                Logger.Info($"Downloaded {html.Length} chars of HTML.");

                var doc = new HtmlDocument();
                doc.LoadHtml(html);
                string text = doc.DocumentNode.InnerText ?? string.Empty;

                text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();

                int maxChars = 12000;
                if (text.Length > maxChars)
                {
                    Logger.Info($"Page text is {text.Length} chars; cut to {maxChars}.");
                    text = text.Substring(0, maxChars);
                }

                return text;
            }
            catch (Exception ex)
            {
                Logger.Error($"Downloading or reading the product page failed: {url}", ex);
                return string.Empty;
            }
        }

        private string GetPdfText(string pdfPath)
        {
            if (string.IsNullOrWhiteSpace(pdfPath) || !System.IO.File.Exists(pdfPath))
            {
                Logger.Warn($"Source PDF not found: '{pdfPath}'");
                return string.Empty;
            }

            try
            {
                var sb = new StringBuilder();

                using (var document = UglyToad.PdfPig.PdfDocument.Open(pdfPath))
                {
                    Logger.Info($"Reading PDF '{pdfPath}' ({document.NumberOfPages} pages).");
                    foreach (var page in document.GetPages())
                    {
                        sb.AppendLine(page.Text);
                    }
                }

                string text = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim();

                int maxChars = 12000;
                if (text.Length > maxChars)
                {
                    Logger.Info($"PDF text is {text.Length} chars; cut to {maxChars}.");
                    text = text.Substring(0, maxChars);
                }

                return text;
            }
            catch (Exception ex)
            {
                Logger.Error($"Reading the source PDF failed: '{pdfPath}'", ex);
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
