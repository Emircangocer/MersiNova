using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace MersiNova
{
    /// <summary>
    /// Mersin hal'inde tek bir ürünün günlük fiyat satırı.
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
        public DateTime VeriTarihi { get; set; }
        public DateTime CekilmeZamani { get; set; }
        public List<HalFiyat> Fiyatlar { get; set; } = new();
        public string Kaynak { get; set; } = "Mersin Büyükşehir Belediyesi - Hal Fiyatları (mersin.bel.tr)";
    }

    /// <summary>
    /// SADECE Mersin Büyükşehir Belediyesi'nin resmi hal fiyatları servisinden veri çeker.
    /// Başka il / başka hal kaynağı kullanılmaz; ayrıca gelen satırlar Mersin şubeleri
    /// beyaz listesine göre filtrelenir.
    /// </summary>
    public class MersinHalService
    {
        // Tek ve sabit kaynak: Mersin Büyükşehir Belediyesi
        private const string MersinHalEndpoint = "https://www.mersin.bel.tr/hal-fiyatlari-day";
        private const string MersinHalReferer = "https://www.mersin.bel.tr/hal-fiyatlari";

        // Mersin BB sitesindeki kategori kodları
        private static readonly Dictionary<string, string> Kategoriler = new()
        {
            { "3", "MEYVE" },
            { "4", "SEBZE" }
        };

        // Mersin ili hal şubeleri / ilçeleri (beyaz liste)
        private static readonly string[] MersinSubeleri =
        {
            "MERKEZ", "MERSİN", "ANAMUR", "BOZYAZI", "ERDEMLİ", "TARSUS", "SİLİFKE", "MUT",
            "GÜLNAR", "AYDINCIK", "ÇAMLIYAYLA", "MEZİTLİ", "YENİŞEHİR", "TOROSLAR", "AKDENİZ", "ÖREN"
        };

        private static readonly CultureInfo Tr = new("tr-TR");

        private static readonly HttpClient _http = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) MersiNova/2.5");
            client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
            client.DefaultRequestHeaders.Referrer = new Uri(MersinHalReferer);
            return client;
        }

        private static readonly Regex RowRegex = new(@"<tr>(.*?)</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex CellRegex = new(@"<td[^>]*>(.*?)</td>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex TagRegex = new(@"<[^>]+>", RegexOptions.Compiled);

        /// <summary>
        /// Belirtilen günün Mersin hal fiyatlarını getirir. O gün henüz veri girilmemişse
        /// (sabah erken saatler, pazar vb.) geriye doğru en fazla <paramref name="geriGunSayisi"/> gün arar.
        /// </summary>
        public async Task<HalFiyatSonucu> GetGuncelFiyatlarAsync(DateTime? tarih = null, int geriGunSayisi = 7)
        {
            DateTime gun = (tarih ?? DateTime.Today).Date;

            for (int i = 0; i <= geriGunSayisi; i++)
            {
                DateTime aranan = gun.AddDays(-i);
                var fiyatlar = await GetGunlukFiyatlarAsync(aranan);
                if (fiyatlar.Count > 0)
                {
                    return new HalFiyatSonucu
                    {
                        VeriTarihi = aranan,
                        CekilmeZamani = DateTime.Now,
                        Fiyatlar = fiyatlar
                    };
                }
            }

            return new HalFiyatSonucu { VeriTarihi = gun, CekilmeZamani = DateTime.Now };
        }

        /// <summary>
        /// SADECE limon fiyatlarını getirir (Mersin hal şubeleri). Bugün limon fiyatı girilmemişse
        /// geriye doğru en fazla <paramref name="geriGunSayisi"/> gün arar.
        /// </summary>
        public async Task<HalFiyatSonucu> GetGuncelLimonFiyatlariAsync(int geriGunSayisi = 7)
        {
            DateTime gun = DateTime.Today;

            for (int i = 0; i <= geriGunSayisi; i++)
            {
                DateTime aranan = gun.AddDays(-i);
                var meyveler = await GetKategoriAsync(aranan, "3", "MEYVE");
                var limonlar = meyveler
                    .Where(f => MersinSubesiMi(f.Sube) && f.Urun.ToUpper(Tr).Contains("LİMON"))
                    .OrderBy(f => f.Sube, StringComparer.Create(Tr, true))
                    .ThenBy(f => f.Cinsi, StringComparer.Create(Tr, true))
                    .ToList();

                if (limonlar.Count > 0)
                {
                    return new HalFiyatSonucu
                    {
                        VeriTarihi = aranan,
                        CekilmeZamani = DateTime.Now,
                        Fiyatlar = limonlar
                    };
                }
            }

            return new HalFiyatSonucu { VeriTarihi = gun, CekilmeZamani = DateTime.Now };
        }

        /// <summary>
        /// Tek bir günün Mersin hal fiyatlarını (meyve + sebze) getirir.
        /// </summary>
        public async Task<List<HalFiyat>> GetGunlukFiyatlarAsync(DateTime tarih)
        {
            var tasks = Kategoriler.Select(k => GetKategoriAsync(tarih, k.Key, k.Value)).ToList();
            var sonuc = await Task.WhenAll(tasks);

            return sonuc.SelectMany(x => x)
                        .Where(f => MersinSubesiMi(f.Sube))
                        .OrderBy(f => f.Urun, StringComparer.Create(Tr, true))
                        .ThenBy(f => f.Cinsi, StringComparer.Create(Tr, true))
                        .ThenBy(f => f.Sube, StringComparer.Create(Tr, true))
                        .ToList();
        }

        private async Task<List<HalFiyat>> GetKategoriAsync(DateTime tarih, string kategoriKodu, string kategoriAdi)
        {
            var form = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("published", tarih.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("product_category", kategoriKodu)
            });

            using var response = await _http.PostAsync(MersinHalEndpoint, form);
            response.EnsureSuccessStatusCode();
            string html = await response.Content.ReadAsStringAsync();

            return ParseTablo(html, kategoriAdi);
        }

        private static List<HalFiyat> ParseTablo(string html, string kategoriAdi)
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

            // Sitede hem "81.38" hem "99,18" formatı geliyor.
            if (s.Contains(',') && s.Contains('.'))
                s = s.Replace(".", "").Replace(',', '.'); // 1.250,50 -> 1250.50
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
    }
}
