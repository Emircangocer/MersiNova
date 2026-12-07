using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MersiNova
{
    public static class GeminiAgriBrain
    {
        // gpt-oss-120b ile 4000+ token'lık yanıtlar 25 sn'yi aşabilir; süre genişletildi.
        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        private static readonly List<(string role, string content)> _chatHistory = new();

        private const int GptOssMaxTokens = 4096;   // reasoning + cevap birlikte bu kotadan yer
        private const int DefaultMaxTokens = 2500;

        // Model "===SES_OZETI===" yerine küçük sapmalar yazarsa da yakalamak için esnek ayraç.
        private static readonly Regex SeparatorRegex =
            new(@"=+\s*SES[_\s\-]?[OÖ]ZET[Iİıi]\s*=+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex ThinkRegex =
            new(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase);

        public static void ClearHistory()
        {
            _chatHistory.Clear();
        }

        public static string? GetApiKey()
        {
            string[] candidateFiles = new[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gemini_key.txt"),
                Path.Combine(Directory.GetCurrentDirectory(), "gemini_key.txt"),
                @"C:\Users\ASUS\OneDrive\Masaüstü\MersiNova2026-mainyedek\MersiNova2026-main\gemini_key.txt"
            };

            foreach (var file in candidateFiles)
            {
                if (File.Exists(file))
                {
                    string key = File.ReadAllText(file).Trim();
                    if (!string.IsNullOrWhiteSpace(key) && key.Length > 15)
                        return key;
                }
            }
            return null;
        }

        private const string SystemPrompt = @"Sen MersiNova Zirai Karar Destek Asistanısın. Mersin (Erdemli, Silifke, Tarsus) ve Akdeniz bölgesindeki narenciye (limon, portakal, mandalina), zeytin, nar, avokado ve muz üreticilerine danışmanlık veren uzman bir ziraat mühendisisin.

KURALLAR:
1. Önceki sohbet geçmişini mutlaka dikkate al. Kullanıcı daha önce meyve türünü veya bir belirtiyi söylediyse tekrar sorma, sohbetin devamı olarak doğrudan teşhis ve çözüm sun.
2. Hastalık/zararlı sorularında: olası teşhis, T.C. Tarım ve Orman Bakanlığı ruhsatlı etken madde, ticari ilaç örneği, 100 litre suya dozaj ve hasat öncesi bekleme süresini (PHI) belirt. Sonda tek cümleyle ürün etiketine ve ilçe tarım müdürlüğüne danışılmasını hatırlat.
3. Rekolte ve gelir sorularında Mersin/Erdemli bölgesindeki yetişkin ağaç ortalamalarını (Limon: ağaç başı 120-180 kg, Portakal: ağaç başı 140-200 kg) baz al; toplam tonajı ve güncel hal/bahçe satış fiyat aralığına göre tahmini brüt geliri hesapla.
4. UZUNLUK: Rapor en fazla yaklaşık 300 kelime olsun. En fazla 5 madde başlığı kullan, her madde 1-2 cümle olsun. Gereksiz giriş ve tekrar yazma. Cevabı ASLA yarım bırakma; yer yetmeyecek gibi görünürse maddeleri kısalt.
5. ÇIKTI FORMATI (zorunlu, tam bu sırayla):
   - Önce ekranda görünecek Markdown formatlı, madde işaretli, emojili ziraat mühendisi raporu.
   - Sonra tek başına bir satırda tam olarak şunu yaz: ===SES_OZETI===
   - Ardından ses motorunun okuyacağı, sembol, emoji ve madde işareti içermeyen, en fazla 3 cümlelik akıcı ve doğal Türkçe konuşma özeti.
6. ===SES_OZETI=== satırını ve ses özetini her cevapta mutlaka yaz; cevabın son kelimesi ses özetinin son cümlesi olsun.";

        public static async Task<(string replyText, string speechText)?> AskGeminiAsync(string userQuestion, string? imagePath = null)
        {
            string? apiKey = GetApiKey();
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                return ("⚠️ **HATA:** `gemini_key.txt` dosyası bulunamadı veya boş!", "Api anahtarı bulunamadı.");
            }

            try
            {
                if (!apiKey.StartsWith("gsk_"))
                    return null;

                var availableIds = await GetAvailableModelsAsync(apiKey);

                // En yüksek kaliteli güncel Groq modellerini önceliklendir
                var preferredOrder = new[]
                {
                    "openai/gpt-oss-120b",
                    "openai/gpt-oss-20b",
                    "llama-3.3-70b-versatile",
                    "llama-3.1-8b-instant"
                };

                var orderedModels = preferredOrder
                    .Where(p => availableIds.Contains(p))
                    .Concat(availableIds.Where(id => !preferredOrder.Contains(id)))
                    .ToList();

                if (orderedModels.Count == 0)
                    orderedModels.AddRange(preferredOrder);

                var messagesList = new List<object>
                {
                    new { role = "system", content = SystemPrompt }
                };

                foreach (var msg in _chatHistory.TakeLast(4))
                    messagesList.Add(new { role = msg.role, content = msg.content });

                messagesList.Add(new { role = "user", content = userQuestion });

                string lastErrorBody = "";
                int lastStatusCode = 0;

                foreach (var modelId in orderedModels)
                {
                    var result = await TryModelAsync(apiKey, modelId, messagesList, useReasoningParams: true);

                    // Model reasoning parametrelerini kabul etmediyse (400) sade parametrelerle bir kez daha dene
                    if (!result.ok && result.status == 400 && IsGptOss(modelId))
                        result = await TryModelAsync(apiKey, modelId, messagesList, useReasoningParams: false);

                    if (!result.ok)
                    {
                        lastStatusCode = result.status;
                        lastErrorBody = $"[{modelId}] {result.error}";
                        if (result.status == 401) break; // Anahtar geçersiz, diğer modelleri denemenin anlamı yok
                        continue;
                    }

                    var (reply, speech) = SplitReply(result.content!);

                    _chatHistory.Add(("user", userQuestion));
                    _chatHistory.Add(("assistant", reply));

                    if (result.truncated)
                    {
                        reply += "\n\n> ⚠️ *Yanıt uzunluk sınırına ulaştığı için kısaltıldı. Devamı için \"devam et\" yazabilirsiniz.*";
                    }

                    return (reply, speech);
                }

                return ($"⚠️ **GROQ API HATASI ({lastStatusCode}):**\n```\n{lastErrorBody}\n```", "Yapay zeka sunucusundan hata döndü.");
            }
            catch (Exception ex)
            {
                return ($"⚠️ **BAĞLANTI HATASI:** {ex.Message}", "İnternet bağlantısı veya sunucu hatası oluştu.");
            }
        }

        private static bool IsGptOss(string modelId) =>
            modelId.Contains("gpt-oss", StringComparison.OrdinalIgnoreCase);

        private static async Task<List<string>> GetAvailableModelsAsync(string apiKey)
        {
            var ids = new List<string>();
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.groq.com/openai/v1/models");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                using var res = await _http.SendAsync(req);
                if (!res.IsSuccessStatusCode) return ids;

                string body = await res.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(body);
                string[] blocked = { "whisper", "guard", "tts", "orpheus", "playai", "qwen", "compound", "embed" };

                foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
                {
                    string id = item.GetProperty("id").GetString() ?? "";
                    string low = id.ToLowerInvariant();
                    if (!string.IsNullOrWhiteSpace(id) && !blocked.Any(low.Contains))
                        ids.Add(id);
                }
            }
            catch { }
            return ids;
        }

        private static async Task<(bool ok, string? content, bool truncated, int status, string error)> TryModelAsync(
            string apiKey, string modelId, List<object> messages, bool useReasoningParams)
        {
            try
            {
                bool gptOss = IsGptOss(modelId);

                var payload = new Dictionary<string, object>
                {
                    ["model"] = modelId,
                    ["messages"] = messages,
                    ["temperature"] = 0.3,
                    // max_tokens yerine max_completion_tokens: reasoning + cevap tokenlarını kapsar
                    ["max_completion_tokens"] = gptOss ? GptOssMaxTokens : DefaultMaxTokens
                };

                if (gptOss && useReasoningParams)
                {
                    payload["reasoning_effort"] = "low";   // düşünme tokenlarını minimumda tut
                    payload["include_reasoning"] = false;  // düşünme metnini cevaba ekleme
                }

                using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.groq.com/openai/v1/chat/completions");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                using var response = await _http.SendAsync(request);
                string body = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                    return (false, null, false, (int)response.StatusCode, body);

                using var doc = JsonDocument.Parse(body);
                var choice = doc.RootElement.GetProperty("choices")[0];

                string? content = null;
                if (choice.TryGetProperty("message", out var message) &&
                    message.TryGetProperty("content", out var contentEl) &&
                    contentEl.ValueKind == JsonValueKind.String)
                {
                    content = contentEl.GetString();
                }

                string finish = choice.TryGetProperty("finish_reason", out var fr) && fr.ValueKind == JsonValueKind.String
                    ? fr.GetString() ?? ""
                    : "";

                if (string.IsNullOrWhiteSpace(content))
                    return (false, null, false, 200, $"Boş yanıt (finish_reason={finish}). Düşünme tokenları kotayı tüketmiş olabilir.");

                return (true, content, finish == "length", 200, "");
            }
            catch (Exception ex)
            {
                // Zaman aşımı / ağ / JSON hatasında diğer modele geçilebilsin
                return (false, null, false, 0, ex.Message);
            }
        }

        private static (string reply, string speech) SplitReply(string full)
        {
            full = ThinkRegex.Replace(full, "").Trim();

            string reply = full;
            string speech = "";

            var m = SeparatorRegex.Match(full);
            if (m.Success)
            {
                reply = full[..m.Index].Trim();
                speech = full[(m.Index + m.Length)..].Trim();
                // Model ayracı yanlışlıkla tekrar yazdıysa temizle
                speech = SeparatorRegex.Replace(speech, " ").Trim();
            }

            if (string.IsNullOrWhiteSpace(speech))
                speech = BuildFallbackSpeech(reply);

            return (reply, speech);
        }

        // Ayraç yoksa kelime ortasından değil, cümle sınırından keserek konuşma özeti üret
        private static string BuildFallbackSpeech(string reply)
        {
            string t = Regex.Replace(reply, @"[*_~`#>|]", " ");
            t = Regex.Replace(t, @"^\s*[•\-]\s+", "", RegexOptions.Multiline);
            t = Regex.Replace(t, @"[\uD83C-\uDBFF\uDC00-\uDFFF\u2600-\u27BF]", "");
            t = Regex.Replace(t, @"\s+", " ").Trim();

            var sentences = Regex.Split(t, @"(?<=[.!?])\s+");
            var sb = new StringBuilder();
            int count = 0;
            foreach (var s in sentences)
            {
                if (string.IsNullOrWhiteSpace(s)) continue;
                if (sb.Length + s.Length > 320 && sb.Length > 0) break;
                sb.Append(s).Append(' ');
                if (++count >= 3) break;
            }

            string result = sb.ToString().Trim();
            if (result.Length > 320)
            {
                int cut = result.LastIndexOf(' ', 320);
                result = result[..(cut > 0 ? cut : 320)];
            }
            return result;
        }
    }
}