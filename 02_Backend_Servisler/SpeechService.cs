using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Speech.Synthesis;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace MersiNova
{
    public class ElevenLabsVoiceItem
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public override string ToString() => $"{Name} — {Description}";
    }

    public class SpeechService : IDisposable
    {
        // NOT: MediaPlayer UI thread'de oluşturulmalı; bu sınıfı MainWindow/UI thread'inde new'leyin.
        private SpeechSynthesizer? _synth;
        private readonly MediaPlayer _mediaPlayer;
        private readonly HttpClient _http;
        private readonly string _cacheDir;

        private int _speakVersion;            // Üst üste gelen konuşma isteklerini ayırt eder
        private bool _isPlayingQueue;
        private bool _elevenLabsDisabled;     // Kredi/yetki hatasında oturum boyunca devre dışı
        private string _lastSpokenText = "";

        public const string EdgeVoiceName = "tr-TR-EmelNeural";

        // Ücretsiz planda API erişimine açık varsayılan (premade) sesler:
        public const string OptimalVoiceId = "EXAVITQu4vr4xnSDxMaL"; // Sarah (Doğal Kadın Sesi)
        public string ElevenLabsVoiceId { get; set; } = OptimalVoiceId;

        public static readonly List<ElevenLabsVoiceItem> AvailableVoices = new()
        {
            new ElevenLabsVoiceItem { Id = "EXAVITQu4vr4xnSDxMaL", Name = "Sarah", Description = "Doğal & Akıcı Kadın Sesi (Ücretsiz Plan Uyumlu)" },
            new ElevenLabsVoiceItem { Id = "pFZP5JQG7iQjIQuC4Bku", Name = "Lily", Description = "Sıcak & Net Kadın Sesi" },
            new ElevenLabsVoiceItem { Id = "onwK4e9ZLuTAKqWW03F9", Name = "Daniel", Description = "Profesyonel Erkek Sesi" }
        };

        public bool IsPlayingQueue => _isPlayingQueue;
        public bool IsVoiceEnabled { get; set; } = true;
        public event Action<bool>? SpeakingStateChanged;

        /// <summary>Son ses hatasının metni (teşhis için). MessageBox yerine buradan okuyabilirsiniz.</summary>
        public string? LastError { get; private set; }

        public string? ElevenLabsApiKey { get; private set; }
        public bool IsElevenLabsConfigured => !string.IsNullOrWhiteSpace(ElevenLabsApiKey);

        public string ActiveVoiceName => IsElevenLabsConfigured && !_elevenLabsDisabled
            ? "MersiNova Yapay Zeka Sesi (ElevenLabs Multilingual v2)"
            : "MersiNova Doğal Ses Motoru (Emel Neural)";

        public SpeechService()
        {
            _mediaPlayer = new MediaPlayer();
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            _http.DefaultRequestHeaders.Add("User-Agent", "MersiNova-AgriAI/2.0");

            string appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MersiNova", "AudioCache");
            Directory.CreateDirectory(appData);
            _cacheDir = appData;

            LoadElevenLabsConfig();
            InitSapiFallback();

            _mediaPlayer.MediaOpened += (s, e) =>
            {
                try { _mediaPlayer.SpeedRatio = 1.0; } catch { }
            };
            _mediaPlayer.MediaEnded += MediaPlayer_MediaEnded;
            _mediaPlayer.MediaFailed += (s, e) =>
            {
                LastError = "MediaPlayer ses dosyasını çalamadı: " + e.ErrorException?.Message;
                Debug.WriteLine(LastError);
                _isPlayingQueue = false;
                RaiseSpeaking(false);
                // Dosya çalınamadıysa çevrimdışı sese düş
                if (!string.IsNullOrWhiteSpace(_lastSpokenText))
                    SpeakWithSapi(_lastSpokenText);
            };
        }

        private void InitSapiFallback()
        {
            try
            {
                _synth = new SpeechSynthesizer();
                var voices = _synth.GetInstalledVoices().Where(v => v.Enabled).ToList();

                var turkish = voices.FirstOrDefault(v =>
                    v.VoiceInfo.Culture.Name.StartsWith("tr", StringComparison.OrdinalIgnoreCase));
                var female = voices.FirstOrDefault(v => v.VoiceInfo.Gender == VoiceGender.Female);

                if (turkish != null) _synth.SelectVoice(turkish.VoiceInfo.Name);
                else if (female != null) _synth.SelectVoice(female.VoiceInfo.Name);

                _synth.Rate = 1;
                _synth.Volume = 100;

                _synth.SpeakStarted += (s, e) => RaiseSpeaking(true);
                _synth.SpeakCompleted += (s, e) =>
                {
                    if (!e.Cancelled) RaiseSpeaking(false);
                };
            }
            catch (Exception ex)
            {
                _synth = null;
                Debug.WriteLine("SAPI başlatılamadı: " + ex.Message);
            }
        }

        // ───────────────────────── ElevenLabs anahtar yönetimi ─────────────────────────

        public void LoadElevenLabsConfig()
        {
            try
            {
                var pathsToCheck = new List<string>
                {
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "elevenlabs_key.txt"),
                    Path.Combine(Directory.GetCurrentDirectory(), "elevenlabs_key.txt"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MersiNova", "elevenlabs_key.txt")
                };

                // Çalışma dizininden proje ana klasörüne kadar (3 üst dizin) tara
                DirectoryInfo? dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                for (int i = 0; i < 4 && dir != null; i++)
                {
                    pathsToCheck.Add(Path.Combine(dir.FullName, "elevenlabs_key.txt"));
                    dir = dir.Parent;
                }

                foreach (var path in pathsToCheck.Distinct())
                {
                    if (!File.Exists(path)) continue;

                    foreach (var line in File.ReadAllLines(path))
                    {
                        string trimmed = line.Trim();
                        if (!trimmed.StartsWith("#") && !trimmed.StartsWith("//") &&
                            (trimmed.StartsWith("sk_") || trimmed.StartsWith("xi-")))
                        {
                            ElevenLabsApiKey = trimmed;
                            return;
                        }
                    }
                }
            }
            catch { }
        }

        public void SaveElevenLabsConfig(string apiKey, string? voiceId = null)
        {
            ElevenLabsApiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
            _elevenLabsDisabled = false;

            if (!string.IsNullOrWhiteSpace(voiceId))
                ElevenLabsVoiceId = voiceId.Trim();

            try
            {
                string appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MersiNova");
                Directory.CreateDirectory(appDataDir);
                File.WriteAllText(Path.Combine(appDataDir, "elevenlabs_key.txt"), ElevenLabsApiKey ?? "");

                try
                {
                    File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "elevenlabs_key.txt"), ElevenLabsApiKey ?? "");
                }
                catch { }
            }
            catch { }
        }

        // ───────────────────────── Ana konuşma akışı ─────────────────────────

        /// <summary>Çağıran taraf değişmedi: speech.SpeakAsync(text) şeklinde kullanılmaya devam eder.</summary>
        public async void SpeakAsync(string markdownText)
        {
            try
            {
                await SpeakCoreAsync(markdownText);
            }
            catch (Exception ex)
            {
                LastError = "Ses motoru hatası: " + ex.Message;
                Debug.WriteLine(LastError);
                RaiseSpeaking(false);
            }
        }

        private async Task SpeakCoreAsync(string markdownText)
        {
            if (!IsVoiceEnabled) return;

            string clean = CleanMarkdownForSpeech(markdownText);
            if (string.IsNullOrWhiteSpace(clean)) return;
            clean = LimitLength(clean, 1800);

            int version = Interlocked.Increment(ref _speakVersion);
            StopPlayback();
            _lastSpokenText = clean;

            // 1) ElevenLabs (yalnızca anahtar varsa ve kredisi bitmediyse)
            if (IsElevenLabsConfigured && !_elevenLabsDisabled)
            {
                string? elevenFile = await GetElevenLabsAudioAsync(clean);
                if (version != _speakVersion) return;
                if (elevenFile != null && PlayFile(elevenFile)) return;
            }

            // 2) Ücretsiz, anahtarsız Microsoft Edge Neural sesi (tr-TR-EmelNeural)
            string? edgeFile = await GetEdgeTtsAudioAsync(clean);
            if (version != _speakVersion) return;
            if (edgeFile != null && PlayFile(edgeFile)) return;

            // 3) Çevrimdışı System.Speech yedeği
            SpeakWithSapi(clean);
        }

        // ───────────────────────── Edge TTS (Emel) ─────────────────────────

        private async Task<string?> GetEdgeTtsAudioAsync(string text)
        {
            string hash = StableHash($"edge|{EdgeVoiceName}|{text}");
            string finalFile = Path.Combine(_cacheDir, $"edge_emel_{hash}.mp3");
            if (IsValidAudio(finalFile)) return finalFile;

            string txtFile = Path.Combine(_cacheDir, $"edge_txt_{hash}.txt");
            string partFile = Path.Combine(_cacheDir, $"edge_part_{hash}.mp3");

            try
            {
                // BOM'suz UTF-8: edge-tts başında BOM görürse metni bozabiliyor
                await File.WriteAllTextAsync(txtFile, text, new UTF8Encoding(false)).ConfigureAwait(false);

                var errors = new List<string>();
                foreach (var (exe, prefixArgs) in GetEdgeTtsLaunchers())
                {
                    TryDelete(partFile);
                    var (ok, err) = await RunEdgeTtsAsync(exe, prefixArgs, txtFile, partFile).ConfigureAwait(false);

                    // Üretim "başarılı" görünse bile dosyanın gerçekten oluştuğunu doğrula
                    if (ok && IsValidAudio(partFile))
                    {
                        File.Move(partFile, finalFile, overwrite: true);
                        return finalFile;
                    }
                    errors.Add($"{exe}: {err}");
                }

                LastError = "Edge-TTS ses üretemedi:\n" + string.Join("\n", errors);
                Debug.WriteLine(LastError);
                return null;
            }
            catch (Exception ex)
            {
                LastError = "Edge-TTS hatası: " + ex.Message;
                Debug.WriteLine(LastError);
                return null;
            }
            finally
            {
                TryDelete(txtFile);
                TryDelete(partFile);
            }
        }

        private static IEnumerable<(string exe, string[] prefixArgs)> GetEdgeTtsLaunchers()
        {
            var list = new List<(string, string[])>();
            string[] moduleArgs = { "-m", "edge_tts" };

            // Bilinen kurulum yolu
            const string knownPython = @"C:\Users\ASUS\AppData\Local\Programs\Python\Python314\python.exe";
            if (File.Exists(knownPython))
            {
                list.Add((knownPython, moduleArgs));
                string scriptExe = Path.Combine(Path.GetDirectoryName(knownPython)!, "Scripts", "edge-tts.exe");
                if (File.Exists(scriptExe)) list.Add((scriptExe, Array.Empty<string>()));
            }

            // %LOCALAPPDATA%\Programs\Python\Python3* altındaki diğer sürümler
            try
            {
                string root = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python");
                if (Directory.Exists(root))
                {
                    foreach (var d in Directory.GetDirectories(root, "Python3*").OrderByDescending(x => x))
                    {
                        string py = Path.Combine(d, "python.exe");
                        if (File.Exists(py) && !list.Any(l => l.Item1.Equals(py, StringComparison.OrdinalIgnoreCase)))
                            list.Add((py, moduleArgs));
                    }
                }
            }
            catch { }

            // PATH üzerindekiler
            list.Add(("python", moduleArgs));
            list.Add(("py", new[] { "-3", "-m", "edge_tts" }));
            list.Add(("edge-tts", Array.Empty<string>()));

            return list;
        }

        private static async Task<(bool ok, string error)> RunEdgeTtsAsync(
            string exe, string[] prefixArgs, string textFile, string outFile)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                StandardErrorEncoding = Encoding.UTF8,
                StandardOutputEncoding = Encoding.UTF8
            };

            foreach (var a in prefixArgs) psi.ArgumentList.Add(a);
            psi.ArgumentList.Add("--voice");
            psi.ArgumentList.Add(EdgeVoiceName);
            psi.ArgumentList.Add("--file");
            psi.ArgumentList.Add(textFile);
            psi.ArgumentList.Add("--write-media");
            psi.ArgumentList.Add(outFile);

            // Türkçe karakterlerde Python'un konsol kodlamasından kaynaklı hataları önle
            psi.Environment["PYTHONUTF8"] = "1";
            psi.Environment["PYTHONIOENCODING"] = "utf-8";

            using var proc = new Process { StartInfo = psi };
            try
            {
                proc.Start();
            }
            catch (Exception ex)
            {
                return (false, ex.Message); // exe bulunamadı vb.
            }

            // stdout/stderr aynı anda okunmazsa tampon dolunca süreç kilitlenir
            var errTask = proc.StandardError.ReadToEndAsync();
            var outTask = proc.StandardOutput.ReadToEndAsync();

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            try
            {
                await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(true); } catch { }
                return (false, "Zaman aşımı (40 sn). İnternet bağlantısını kontrol edin.");
            }

            string err = await errTask.ConfigureAwait(false);
            await outTask.ConfigureAwait(false);
            return (proc.ExitCode == 0, string.IsNullOrWhiteSpace(err) ? $"ExitCode={proc.ExitCode}" : err.Trim());
        }

        // ───────────────────────── ElevenLabs (isteğe bağlı) ─────────────────────────

        private async Task<string?> GetElevenLabsAudioAsync(string cleanText)
        {
            if (!IsElevenLabsConfigured) return null;

            try
            {
                string hash = StableHash($"eleven|{ElevenLabsVoiceId}|{cleanText}");
                string cachedFile = Path.Combine(_cacheDir, $"eleven_{ElevenLabsVoiceId}_{hash}.mp3");
                if (IsValidAudio(cachedFile)) return cachedFile;

                string url = $"https://api.elevenlabs.io/v1/text-to-speech/{ElevenLabsVoiceId}?output_format=mp3_44100_128";
                using var request = new HttpRequestMessage(HttpMethod.Post, url);
                request.Headers.Add("xi-api-key", ElevenLabsApiKey!.Trim());
                request.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("audio/mpeg"));

                var payload = new
                {
                    text = cleanText,
                    model_id = "eleven_multilingual_v2",
                    voice_settings = new { stability = 0.50, similarity_boost = 0.80, style = 0.0, use_speaker_boost = true, speed = 1.0 }
                };
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                {
                    byte[] audio = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    if (audio.Length > 512)
                    {
                        await File.WriteAllBytesAsync(cachedFile, audio).ConfigureAwait(false);
                        return cachedFile;
                    }
                }
                else
                {
                    // Kredi bitti / yetki yok / limit: uyarı kutusu açma, oturum boyunca Edge sesine geç
                    int code = (int)response.StatusCode;
                    if (code is 401 or 402 or 403 or 429)
                        _elevenLabsDisabled = true;
                    LastError = $"ElevenLabs HTTP {code}";
                }
            }
            catch (Exception ex)
            {
                LastError = "ElevenLabs hatası: " + ex.Message;
            }

            return null;
        }

        // ───────────────────────── Oynatma ─────────────────────────

        private bool PlayFile(string path)
        {
            try
            {
                if (!IsValidAudio(path)) return false;

                bool started = false;
                RunOnUi(() =>
                {
                    StopMedia();
                    _mediaPlayer.Open(new Uri(path, UriKind.Absolute));
                    _mediaPlayer.Volume = 1.0;
                    _mediaPlayer.Play();
                    _isPlayingQueue = true;
                    started = true;
                });

                if (started) RaiseSpeaking(true);
                return started;
            }
            catch (Exception ex)
            {
                LastError = "Oynatma hatası: " + ex.Message;
                Debug.WriteLine(LastError);
                _isPlayingQueue = false;
                RaiseSpeaking(false);
                return false;
            }
        }

        private void MediaPlayer_MediaEnded(object? sender, EventArgs e)
        {
            _isPlayingQueue = false;
            RaiseSpeaking(false);
        }

        private void SpeakWithSapi(string text)
        {
            try
            {
                if (_synth == null) return;
                _synth.SpeakAsyncCancelAll();
                _synth.SpeakAsync(text);
            }
            catch (Exception ex)
            {
                LastError = "SAPI hatası: " + ex.Message;
                RaiseSpeaking(false);
            }
        }

        public void Stop()
        {
            Interlocked.Increment(ref _speakVersion); // bekleyen üretim işlerini geçersiz kıl
            StopPlayback();
            RaiseSpeaking(false);
        }

        private void StopPlayback()
        {
            _isPlayingQueue = false;
            try { RunOnUi(StopMedia); } catch { }
            try { _synth?.SpeakAsyncCancelAll(); } catch { }
        }

        private void StopMedia()
        {
            try
            {
                _mediaPlayer.Stop();
                _mediaPlayer.Close();
            }
            catch { }
        }

        // ───────────────────────── Yardımcılar ─────────────────────────

        private static void RunOnUi(Action action)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess())
                action();
            else
                dispatcher.Invoke(action);
        }

        private void RaiseSpeaking(bool speaking)
        {
            try { RunOnUi(() => SpeakingStateChanged?.Invoke(speaking)); } catch { }
        }

        private static bool IsValidAudio(string path)
        {
            try
            {
                return File.Exists(path) && new FileInfo(path).Length > 512;
            }
            catch { return false; }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        // string.GetHashCode() .NET Core'da her çalıştırmada değişir; önbellek için kalıcı hash gerekli
        private static string StableHash(string input)
        {
            byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
            return Convert.ToHexString(bytes, 0, 8);
        }

        private static string LimitLength(string text, int max)
        {
            if (text.Length <= max) return text;
            string cut = text[..max];
            int idx = cut.LastIndexOfAny(new[] { '.', '!', '?' });
            return idx > max / 2 ? cut[..(idx + 1)] : cut;
        }

        public static string CleanMarkdownForSpeech(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";

            string clean = text;

            // Ayraç kalıntılarını at
            clean = Regex.Replace(clean, @"=+\s*SES[_\s\-]?[OÖ]ZET[Iİıi]\s*=+", " ", RegexOptions.IgnoreCase);

            // Madde işaretlerini (satır başı) önce temizle
            clean = Regex.Replace(clean, @"^[\s]*[•\-\*]\s+", "", RegexOptions.Multiline);

            // Kısaltma ve birimleri akıcı Türkçeye çevir
            clean = Regex.Replace(clean, @"(\d+)\s*°C", "$1 derece");
            clean = Regex.Replace(clean, @"(\d+)\s*km/s", "$1 kilometre");
            clean = Regex.Replace(clean, @"%\s*(\d+)", "yüzde $1");
            clean = Regex.Replace(clean, @"(\d+)\s*mm\b", "$1 milimetre");
            clean = Regex.Replace(clean, @"(\d+)\s*kg\b", "$1 kilogram");
            clean = Regex.Replace(clean, @"(\d+)\s*da\b", "$1 dekar");
            clean = Regex.Replace(clean, @"(\d+)\s*ha\b", "$1 hektar");
            clean = Regex.Replace(clean, @"[₺]\s*(\d+)", "$1 lira");
            clean = Regex.Replace(clean, @"(\d+)\s*TL\b", "$1 lira");
            clean = Regex.Replace(clean, @"(\d)\s*[-–]\s*(\d)", "$1 ile $2");
            clean = Regex.Replace(clean, @"\bSQL\b", "veritabanı");
            clean = Regex.Replace(clean, @"\bYOLOv8\b", "Yolo ve sekiz");
            clean = Regex.Replace(clean, @"\bAI\b", "yapay zeka");

            // Markdown ve takılmaya yol açan işaretleri sil
            clean = Regex.Replace(clean, @"[*_~`#>|]", " ");
            clean = Regex.Replace(clean, @"[\[\]\(\)\{\}]", " ");
            clean = Regex.Replace(clean, @"[\uD83C-\uDBFF\uDC00-\uDFFF\u2600-\u27BF]", "");
            clean = Regex.Replace(clean, @"\s+", " ").Trim();
            return clean;
        }

        public void Dispose()
        {
            try
            {
                Interlocked.Increment(ref _speakVersion);
                StopPlayback();
                _mediaPlayer.Close();
                _synth?.Dispose();
                _http.Dispose();
            }
            catch { }
        }
    }
}