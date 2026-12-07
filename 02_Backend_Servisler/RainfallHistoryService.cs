using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using static MersiNova.MainWindow;

namespace MersiNova
{
    public class YearlyRainfallSummary
    {
        public int Year { get; set; }
        public string YearLabel => Year == DateTime.Today.Year ? $"{Year} (Devam)" : Year.ToString();
        public double ParcelLitersPerM2 { get; set; }
        public double VicinityAvgLitersPerM2 { get; set; }
        public double TotalParcelWaterTons { get; set; }
        public int RainyDaysCount { get; set; }
    }

    public class FiveYearRainfallReport
    {
        public List<YearlyRainfallSummary> YearlyBreakdown { get; set; } = new();
        public double FiveYearParcelAvgLitersPerM2 { get; set; }
        public double FiveYearVicinityAvgLitersPerM2 { get; set; }
        public double FiveYearAverageParcelTons { get; set; }
    }

    public static class RainfallHistoryService
    {
        // GZip/Brotli sıkıştırma ile JSON boyutunu %80 küçültür
        private static readonly HttpClient _http = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All
        })
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        // Aynı parsel için tekrar tekrar API beklememek adına bellek içi önbellek
        private static readonly ConcurrentDictionary<string, FiveYearRainfallReport> _cache = new();

        static RainfallHistoryService()
        {
            _http.DefaultRequestHeaders.Add("User-Agent", "MersiNovaAgriApp/1.0");
        }
       
        public static async Task<FiveYearRainfallReport> GetFiveYearRainfallAsync(FarmerParcelInfo parcel, bool forceRefresh = false)
        {
            string cacheKey = $"v2_{parcel.Latitude:F4}_{parcel.Longitude:F4}_{parcel.AlanDonum:F2}_{parcel.AlanM2:F0}";
            if (!forceRefresh && _cache.TryGetValue(cacheKey, out var cachedReport))
            {
                return cachedReport;
            }

            DateTime endDate = DateTime.Today.AddDays(-6);
            DateTime startDate = new DateTime(endDate.Year - 5, 1, 1);

            // 2 Hızlı Nokta: [0] Parsel Merkezi, [1] ~11 km Çevre Havza Noktası
            double offset = 0.15;
            string latList = $"{parcel.Latitude.ToString(CultureInfo.InvariantCulture)},{(parcel.Latitude + offset).ToString(CultureInfo.InvariantCulture)}";
            string lonList = $"{parcel.Longitude.ToString(CultureInfo.InvariantCulture)},{(parcel.Longitude + offset).ToString(CultureInfo.InvariantCulture)}";

            string url = $"https://archive-api.open-meteo.com/v1/archive" +
                         $"?latitude={latList}&longitude={lonList}" +
                         $"&start_date={startDate:yyyy-MM-dd}&end_date={endDate:yyyy-MM-dd}" +
                         $"&daily=precipitation_sum" +
                         $"&timezone=Europe%2FIstanbul";

            string json = await GetStringWithRetryAsync(url);
            using var doc = JsonDocument.Parse(json);

            var pointResults = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray().ToList()
                : new List<JsonElement> { doc.RootElement };

            var parcelYearly = new Dictionary<int, (double sumLitersM2, int rainyDays)>();
            var vicinityYearly = new Dictionary<int, List<double>>();

            for (int pIdx = 0; pIdx < pointResults.Count; pIdx++)
            {
                var daily = pointResults[pIdx].GetProperty("daily");
                var dates = daily.GetProperty("time").EnumerateArray().Select(x => x.GetString()!).ToList();
                var rains = daily.GetProperty("precipitation_sum").EnumerateArray()
                    .Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : 0.0)
                    .ToList();

                var tempPointSum = new Dictionary<int, double>();

                for (int i = 0; i < dates.Count; i++)
                {
                    int year = int.Parse(dates[i].AsSpan(0, 4));
                    double litersPerM2 = rains[i];

                    if (pIdx == 0)
                    {
                        if (!parcelYearly.ContainsKey(year))
                            parcelYearly[year] = (0, 0);

                        var cur = parcelYearly[year];
                        parcelYearly[year] = (cur.sumLitersM2 + litersPerM2, cur.rainyDays + (litersPerM2 >= 1.0 ? 1 : 0));
                    }

                    if (!tempPointSum.ContainsKey(year))
                        tempPointSum[year] = 0;
                    tempPointSum[year] += litersPerM2;
                }

                foreach (var kv in tempPointSum)
                {
                    if (!vicinityYearly.ContainsKey(kv.Key))
                        vicinityYearly[kv.Key] = new List<double>();
                    vicinityYearly[kv.Key].Add(kv.Value);
                }
            }

            var report = new FiveYearRainfallReport();
            foreach (var kv in parcelYearly.OrderBy(k => k.Key))
            {
                int yr = kv.Key;
                double parcelLm2 = Math.Round(kv.Value.sumLitersM2, 1);
                double vicinityLm2 = vicinityYearly.ContainsKey(yr)
                    ? Math.Round(vicinityYearly[yr].Average(), 1)
                    : parcelLm2;

                double totalTons = Math.Round(parcelLm2 * parcel.AlanDonum, 1);

                report.YearlyBreakdown.Add(new YearlyRainfallSummary
                {
                    Year = yr,
                    ParcelLitersPerM2 = parcelLm2,
                    VicinityAvgLitersPerM2 = vicinityLm2,
                    TotalParcelWaterTons = totalTons,
                    RainyDaysCount = kv.Value.rainyDays
                });
            }

            var completedFiveYears = report.YearlyBreakdown
                .Where(x => x.Year < DateTime.Today.Year)
                .TakeLast(5)
                .ToList();

            if (completedFiveYears.Count == 0)
                completedFiveYears = report.YearlyBreakdown.TakeLast(5).ToList();

            if (completedFiveYears.Count > 0)
            {
                report.FiveYearParcelAvgLitersPerM2 = Math.Round(completedFiveYears.Average(x => x.ParcelLitersPerM2), 1);
                report.FiveYearVicinityAvgLitersPerM2 = Math.Round(completedFiveYears.Average(x => x.VicinityAvgLitersPerM2), 1);
                report.FiveYearAverageParcelTons = Math.Round(completedFiveYears.Average(x => x.TotalParcelWaterTons), 1);
            }


            _cache[cacheKey] = report;
            return report;
        }

        private static async Task<string> GetStringWithRetryAsync(string url)
        {
            try
            {
                return await _http.GetStringAsync(url);
            }
            catch
            {
                await Task.Delay(800);
                return await _http.GetStringAsync(url);
            }
        }
        public class ParcelRainfallSummaryCard
        {
            public FarmerParcelInfo Parcel { get; set; } = new();
            public FiveYearRainfallReport Report { get; set; } = new();
            public double EfektifDonum => Parcel.AlanDonum > 0
                ? Parcel.AlanDonum
                : (Parcel.AlanM2 > 0 ? Math.Round(Parcel.AlanM2 / 1000.0, 2) : 10.0);

            public string CardHeader => $"🌱 {Parcel.DisplayLocation} • Tapu Alanı: {EfektifDonum} Dönüm ({(Parcel.AlanM2 > 0 ? Parcel.AlanM2 : EfektifDonum * 1000):N0} m²)";
            public string CardSubCoord => $"Koordinat: {Parcel.Latitude:F4}° K, {Parcel.Longitude:F4}° D";
            public string AvgMmText => $"{Report.FiveYearParcelAvgLitersPerM2:N1} L/m²";
            public string VicinityAvgText => $"{Report.FiveYearVicinityAvgLitersPerM2:N1} L/m²";
            public string AvgTonsText => $"{Report.FiveYearAverageParcelTons:N0} Ton/yıl";
        }
        public static async Task<List<ParcelRainfallSummaryCard>> GetMultiParcelRainfallAsync(
            IEnumerable<FarmerParcelInfo> parcels,
            bool forceRefresh = false)
        {
            var parcelList = parcels?.ToList() ?? new List<FarmerParcelInfo>();
            if (parcelList.Count == 0)
                return new List<ParcelRainfallSummaryCard>();

            var tasks = parcelList.Select(async parcel =>
            {
                var report = await GetFiveYearRainfallAsync(parcel, forceRefresh);
                return new ParcelRainfallSummaryCard
                {
                    Parcel = parcel,
                    Report = report
                };
            });

            var results = await Task.WhenAll(tasks);
            return results.ToList();
        }
    }
}