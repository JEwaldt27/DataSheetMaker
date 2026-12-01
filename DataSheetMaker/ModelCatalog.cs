using System.Net.Http;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace DataSheetMaker
{
    /// <summary>A model shown in the Model dropdown.</summary>
    public record ModelInfo(string Id, string DisplayName)
    {
        public override string ToString() =>
            DisplayName == Id ? Id : $"{DisplayName}  ({Id})";
    }

    /// <summary>
    /// Fetches the models each provider currently offers to the user's API key.
    /// </summary>
    public static class ModelCatalog
    {
        public const string DefaultClaudeModel = "claude-opus-5-5";
        public const string DefaultOpenAiModel = "gpt-4.1-mini";

        /// <summary>
        /// Claude: GET /v1/models lists only models available to this key (retired ones are not
        /// returned), newest first. Pages with has_more / last_id.
        /// </summary>
        public static async Task<List<ModelInfo>> GetClaudeModelsAsync(HttpClient http, string apiKey)
        {
            var models = new List<ModelInfo>();
            string? afterId = null;

            do
            {
                string url = "https://api.anthropic.com/v1/models?limit=1000" +
                             (afterId != null ? "&after_id=" + Uri.EscapeDataString(afterId) : "");
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Add("x-api-key", apiKey);
                req.Headers.Add("anthropic-version", "2023-06-01");

                using var resp = await http.SendAsync(req);
                string json = await resp.Content.ReadAsStringAsync();
                if (!resp.IsSuccessStatusCode)
                    throw new Exception($"Anthropic models API error ({(int)resp.StatusCode}): {json}");

                var obj = JObject.Parse(json);
                foreach (var m in obj["data"] as JArray ?? new JArray())
                {
                    string id = (string?)m["id"] ?? "";
                    if (id.Length > 0)
                        models.Add(new ModelInfo(id, (string?)m["display_name"] ?? id));
                }

                afterId = (bool?)obj["has_more"] == true ? (string?)obj["last_id"] : null;
            } while (afterId != null);

            return models;
        }

        /// <summary>
        /// OpenAI: GET /v1/models returns every model (images, audio, speech, embeddings...).
        /// Keep only text chat models that work with Chat Completions, without dated snapshots.
        /// </summary>
        public static async Task<List<ModelInfo>> GetOpenAiModelsAsync(HttpClient http, string apiKey)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.openai.com/v1/models");
            req.Headers.Add("Authorization", $"Bearer {apiKey}");

            using var resp = await http.SendAsync(req);
            string json = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
                throw new Exception($"OpenAI models API error ({(int)resp.StatusCode}): {json}");

            var obj = JObject.Parse(json);
            return (obj["data"] as JArray ?? new JArray())
                .Select(m => (Id: (string?)m["id"] ?? "", Created: (long?)m["created"] ?? 0))
                .Where(m => IsOpenAiChatModel(m.Id))
                .OrderByDescending(m => m.Created)
                .Select(m => new ModelInfo(m.Id, m.Id))
                .ToList();
        }

        private static readonly string[] OpenAiExclude =
        {
            "image", "audio", "realtime", "transcribe", "tts", "whisper", "live", "search",
            "embedding", "moderation", "codex", "translate", "healthcare", "-pro",
        };

        private static readonly Regex DatedSnapshot = new Regex(@"-\d{4}-\d{2}-\d{2}$");

        private static bool IsOpenAiChatModel(string id)
        {
            bool family = id.StartsWith("gpt-") || Regex.IsMatch(id, @"^o\d");
            return family
                   && !DatedSnapshot.IsMatch(id)
                   && !OpenAiExclude.Any(x => id.Contains(x, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Older OpenAI chat models (gpt-4o, gpt-4.1...) accept temperature. The o-series and GPT-5+
        /// reasoning models reject it, so it is only sent to the older ones.
        /// </summary>
        public static bool OpenAiSupportsTemperature(string model) =>
            model.StartsWith("gpt-4") || model.StartsWith("gpt-3.5");

        /// <summary>
        /// Claude models that support server-side refusal fallbacks ("fallbacks": "default"):
        /// if the model's safety classifiers decline, the API retries on a suitable model.
        /// </summary>
        public static bool ClaudeSupportsServerFallback(string model) => model is
            "claude-fable-5-2" or "claude-fable-5-1" or "claude-opus-5-5" or "claude-opus-5" or "claude-sonnet-5-5";
    }
}
