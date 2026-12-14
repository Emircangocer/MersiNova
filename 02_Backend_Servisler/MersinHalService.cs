using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MersiNova
{
    /// <summary>
    /// Hal'de tek bir ürünün günlük fiyat satırı.
    /// </summary>
    public class HalFiyat
    {
        public string Sube { get; set; } = "";
        public string Kategori { get; set; } = "";
        public string Urun { get; set; } = "";
        public string Cinsi { get; set; } = "";
        public string Turu { get; set; } = "";
        public decimal MinFiyat { get; set; }
        public decimal MaxFiyat { get; set; }
        public decimal OrtFiyat { get; set; }
        public string Birim { get; set; } = "";

        public string UrunTamAdi => string.Equals(Urun, Cinsi, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(Cinsi)
            ? Urun
            : $"{Urun} - {Cinsi}";
    }

    public class HalFiyatSonucu
    {
        public string Sehir { get; set; } = "Mersin";
        public DateTime VeriTarihi { get; set; }
        public DateTime CekilmeZamani { get; set; }
        public List<HalFiyat> Fiyatlar { get; set; } = new();
        public string Kaynak { get; set; } = "Mersin Büyükşehir Belediyesi — Hal Fiyatları (mersin.bel.tr)";
        public bool IsUlusalFallback { get; set; }
    }

    /// <summary>
    /// Kullanıcının seçili/kayıtlı parselinin bulunduğu şehre (ile) göre dinamik olarak hal verisi çeker:
    /// - Mersin için doğrudan Mersin Büyükşehir Belediyesi resmi hal servisi (mersin.bel.tr) kullanılır.
    /// - Diğer iller için HepsiHal Açık Veri API (belediye halleri / ticaret borsaları, CC BY 4.0) kullanılır.
    /// - Dijital hal bülteni olmayan illerde T.C. Ticaret Bakanlığı Ulusal Hal Ortalaması (hal.gov.tr) yedeğine düşülür.
    /// </summary>
    public class MersinHalService
    {
        // Mersin Büyükşehir Belediyesi resmi hal uç noktası
        private const string MersinHalEndpoint = "https://www.mersin.bel.tr/hal-fiyatlari-day";
        private const string MersinHalReferer = "https://www.mersin.bel.tr/hal-fiyatlari";

        // Türkiye geneli açık veri hal API uç noktaları (hepsihal.com — CC BY 4.0)
        private const string HepsiHalMarketsUrl = "https://hepsihal.com/api/v1/markets";
        private const string HepsiHalPricesBase = "https://hepsihal.com/api/v1/prices";
        private const string UlusalHalSlug = "ulusal-hal-gov-tr";

        private static readonly Dictionary<string, string> MersinKategorileri = new()
        {
            { "3", "MEYVE" },
            { "4", "SEBZE" }
        };

        // Mersin ili hal şubeleri beyaz listesi
        private static readonly string[] MersinSubeleri =
        {
            "MERKEZ", "MERSİN", "ANAMUR", "BOZYAZI", "ERDEMLİ", "TARSUS", "SİLİFKE", "MUT",
            "GÜLNAR", "AYDINCIK", "ÇAMLIYAYLA", "MEZİTLİ", "YENİŞEHİR", "TOROSLAR", "AKDENİZ", "ÖREN"
        };

        private static readonly CultureInfo Tr = new("tr-TR");
        private static readonly HttpClient _http = CreateClient();

        private static readonly Regex RowRegex = new(@"<tr>(.*?)</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex CellRegex = new(@"<td[^>]*>(.*?)</td>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex TagRegex = new(@"<[^>]+>", RegexOptions.Compiled);

        // API kullanım politikasına uygun önbellekleme (en az 5 dk)
        private static readonly ConcurrentDictionary<string, (DateTime ExpiresAt, HalFiyatSonucu Data)> _cityCache = new();
        private static List<HepsiHalMarket>? _marketsCache;
        private static DateTime _marketsCacheExpiry = DateTime.MinValue;

        private sealed class HepsiHalMarket
        {
            public string Slug { get; set; } = "";
            public string Name { get; set; } = "";
            public string CityName { get; set; } = "";
            public string Type { get; set; } = "";
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) MersiNova/2.6");
            client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
            return client;
        }

        /// <summary>
        /// Belirtilen şehir (il) için güncel hal fiyatlarını dinamik olarak getirir.
        /// </summary>
        public async Task<HalFiyatSonucu> GetSehirHalFiyatlariAsync(string? sehir, bool forceRefresh = false)
        {
            string hedefSehir = string.IsNullOrWhiteSpace(sehir) ? "Mersin" : sehir.Trim();
            string cacheKey = NormalizeKey(hedefSehir);

            if (!forceRefresh && _cityCache.TryGetValue(cacheKey, out var cached) && DateTime.Now < cached.ExpiresAt)
            {
                return cached.Data;
            }

            HalFiyatSonucu sonuc;
            if (cacheKey == "MERSIN" || cacheKey == "ICEL")
            {
                sonuc = await GetMersinGuncelFiyatlarAsync(geriGunSayisi: 7);
                sonuc.Sehir = "Mersin";
            }
            else
            {
                sonuc = await GetHepsiHalSehirFiyatlariAsync(hedefSehir);
            }

            if (sonuc.Fiyatlar.Count > 0)
            {
                _cityCache[cacheKey] = (DateTime.Now.AddMinutes(5), sonuc);
            }

            return sonuc;
        }

        /// <summary>
        /// Eski çağrılarla uyumluluk: Mersin için güncel fiyatları getirir.
        /// </summary>
        public Task<HalFiyatSonucu> GetGuncelFiyatlarAsync(DateTime? tarih = null, int geriGunSayisi = 7)
            => GetMersinGuncelFiyatlarAsync(tarih, geriGunSayisi);

        /// <summary>
        /// Eski çağrılarla uyumluluk: Mersin için sadece limon fiyatlarını getirir.
        /// </summary>
        public async Task<HalFiyatSonucu> GetGuncelLimonFiyatlariAsync(int geriGunSayisi = 7)
        {
            var tum = await GetMersinGuncelFiyatlarAsync(null, geriGunSayisi);
            return new HalFiyatSonucu
            {
                Sehir = tum.Sehir,
                VeriTarihi = tum.VeriTarihi,
                CekilmeZamani = tum.CekilmeZamani,
                Kaynak = tum.Kaynak,
                IsUlusalFallback = tum.IsUlusalFallback,
                Fiyatlar = tum.Fiyatlar.Where(f => f.Urun.ToUpper(Tr).Contains("LİMON")).ToList()
            };
        }

        // ==================== MERSİN RESMİ BELEDİYE KAYNAĞI ====================

        private async Task<HalFiyatSonucu> GetMersinGuncelFiyatlarAsync(DateTime? tarih = null, int geriGunSayisi = 7)
        {
            DateTime gun = (tarih ?? DateTime.Today).Date;

            for (int i = 0; i <= geriGunSayisi; i++)
            {
                DateTime aranan = gun.AddDays(-i);
                var fiyatlar = await GetMersinGunlukFiyatlarAsync(aranan);
                if (fiyatlar.Count > 0)
                {
                    return new HalFiyatSonucu
                    {
                        Sehir = "Mersin",
                        VeriTarihi = aranan,
                        CekilmeZamani = DateTime.Now,
                        Fiyatlar = fiyatlar,
                        Kaynak = "Mersin Büyükşehir Belediyesi — Hal Fiyatları (mersin.bel.tr)",
                        IsUlusalFallback = false
                    };
                }
            }

            return new HalFiyatSonucu
            {
                Sehir = "Mersin",
                VeriTarihi = gun,
                CekilmeZamani = DateTime.Now,
                Kaynak = "Mersin Büyükşehir Belediyesi — Hal Fiyatları (mersin.bel.tr)"
            };
        }

        public async Task<List<HalFiyat>> GetMersinGunlukFiyatlarAsync(DateTime tarih)
        {
            var tasks = MersinKategorileri.Select(k => GetMersinKategoriAsync(tarih, k.Key, k.Value)).ToList();
            var sonuc = await Task.WhenAll(tasks);

            return sonuc.SelectMany(x => x)
                        .Where(f => MersinSubesiMi(f.Sube))
                        .OrderBy(f => f.Sube, StringComparer.Create(Tr, true))
                        .ThenBy(f => f.Urun, StringComparer.Create(Tr, true))
                        .ThenBy(f => f.Cinsi, StringComparer.Create(Tr, true))
                        .ToList();
        }

        private async Task<List<HalFiyat>> GetMersinKategoriAsync(DateTime tarih, string kategoriKodu, string kategoriAdi)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, MersinHalEndpoint)
            {
                Content = new FormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string, string>("published", tarih.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    new KeyValuePair<string, string>("product_category", kategoriKodu)
                })
            };
            req.Headers.Referrer = new Uri(MersinHalReferer);

            using var response = await _http.SendAsync(req);
            response.EnsureSuccessStatusCode();
            string html = await response.Content.ReadAsStringAsync();

            return ParseMersinTablo(html, kategoriAdi);
        }

        private static List<HalFiyat> ParseMersinTablo(string html, string kategoriAdi)
        {
            var liste = new List<HalFiyat>();
            if (string.IsNullOrWhiteSpace(html)) return liste;

            foreach (Match row in RowRegex.Matches(html))
            {
                var cells = CellRegex.Matches(row.Groups[1].Value)
                                     .Select(c => Temizle(c.Groups[1].Value))
                                     .ToList();

                // Beklenen sütunlar: ŞUBE | ÜRÜN | CİNSİ | TÜRÜ | Min | Mak | Ort | Birim
                if (cells.Count < 8) continue;

                liste.Add(new HalFiyat
                {
                    Sube = cells[0],
                    Kategori = kategoriAdi,
                    Urun = cells[1],
                    Cinsi = cells[2],
                    Turu = cells[3],
                    MinFiyat = ParseFiyat(cells[4]),
                    MaxFiyat = ParseFiyat(cells[5]),
                    OrtFiyat = ParseFiyat(cells[6]),
                    Birim = cells[7]
                });
            }

            return liste;
        }

        // ==================== TÜRKİYE GENELİ DİNAMİK ŞEHİR HAL KAYNAĞI (HEPSİHAL AÇIK VERİ API) ====================

        private async Task<HalFiyatSonucu> GetHepsiHalSehirFiyatlariAsync(string hedefSehir)
        {
            var markets = await GetHepsiHalMarketsAsync();
            string targetKey = NormalizeKey(hedefSehir);

            // Önce şehrin kendi toptancı hallerini bul
            var cityMarkets = markets
                .Where(m => NormalizeKey(m.CityName) == targetKey)
                .ToList();

            var halMarkets = cityMarkets
                .Where(m => m.Slug.Contains("hal", StringComparison.OrdinalIgnoreCase) &&
                            !m.Slug.Contains("ticaret-borsasi", StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Hal yoksa şehirdeki ticaret borsasını kullan
            var selectedMarkets = halMarkets.Count > 0 ? halMarkets : cityMarkets;

            bool isUlusalFallback = false;
            if (selectedMarkets.Count == 0)
            {
                isUlusalFallback = true;
                selectedMarkets = new List<HepsiHalMarket>
                {
                    new HepsiHalMarket
                    {
                        Slug = UlusalHalSlug,
                        Name = "Türkiye Ulusal Ortalama (hal.gov.tr)",
                        CityName = "Türkiye"
                    }
                };
            }

            // Çok sayıda şubesi olan illerde (ör. Antalya'nın 8 hali) en fazla 4 ana hali paralel çek
            var marketsToQuery = selectedMarkets
                .OrderByDescending(m => m.Slug.Contains("merkez", StringComparison.OrdinalIgnoreCase) || m.Slug.EndsWith("-hal", StringComparison.OrdinalIgnoreCase))
                .Take(4)
                .ToList();

            var tasks = marketsToQuery.Select(FetchHepsiHalMarketPricesAsync).ToList();
            var results = await Task.WhenAll(tasks);

            var allItems = new List<HalFiyat>();
            var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DateTime latestDate = DateTime.MinValue;

            foreach (var r in results)
            {
                allItems.AddRange(r.Items);
                if (!string.IsNullOrWhiteSpace(r.SourceName))
                    sources.Add(r.SourceName);
                if (r.LatestDate > latestDate)
                    latestDate = r.LatestDate;
            }

            // Eğer şehirdeki hal boş döndüyse ulusal ortalamaya düş
            if (allItems.Count == 0 && !isUlusalFallback)
            {
                isUlusalFallback = true;
                var ulusal = await FetchHepsiHalMarketPricesAsync(new HepsiHalMarket
                {
                    Slug = UlusalHalSlug,
                    Name = "Türkiye Ulusal Ortalama (hal.gov.tr)",
                    CityName = "Türkiye"
                });
                allItems.AddRange(ulusal.Items);
                if (!string.IsNullOrWhiteSpace(ulusal.SourceName))
                    sources.Add(ulusal.SourceName);
                if (ulusal.LatestDate > latestDate)
                    latestDate = ulusal.LatestDate;
            }

            string kaynakMetni = isUlusalFallback
                ? "Kaynak: hepsihal.com — T.C. Ticaret Bakanlığı Ulusal Hal Ortalaması (hal.gov.tr)"
                : sources.Count > 0
                    ? $"Kaynak: hepsihal.com — {string.Join(", ", sources.Take(2))}"
                    : $"Kaynak: hepsihal.com — {hedefSehir} Hal Fiyatları";

            return new HalFiyatSonucu
            {
                Sehir = hedefSehir,
                VeriTarihi = latestDate == DateTime.MinValue ? DateTime.Today : latestDate,
                CekilmeZamani = DateTime.Now,
                Fiyatlar = allItems
                    .OrderBy(f => f.Sube, StringComparer.Create(Tr, true))
                    .ThenBy(f => f.Urun, StringComparer.Create(Tr, true))
                    .ThenBy(f => f.Cinsi, StringComparer.Create(Tr, true))
                    .ToList(),
                Kaynak = kaynakMetni,
                IsUlusalFallback = isUlusalFallback
            };
        }

        private async Task<List<HepsiHalMarket>> GetHepsiHalMarketsAsync()
        {
            if (_marketsCache != null && DateTime.Now < _marketsCacheExpiry)
                return _marketsCache;

            string json = await _http.GetStringAsync(HepsiHalMarketsUrl);
            using var doc = JsonDocument.Parse(json);

            JsonElement arr = doc.RootElement;
            if (arr.ValueKind == JsonValueKind.Object)
            {
                if (arr.TryGetProperty("items", out var itemsEl)) arr = itemsEl;
                else if (arr.TryGetProperty("markets", out var marketsEl)) arr = marketsEl;
            }

            var list = new List<HepsiHalMarket>();
            if (arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in arr.EnumerateArray())
                {
                    string slug = GetJsonString(el, "slug");
                    if (string.IsNullOrWhiteSpace(slug)) continue;

                    list.Add(new HepsiHalMarket
                    {
                        Slug = slug,
                        Name = GetJsonString(el, "name"),
                        CityName = GetJsonString(el, "cityName"),
                        Type = GetJsonString(el, "type")
                    });
                }
            }

            _marketsCache = list;
            _marketsCacheExpiry = DateTime.Now.AddHours(6);
            return list;
        }

        private async Task<(List<HalFiyat> Items, string SourceName, DateTime LatestDate)> FetchHepsiHalMarketPricesAsync(HepsiHalMarket market)
        {
            var items = new List<HalFiyat>();
            string sourceName = market.Name;
            DateTime latestDate = DateTime.MinValue;

            try
            {
                string url = $"{HepsiHalPricesBase}?market={Uri.EscapeDataString(market.Slug)}&limit=500";
                string json = await _http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(json);

                if (!doc.RootElement.TryGetProperty("items", out var arr) || arr.ValueKind != JsonValueKind.Array)
                    return (items, sourceName, latestDate);

                foreach (var el in arr.EnumerateArray())
                {
                    string urunRaw = GetJsonString(el, "productName");
                    string urunTr = GetJsonString(el, "productNameTr");
                    string urun = !string.IsNullOrWhiteSpace(urunTr) ? urunTr : urunRaw.ToUpper(Tr);
                    if (string.IsNullOrWhiteSpace(urun)) continue;

                    string catSlug = GetJsonString(el, "categorySlug").ToLowerInvariant();
                    string kategori = catSlug switch
                    {
                        "meyve" => "MEYVE",
                        "sebze" => "SEBZE",
                        "balik" or "su-urunleri" => "SU ÜRÜNLERİ",
                        "hububat" or "bakliyat" => "HUBUBAT",
                        _ => string.IsNullOrWhiteSpace(catSlug) ? "GENEL" : catSlug.ToUpper(Tr)
                    };

                    string marketName = GetJsonString(el, "marketName");
                    if (string.IsNullOrWhiteSpace(marketName)) marketName = market.Name;

                    string src = GetJsonString(el, "sourceName");
                    if (!string.IsNullOrWhiteSpace(src)) sourceName = src;

                    string dateStr = GetJsonString(el, "recordedDate");
                    if (string.IsNullOrWhiteSpace(dateStr)) dateStr = GetJsonString(el, "observedDate");
                    if (DateTime.TryParseExact(dateStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) && dt > latestDate)
                    {
                        latestDate = dt;
                    }

                    decimal minP = GetJsonDecimal(el, "minPrice");
                    decimal maxP = GetJsonDecimal(el, "maxPrice");
                    decimal avgP = GetJsonDecimal(el, "avgPrice");
                    if (avgP <= 0 && (minP > 0 || maxP > 0))
                        avgP = (minP + maxP) / 2m;

                    string unitRaw = GetJsonString(el, "unit").ToLowerInvariant();
                    string birim = unitRaw switch
                    {
                        "kg" or "kilogram" => "KİLOGRAM",
                        "adet" => "ADET",
                        "kasa" => "KASA",
                        "bag" or "bağ" => "BAĞ",
                        "demet" => "DEMET",
                        "ton" => "TON",
                        _ => string.IsNullOrWhiteSpace(unitRaw) ? "KİLOGRAM" : unitRaw.ToUpper(Tr)
                    };

                    // Ürün adı ve cinsini ayır (ör. "Limon (Dikenli)" veya "Limon Enter")
                    SplitProductAndVariety(urunRaw, urun, out string urunAdi, out string cinsi);

                    items.Add(new HalFiyat
                    {
                        Sube = ShortenMarketName(marketName),
                        Kategori = kategori,
                        Urun = urunAdi,
                        Cinsi = cinsi,
                        Turu = "TOPTAN HAL",
                        MinFiyat = minP,
                        MaxFiyat = maxP,
                        OrtFiyat = avgP,
                        Birim = birim
                    });
                }
            }
            catch
            {
                // Tek bir hal şubesi hata verirse diğerlerini engelleme
            }

            return (items, sourceName, latestDate);
        }

        private static void SplitProductAndVariety(string rawName, string upperName, out string urun, out string cinsi)
        {
            string clean = string.IsNullOrWhiteSpace(rawName) ? upperName : rawName.Trim();
            int parenIdx = clean.IndexOf('(');
            if (parenIdx > 0 && clean.EndsWith(")"))
            {
                urun = clean[..parenIdx].Trim().ToUpper(Tr);
                cinsi = clean[(parenIdx + 1)..^1].Trim().ToUpper(Tr);
                return;
            }

            string[] parts = clean.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[0].ToUpper(Tr) is "LİMON" or "PORTAKAL" or "MANDALİNA" or "DOMATES" or "BİBER" or "ELMA" or "ARMUT" or "ÜZÜM")
            {
                urun = parts[0].ToUpper(Tr);
                cinsi = parts[1].ToUpper(Tr);
                return;
            }

            urun = clean.ToUpper(Tr);
            cinsi = "STANDART";
        }

        private static string ShortenMarketName(string marketName)
        {
            return marketName
                .Replace("Büyükşehir Belediyesi Toptancı Hali", "BŞB Hali", StringComparison.OrdinalIgnoreCase)
                .Replace("Belediyesi Toptancı Hali", "Hali", StringComparison.OrdinalIgnoreCase)
                .Replace("Toptancı Hali", "Hali", StringComparison.OrdinalIgnoreCase)
                .Trim();
        }

        private static string GetJsonString(JsonElement el, string prop)
        {
            if (el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String)
                return v.GetString() ?? "";
            return "";
        }

        private static decimal GetJsonDecimal(JsonElement el, string prop)
        {
            if (!el.TryGetProperty(prop, out var v)) return 0;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d)) return d;
            if (v.ValueKind == JsonValueKind.String) return ParseFiyat(v.GetString() ?? "");
            return 0;
        }

        private static string Temizle(string hucre)
        {
            string text = TagRegex.Replace(hucre, " ");
            text = WebUtility.HtmlDecode(text);
            return Regex.Replace(text, @"\s+", " ").Trim();
        }

        private static decimal ParseFiyat(string metin)
        {
            string s = metin.Replace("TL", "", StringComparison.OrdinalIgnoreCase).Trim();
            if (string.IsNullOrEmpty(s)) return 0;

            if (s.Contains(',') && s.Contains('.'))
                s = s.Replace(".", "").Replace(',', '.');
            else
                s = s.Replace(',', '.');

            return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0;
        }

        private static bool MersinSubesiMi(string sube)
        {
            if (string.IsNullOrWhiteSpace(sube)) return false;
            string upper = sube.ToUpper(Tr);
            return MersinSubeleri.Any(s => upper.Contains(s));
        }

        public static string NormalizeKey(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            return text.Trim()
                .ToUpper(Tr)
                .Replace("İ", "I")
                .Replace("Ş", "S")
                .Replace("Ğ", "G")
                .Replace("Ü", "U")
                .Replace("Ö", "O")
                .Replace("Ç", "C");
        }
    }
}
