using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace MersiNova
{
    public class FarmerParcelInfo
    {
        public string Il { get; set; } = "Mersin";
        public string Ilce { get; set; } = "Erdemli";
        public string Mahalle { get; set; } = "";
        public string Ada { get; set; } = "";
        public string Parsel { get; set; } = "";
        public double AlanM2 { get; set; }
        public double AlanDonum => Math.Round(AlanM2 / 1000.0, 2);
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public string Nitelik { get; set; } = "";
        public string GeoJsonGeometry { get; set; } = "";
        public bool IsOfficialTkgm { get; set; }
        public string DisplayLocation => $"{Il} / {Ilce} / {Mahalle} (Ada: {Ada}, Parsel: {Parsel})";
    }

    public static class ParcelService
    {
        private const string TkgmBase = "https://cbsapi.tkgm.gov.tr/megsiswebapi.v3.1/api";
        private static readonly HttpClient _http = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
            client.DefaultRequestHeaders.Add("Referer", "https://parselsorgu.tkgm.gov.tr/");
            client.DefaultRequestHeaders.Add("Origin", "https://parselsorgu.tkgm.gov.tr");
            return client;
        }

        private static string NormalizeTr(string text)
        {
            return text.Trim()
                .ToUpper(new CultureInfo("tr-TR"))
                .Replace("İ", "I")
                .Replace("Ş", "S")
                .Replace("Ğ", "G")
                .Replace("Ü", "U")
                .Replace("Ö", "O")
                .Replace("Ç", "C");
        }

        private static int? FindFeatureId(string json, string targetName)
        {
            string target = NormalizeTr(targetName);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("features", out var features)) return null;

            int? partialMatch = null;
            foreach (var f in features.EnumerateArray())
            {
                var props = f.GetProperty("properties");
                string text = props.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
                int id = props.TryGetProperty("id", out var idProp) ? idProp.GetInt32() : 0;
                string norm = NormalizeTr(text);

                if (norm == target) return id;
                if (norm.Contains(target) || target.Contains(norm)) partialMatch = id;
            }
            return partialMatch;
        }

        /// <summary>
        /// İl, İlçe, Mahalle, Ada ve Parsel bilgisiyle TKGM üzerinden gerçek kadastro sınırını sorgular.
        /// </summary>
        public static async Task<FarmerParcelInfo> ResolveParcelAsync(
            string il, string ilce, string mahalle, string ada, string parsel, double fallbackDonum = 10.0)
        {
            var info = new FarmerParcelInfo
            {
                Il = il.Trim(),
                Ilce = ilce.Trim(),
                Mahalle = mahalle.Trim(),
                Ada = ada.Trim(),
                Parsel = parsel.Trim(),
                AlanM2 = fallbackDonum * 1000.0
            };

            try
            {
                // 1. İl ID bul
                string ilJson = await _http.GetStringAsync($"{TkgmBase}/idariYapi/ilListe");
                int? ilId = FindFeatureId(ilJson, info.Il);
                if (ilId == null) throw new Exception("İl bulunamadı");

                // 2. İlçe ID bul
                string ilceJson = await _http.GetStringAsync($"{TkgmBase}/idariYapi/ilceListe/{ilId}");
                int? ilceId = FindFeatureId(ilceJson, info.Ilce);
                if (ilceId == null) throw new Exception("İlçe bulunamadı");

                // 3. Mahalle ID bul
                string mahalleJson = await _http.GetStringAsync($"{TkgmBase}/idariYapi/mahalleListe/{ilceId}");
                int? mahalleId = FindFeatureId(mahalleJson, info.Mahalle);
                if (mahalleId == null) throw new Exception("Mahalle bulunamadı");

                // 4. Gerçek Ada / Parsel GeoJSON verisini çek
                string parselJson = await _http.GetStringAsync($"{TkgmBase}/parsel/{mahalleId}/{info.Ada}/{info.Parsel}");
                return ParseTkgmFeature(parselJson, info);
            }
            catch
            {
                // TKGM erişim kısıtı veya hatalı numara durumunda Nominatim ile mahalle merkezine konumlan
                await FillFallbackCenterAsync(info);
                return info;
            }
        }

        /// <summary>
        /// Haritada tıklanan koordinattaki (Lat/Lon) gerçek TKGM parselini sorgular.
        /// </summary>
        public static async Task<FarmerParcelInfo?> ResolveParcelByCoordAsync(double lat, double lon)
        {
            try
            {
                string sLat = lat.ToString(CultureInfo.InvariantCulture);
                string sLon = lon.ToString(CultureInfo.InvariantCulture);
                string parselJson = await _http.GetStringAsync($"{TkgmBase}/parsel/{sLat}/{sLon}/");

                var info = new FarmerParcelInfo { Latitude = lat, Longitude = lon };
                return ParseTkgmFeature(parselJson, info);
            }
            catch
            {
                return null;
            }
        }

        private static FarmerParcelInfo ParseTkgmFeature(string geoJson, FarmerParcelInfo info)
        {
            using var doc = JsonDocument.Parse(geoJson);
            var root = doc.RootElement;

            if (root.TryGetProperty("properties", out var props))
            {
                if (props.TryGetProperty("ilAd", out var pIl)) info.Il = pIl.GetString() ?? info.Il;
                if (props.TryGetProperty("ilceAd", out var pIlce)) info.Ilce = pIlce.GetString() ?? info.Ilce;
                if (props.TryGetProperty("mahalleAd", out var pMah)) info.Mahalle = pMah.GetString() ?? info.Mahalle;
                if (props.TryGetProperty("adaNo", out var pAda)) info.Ada = pAda.ToString();
                if (props.TryGetProperty("parselNo", out var pPar)) info.Parsel = pPar.ToString();
                if (props.TryGetProperty("nitelik", out var pNit)) info.Nitelik = pNit.GetString() ?? "";

                if (props.TryGetProperty("alan", out var pAlan))
                {
                    string alanStr = pAlan.ToString().Replace(".", "").Replace(",", ".");
                    if (double.TryParse(alanStr, NumberStyles.Any, CultureInfo.InvariantCulture, out double m2) && m2 > 0)
                        info.AlanM2 = m2;
                }
            }

            if (root.TryGetProperty("geometry", out var geom))
            {
                info.GeoJsonGeometry = geom.GetRawText();
                info.IsOfficialTkgm = true;

                // Poligon koordinatlarının merkezini (centroid) hesapla
                var lats = new List<double>();
                var lons = new List<double>();
                ExtractCoords(geom.GetProperty("coordinates"), lons, lats);
                if (lats.Count > 0)
                {
                    info.Latitude = lats.Average();
                    info.Longitude = lons.Average();
                }
            }

            return info;
        }

        private static void ExtractCoords(JsonElement el, List<double> lons, List<double> lats)
        {
            if (el.ValueKind != JsonValueKind.Array || el.GetArrayLength() == 0) return;

            if (el[0].ValueKind == JsonValueKind.Number && el.GetArrayLength() >= 2)
            {
                lons.Add(el[0].GetDouble());
                lats.Add(el[1].GetDouble());
            }
            else
            {
                foreach (var child in el.EnumerateArray())
                    ExtractCoords(child, lons, lats);
            }
        }

        private static async Task FillFallbackCenterAsync(FarmerParcelInfo info)
        {
            try
            {
                string query = Uri.EscapeDataString($"{info.Mahalle}, {info.Ilce}, {info.Il}, Türkiye");
                string json = await _http.GetStringAsync($"https://nominatim.openstreetmap.org/search?q={query}&format=json&limit=1");
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.GetArrayLength() > 0)
                {
                    var first = doc.RootElement[0];
                    info.Latitude = double.Parse(first.GetProperty("lat").GetString()!, CultureInfo.InvariantCulture);
                    info.Longitude = double.Parse(first.GetProperty("lon").GetString()!, CultureInfo.InvariantCulture);
                    return;
                }
            }
            catch { }

            info.Latitude = 36.6050;
            info.Longitude = 34.3084;
        }
    }
}