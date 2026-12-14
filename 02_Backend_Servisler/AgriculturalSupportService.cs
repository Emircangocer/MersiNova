using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace MersiNova
{
    public class AgriculturalSupportItem
    {
        public int Id { get; set; }
        public string DestekAdi { get; set; } = string.Empty;
        public string Kategori { get; set; } = string.Empty;
        public string Bolge { get; set; } = "Türkiye Geneli";
        public List<string> UygunIller { get; set; } = new() { "Tümü" };
        public List<string> UygunUrunler { get; set; } = new() { "Tümü" };
        public DateTime BaslangicTarihi { get; set; }
        public DateTime BitisTarihi { get; set; }
        public double BazDestekTutari { get; set; } = 310.0;
        public double Katsayi { get; set; } = 1.0;
        public string KatsayiAciklama { get; set; } = string.Empty;
        public double BirimDestekTutari { get; set; }
        public string BasvuruYeri { get; set; } = string.Empty;
        public string Aciklama { get; set; } = string.Empty;
        public string ResmiLink { get; set; } = string.Empty;
        public double MinAlanDekar { get; set; } = 0;

        [JsonIgnore]
        public double ToplamDonum { get; set; }

        [JsonIgnore]
        public bool ResmiLinkDogrulandiMi { get; set; }

        [JsonIgnore]
        public string GuvenliResmiLink => AgriculturalSupportService.GetSafeOfficialUrl(ResmiLink);

        [JsonIgnore]
        public double TahminiToplamDestek => Math.Round(BirimDestekTutari * ToplamDonum, 2);

        [JsonIgnore]
        public int KalanGun => BitisTarihi == default ? -1 : (BitisTarihi.Date - DateTime.Today).Days;

        [JsonIgnore]
        public bool SuresiDolduMu => BitisTarihi == default || BitisTarihi.Date < DateTime.Today;

        [JsonIgnore]
        public bool BaslamadiMi => !SuresiDolduMu && BaslangicTarihi != default && DateTime.Today < BaslangicTarihi.Date;

        [JsonIgnore]
        public bool AktifMi => !SuresiDolduMu && (BaslangicTarihi == default || DateTime.Today >= BaslangicTarihi.Date);

        [JsonIgnore]
        public bool AcilBildirimMi => AktifMi && KalanGun >= 0 && KalanGun <= 15;

        [JsonIgnore]
        public bool BolgeselOzelMi =>
            UygunIller != null &&
            UygunIller.Count > 0 &&
            !UygunIller.Any(AgriculturalSupportService.IsAllToken);

        [JsonIgnore]
        public string DurumRozeti
        {
            get
            {
                if (SuresiDolduMu) return "Süresi Doldu";
                if (BaslamadiMi) return $"Başlamasına {(BaslangicTarihi.Date - DateTime.Today).Days} Gün Var";
                if (KalanGun == 0) return "SON GÜN!";
                if (KalanGun <= 15) return $"ACİL • Son {KalanGun} Gün";
                return $"Aktif • {KalanGun} Gün Kaldı";
            }
        }

        [JsonIgnore]
        public string TarihAraligiText => $"{BaslangicTarihi:dd.MM.yyyy} - {BitisTarihi:dd.MM.yyyy}";

        [JsonIgnore]
        public string BirimTutarText => BirimDestekTutari % 1 == 0
            ? $"{BirimDestekTutari:N0} ₺/Da"
            : $"{BirimDestekTutari:N1} ₺/Da";

        [JsonIgnore]
        public string TahminiTutarText => ToplamDonum > 0
            ? $"{TahminiToplamDestek:N0} ₺"
            : BirimTutarText;

        [JsonIgnore]
        public string HesaplamaDetayText => ToplamDonum > 0
            ? $"{ToplamDonum:N1} Da × {BirimTutarText}"
            : $"Birim: {BirimTutarText} (Parsel alanı bekleniyor)";

        [JsonIgnore]
        public string KatsayiDetayText => !string.IsNullOrWhiteSpace(KatsayiAciklama)
            ? KatsayiAciklama
            : (Katsayi > 0 && BazDestekTutari > 0
                ? $"Katsayı: {Katsayi:0.##}× ({BazDestekTutari:N0} ₺/Da baz)"
                : BirimTutarText);

        [JsonIgnore]
        public string TahminiKazancText => ToplamDonum > 0
            ? $"{TahminiToplamDestek:N0} ₺ ({ToplamDonum:N1} Da × {BirimTutarText})"
            : $"{BirimTutarText} (Alan girilmedi)";

        internal AgriculturalSupportItem CloneWithContext(double toplamDonum, bool linkValid, string safeLink)
        {
            return new AgriculturalSupportItem
            {
                Id = Id,
                DestekAdi = DestekAdi,
                Kategori = Kategori,
                Bolge = string.IsNullOrWhiteSpace(Bolge) ? "Türkiye Geneli" : Bolge,
                UygunIller = UygunIller != null && UygunIller.Count > 0 ? new List<string>(UygunIller) : new List<string> { "Tümü" },
                UygunUrunler = UygunUrunler != null && UygunUrunler.Count > 0 ? new List<string>(UygunUrunler) : new List<string> { "Tümü" },
                BaslangicTarihi = BaslangicTarihi,
                BitisTarihi = BitisTarihi,
                BazDestekTutari = BazDestekTutari,
                Katsayi = Katsayi,
                KatsayiAciklama = KatsayiAciklama,
                BirimDestekTutari = BirimDestekTutari,
                BasvuruYeri = BasvuruYeri,
                Aciklama = Aciklama,
                ResmiLink = safeLink,
                ResmiLinkDogrulandiMi = linkValid,
                MinAlanDekar = MinAlanDekar,
                ToplamDonum = toplamDonum
            };
        }
    }

    public static class AgriculturalSupportService
    {
        public const string DefaultOfficialUrl = "https://www.tarimorman.gov.tr/Konular/Tarimsal-Destekler";
        public const string DefaultEdevletUrl = "https://www.turkiye.gov.tr/tarim-ve-orman-bakanligi";

        // Bilinen eski / 404 veren alt sayfalar
        private static readonly string[] KnownBrokenUrls =
        {
            "https://www.turkiye.gov.tr/tarim-ve-orman-bakanligi-ciftci-kayit-sistemi"
        };

        // GitHub repondaki canlı JSON adresi (Otonom bot burayı her gece günceller)
        private const string RemoteJsonUrl =
            "https://raw.githubusercontent.com/Emircangocer/MersiNova/master/04_Assets_ve_Scriptler/destekler_2026.json";

        private static readonly string LocalDataPath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            "04_Assets_ve_Scriptler",
            "destekler_2026.json");

        private static readonly HttpClient _http = CreateHttpClient(TimeSpan.FromSeconds(10));
        private static readonly HttpClient _probeHttp = CreateHttpClient(TimeSpan.FromSeconds(4));

        private static readonly JsonSerializerOptions ReadJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private static readonly JsonSerializerOptions WriteJsonOptions = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private static readonly object _cacheLock = new();
        private static readonly SemaphoreSlim _syncLock = new(1, 1);
        private static readonly TimeSpan RemoteSyncCooldown = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan UrlProbeCacheTtl = TimeSpan.FromMinutes(30);

        private static readonly ConcurrentDictionary<string, (bool IsReachable, DateTime CheckedUtc)> _urlProbeCache =
            new(StringComparer.OrdinalIgnoreCase);

        private static string? _cachedDataPath;
        private static DateTime _cachedFileWriteTimeUtc;
        private static List<AgriculturalSupportItem>? _cachedRawItems;
        private static DateTime _lastRemoteSyncUtc = DateTime.MinValue;

        private static HttpClient CreateHttpClient(TimeSpan timeout)
        {
            var handler = new HttpClientHandler { AllowAutoRedirect = true };
            var client = new HttpClient(handler) { Timeout = timeout };
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) MersiNova/2026");
            return client;
        }

        internal static string NormalizeTr(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            return text.Trim()
                .ToUpper(new CultureInfo("tr-TR"))
                .Replace('İ', 'I')
                .Replace('I', 'I')
                .Replace('Ş', 'S')
                .Replace('Ğ', 'G')
                .Replace('Ü', 'U')
                .Replace('Ö', 'O')
                .Replace('Ç', 'C');
        }

        internal static bool IsAllToken(string? value)
        {
            string norm = NormalizeTr(value);
            return string.IsNullOrEmpty(norm)
                || norm == "TUMU"
                || norm == "TUM URUNLER"
                || norm == "TURKIYE GENELI"
                || norm == "ALL";
        }

        /// <summary>
        /// Resmi başvuru bağlantısının güvenli bir HTTP/HTTPS URL'si olup olmadığını doğrular.
        /// </summary>
        public static bool TryValidateOfficialUrl(string? rawUrl, out string safeUrl)
        {
            safeUrl = DefaultOfficialUrl;
            if (string.IsNullOrWhiteSpace(rawUrl))
                return false;

            string trimmed = rawUrl.Trim();
            if (trimmed.Any(char.IsWhiteSpace) || trimmed.Any(char.IsControl))
                return false;

            // Bilinen 404 veren eski alt sayfaları güvenli resmi portala yönlendir
            foreach (string broken in KnownBrokenUrls)
            {
                if (string.Equals(trimmed.TrimEnd('/'), broken.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
                {
                    safeUrl = DefaultEdevletUrl;
                    return false;
                }
            }

            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
                return false;

            bool isHttpScheme = uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                             || uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);

            if (!isHttpScheme || string.IsNullOrWhiteSpace(uri.Host) || !uri.Host.Contains('.') || uri.IsLoopback)
                return false;

            safeUrl = uri.AbsoluteUri;
            return true;
        }

        /// <summary>
        /// Geçerli resmi başvuru linkini döndürür; eksik veya hatalıysa doğrulanmış Bakanlık portalına yönlendirir.
        /// </summary>
        public static string GetSafeOfficialUrl(string? rawUrl)
            => TryValidateOfficialUrl(rawUrl, out string safeUrl) ? safeUrl : safeUrl;

        private static string GetVerifiedPortalFallback(string? candidateUrl)
        {
            if (!string.IsNullOrWhiteSpace(candidateUrl) &&
                candidateUrl.Contains("turkiye.gov.tr", StringComparison.OrdinalIgnoreCase))
            {
                return DefaultEdevletUrl;
            }
            return DefaultOfficialUrl;
        }

        /// <summary>
        /// Tarayıcıda açmadan önce bağlantıyı arka planda HEAD/GET isteğiyle doğrular;
        /// 404 veya sunucu hatası dönerse aktif resmi portal URL'sine güvenli geçiş yapar.
        /// </summary>
        public static async Task<(string Url, bool RedirectedToPortal, string Note)> ResolveReachableOfficialUrlAsync(string? rawUrl)
        {
            if (!TryValidateOfficialUrl(rawUrl, out string candidateUrl))
            {
                return (candidateUrl, true, "Bağlantı eksik veya güncel olmadığı için doğrulanmış resmi portala yönlendirildi.");
            }

            if (_urlProbeCache.TryGetValue(candidateUrl, out var cached) &&
                (DateTime.UtcNow - cached.CheckedUtc) < UrlProbeCacheTtl)
            {
                if (cached.IsReachable)
                    return (candidateUrl, false, "Bağlantı aktif olarak doğrulandı.");

                string fallback = GetVerifiedPortalFallback(candidateUrl);
                return (fallback, true, "Alt sayfa erişilemediği (404) için doğrulanmış resmi portala yönlendirildi.");
            }

            try
            {
                bool isOk = await ProbeUrlAsync(candidateUrl).ConfigureAwait(false);
                _urlProbeCache[candidateUrl] = (isOk, DateTime.UtcNow);

                if (isOk)
                    return (candidateUrl, false, "HTTP 200 ile doğrulandı.");

                string fallback = GetVerifiedPortalFallback(candidateUrl);
                return (fallback, true, "Bağlantı 404/hata döndüğü için doğrulanmış resmi portala yönlendirildi.");
            }
            catch
            {
                // Ağ geçici olarak erişilemiyorsa (çevrimdışı vb.) yine geçerli URL'yi açmaya izin ver
                return (candidateUrl, false, "Ön kontrol zaman aşımına uğradı; doğrulanmış URL tarayıcıda açılıyor.");
            }
        }

        private static async Task<bool> ProbeUrlAsync(string url)
        {
            using (var headReq = new HttpRequestMessage(HttpMethod.Head, url))
            using (var headResp = await _probeHttp.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                if ((int)headResp.StatusCode >= 200 && (int)headResp.StatusCode < 400)
                    return true;

                if (headResp.StatusCode == HttpStatusCode.NotFound || headResp.StatusCode == HttpStatusCode.Gone)
                    return false;

                // Bazı kamu portalları (örn. e-Devlet) HEAD isteğine 405/403 dönebilir; hafif GET ile tekrar dene
                if (headResp.StatusCode != HttpStatusCode.MethodNotAllowed && headResp.StatusCode != HttpStatusCode.Forbidden)
                    return (int)headResp.StatusCode < 500;
            }

            using var getReq = new HttpRequestMessage(HttpMethod.Get, url);
            using var getResp = await _probeHttp.SendAsync(getReq, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);

            if ((int)getResp.StatusCode >= 200 && (int)getResp.StatusCode < 400)
                return true;

            if (getResp.StatusCode == HttpStatusCode.NotFound || getResp.StatusCode == HttpStatusCode.Gone)
                return false;

            return (int)getResp.StatusCode < 500;
        }

        /// <summary>
        /// Kaydın geçerli ve başvuru süresinin henüz dolmamış olup olmadığını kontrol eder.
        /// </summary>
        public static bool IsSupportValidAndActive(AgriculturalSupportItem? item, DateTime? referenceDate = null)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.DestekAdi))
                return false;

            DateTime today = (referenceDate ?? DateTime.Today).Date;

            if (item.BitisTarihi == default || item.BitisTarihi.Date < today)
                return false;

            if (item.BaslangicTarihi != default && item.BitisTarihi.Date < item.BaslangicTarihi.Date)
                return false;

            return true;
        }

        /// <summary>
        /// Verilen parsel listesi ve üst bar konum metninden aktif illeri çıkarır.
        /// </summary>
        public static List<string> ExtractActiveProvinces(IEnumerable<FarmerParcelInfo>? parcels, string? selectedLocation = null)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            void TryAddProvince(string? raw)
            {
                if (string.IsNullOrWhiteSpace(raw)) return;
                string candidate = raw.Split(new[] { '/', '-', ',', '(' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim();
                string norm = NormalizeTr(candidate);
                if (!string.IsNullOrEmpty(norm) && seen.Add(norm))
                    result.Add(candidate);
            }

            if (parcels != null)
            {
                foreach (var p in parcels)
                    TryAddProvince(p?.Il);
            }

            if (result.Count == 0 && !string.IsNullOrWhiteSpace(selectedLocation))
            {
                TryAddProvince(selectedLocation);
            }

            return result;
        }

        private static bool MatchesProvince(AgriculturalSupportItem item, HashSet<string> activeProvinceNorms)
        {
            if (activeProvinceNorms.Count == 0)
                return true;

            if (item.UygunIller == null || item.UygunIller.Count == 0)
                return true;

            foreach (var il in item.UygunIller)
            {
                if (IsAllToken(il))
                    return true;

                string normIl = NormalizeTr(il);
                if (activeProvinceNorms.Contains(normIl))
                    return true;
            }

            return false;
        }

        private static bool MatchesCrop(AgriculturalSupportItem item, List<string> cropTokenNorms)
        {
            if (cropTokenNorms.Count == 0)
                return true;

            if (item.UygunUrunler == null || item.UygunUrunler.Count == 0)
                return true;

            foreach (var urun in item.UygunUrunler)
            {
                if (IsAllToken(urun))
                    return true;

                string normUrun = NormalizeTr(urun);
                foreach (var token in cropTokenNorms)
                {
                    if (normUrun.Contains(token, StringComparison.Ordinal) ||
                        token.Contains(normUrun, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static List<string> ParseCropTokens(string? selectedCrop)
        {
            if (IsAllToken(selectedCrop))
                return new List<string>();

            return selectedCrop!
                .Split(new[] { '/', ',', '(', ')', '-', '&' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(NormalizeTr)
                .Where(t => t.Length >= 2 && !IsAllToken(t))
                .Distinct()
                .ToList();
        }

        private static string ResolveExistingDataPath()
        {
            if (!string.IsNullOrEmpty(_cachedDataPath) && File.Exists(_cachedDataPath))
                return _cachedDataPath;

            if (File.Exists(LocalDataPath))
                return _cachedDataPath = LocalDataPath;

            string cwdCandidate = Path.Combine(Directory.GetCurrentDirectory(), "04_Assets_ve_Scriptler", "destekler_2026.json");
            if (File.Exists(cwdCandidate))
                return _cachedDataPath = cwdCandidate;

            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            for (int i = 0; i < 4 && dir != null; i++, dir = dir.Parent)
            {
                string parentCandidate = Path.Combine(dir.FullName, "04_Assets_ve_Scriptler", "destekler_2026.json");
                if (File.Exists(parentCandidate))
                    return _cachedDataPath = parentCandidate;
            }

            return LocalDataPath;
        }

        private static void InvalidateCache()
        {
            lock (_cacheLock)
            {
                _cachedRawItems = null;
                _cachedFileWriteTimeUtc = DateTime.MinValue;
            }
        }

        private static List<AgriculturalSupportItem> LoadRawSupportsCached()
        {
            string readPath = ResolveExistingDataPath();
            if (!File.Exists(readPath))
                return new List<AgriculturalSupportItem>();

            DateTime lastWriteUtc = File.GetLastWriteTimeUtc(readPath);

            lock (_cacheLock)
            {
                if (_cachedRawItems != null && _cachedFileWriteTimeUtc == lastWriteUtc)
                    return _cachedRawItems;
            }

            try
            {
                string json = File.ReadAllText(readPath);
                var parsed = JsonSerializer.Deserialize<List<AgriculturalSupportItem>>(json, ReadJsonOptions)
                             ?? new List<AgriculturalSupportItem>();

                lock (_cacheLock)
                {
                    _cachedRawItems = parsed;
                    _cachedFileWriteTimeUtc = lastWriteUtc;
                }

                return parsed;
            }
            catch
            {
                return new List<AgriculturalSupportItem>();
            }
        }

        /// <summary>
        /// Önce GitHub'daki güncel listeyi kontrol eder (eski şemalı uzak veri yerel veriyi ezmez),
        /// ardından seçili konum ve ürünlere göre aktif destekleri döndürür.
        /// </summary>
        public static async Task<List<AgriculturalSupportItem>> GetLatestSupportsAsync(
            IEnumerable<FarmerParcelInfo>? parcels = null,
            bool forceRefresh = false,
            string? selectedLocation = null,
            string? selectedCrop = null)
        {
            await SyncFromRemoteAsync(forceRefresh).ConfigureAwait(false);
            return await Task.Run(() => GetAllSupports(parcels, selectedLocation, selectedCrop)).ConfigureAwait(false);
        }

        private static async Task SyncFromRemoteAsync(bool forceRefresh)
        {
            if (!forceRefresh && (DateTime.UtcNow - _lastRemoteSyncUtc) < RemoteSyncCooldown)
                return;

            await _syncLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!forceRefresh && (DateTime.UtcNow - _lastRemoteSyncUtc) < RemoteSyncCooldown)
                    return;

                string remoteJson = await _http.GetStringAsync(RemoteJsonUrl).ConfigureAwait(false);
                var parsed = JsonSerializer.Deserialize<List<AgriculturalSupportItem>>(remoteJson, ReadJsonOptions);

                if (parsed != null && parsed.Count > 0)
                {
                    // Uzak veri henüz yeni bölgesel şemaya (UygunIller / Katsayi) geçmemişse yerel güncel veriyi ezme
                    bool remoteHasRegionalSchema = parsed.Any(x => x.UygunIller != null && x.UygunIller.Any(il => !IsAllToken(il)));
                    var localExisting = LoadRawSupportsCached();
                    bool localHasRegionalSchema = localExisting.Any(x => x.UygunIller != null && x.UygunIller.Any(il => !IsAllToken(il)));

                    if (localHasRegionalSchema && !remoteHasRegionalSchema)
                    {
                        _lastRemoteSyncUtc = DateTime.UtcNow;
                        return;
                    }

                    DateTime today = DateTime.Today;
                    var activeOnly = parsed
                        .Where(x => IsSupportValidAndActive(x, today))
                        .Select(x =>
                        {
                            bool valid = TryValidateOfficialUrl(x.ResmiLink, out string safeLink);
                            return x.CloneWithContext(0, valid, safeLink);
                        })
                        .ToList();

                    if (activeOnly.Count > 0)
                    {
                        string cleanJson = JsonSerializer.Serialize(activeOnly, WriteJsonOptions);
                        Directory.CreateDirectory(Path.GetDirectoryName(LocalDataPath)!);
                        await File.WriteAllTextAsync(LocalDataPath, cleanJson).ConfigureAwait(false);
                        _cachedDataPath = LocalDataPath;
                        InvalidateCache();
                    }

                    _lastRemoteSyncUtc = DateTime.UtcNow;
                }
            }
            catch
            {
                // İnternet yoksa veya GitHub erişilemezse mevcut yerel dosyadan devam et
            }
            finally
            {
                _syncLock.Release();
            }
        }

        public static List<AgriculturalSupportItem> GetAllSupports(
            IEnumerable<FarmerParcelInfo>? parcels = null,
            string? selectedLocation = null,
            string? selectedCrop = null)
        {
            double toplamDonum = HesaplaToplamDonum(parcels);
            var rawList = LoadRawSupportsCached();
            if (rawList.Count == 0)
                return new List<AgriculturalSupportItem>();

            var activeProvinces = ExtractActiveProvinces(parcels, selectedLocation);
            var activeProvinceNorms = new HashSet<string>(activeProvinces.Select(NormalizeTr), StringComparer.Ordinal);
            var cropTokenNorms = ParseCropTokens(selectedCrop);

            DateTime today = DateTime.Today;
            var aktifDestekler = new List<AgriculturalSupportItem>(rawList.Count);

            foreach (var item in rawList)
            {
                // 1. Süresi biten veya geçersiz tarihli destekleri otomatik eler
                if (!IsSupportValidAndActive(item, today))
                    continue;

                // 2. Minimum alan şartı olan destekleri, parsel alanı girilmişse ve yetersizse eler
                if (toplamDonum > 0 && item.MinAlanDekar > toplamDonum)
                    continue;

                // 3. Seçili il/bölgeye uygun olmayan bölgesel destekleri eler
                if (!MatchesProvince(item, activeProvinceNorms))
                    continue;

                // 4. Seçili ürüne uygun olmayan destekleri eler
                if (!MatchesCrop(item, cropTokenNorms))
                    continue;

                // 5. Resmi başvuru linki eksik veya hatalıysa güvenli varsayılan portala yönlendir
                bool linkValid = TryValidateOfficialUrl(item.ResmiLink, out string safeLink);
                aktifDestekler.Add(item.CloneWithContext(toplamDonum, linkValid, safeLink));
            }

            return aktifDestekler
                .OrderByDescending(x => x.AcilBildirimMi)
                .ThenByDescending(x => x.BolgeselOzelMi)
                .ThenBy(x => x.BaslamadiMi ? 1 : 0)
                .ThenBy(x => x.BitisTarihi)
                .ToList();
        }

        public static async Task<List<AgriculturalSupportItem>> GetUrgentNotificationsAsync(
            IEnumerable<FarmerParcelInfo>? parcels = null,
            string? selectedLocation = null)
        {
            var latest = await GetLatestSupportsAsync(parcels, selectedLocation: selectedLocation).ConfigureAwait(false);
            return latest.Where(x => x.AcilBildirimMi).ToList();
        }

        public static double HesaplaToplamDonum(IEnumerable<FarmerParcelInfo>? parcels)
        {
            if (parcels == null) return 10.0;

            double sum = 0;
            int count = 0;
            foreach (var p in parcels)
            {
                count++;
                if (p.AlanDonum > 0) sum += p.AlanDonum;
                else if (p.AlanM2 > 0) sum += p.AlanM2 / 1000.0;
                else sum += 10.0;
            }

            return count == 0 ? 10.0 : Math.Round(sum, 2);
        }
    }
}
