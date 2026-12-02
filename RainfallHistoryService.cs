using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace MersiNova
{
    public class YearlyRainfallSummary
    {
        public int Year { get; set; }
        public string YearLabel => Year == DateTime.Today.Year ? $"{Year} (Devam)" : Year.ToString();
        public double ParcelLitersPerM2 { get; set; }      // Parsel merkezine m² başına düşen yağış (L/m² = mm)
        public double VicinityAvgLitersPerM2 { get; set; } // Parsel + ~11 km civarı bölgesel ortalama (L/m²)
        public double TotalParcelWaterTons { get; set; }   // Tapu alanına düşen toplam su (Ton)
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
        private static readonly HttpClient _http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(45)
        };

        static RainfallHistoryService()
        {
            if (!_http.DefaultRequestHeaders.Contains("User-Agent"))
            {
                _http.DefaultRequestHeaders.Add("User-Agent", "MersiNovaAgriApp/1.0");
            }
        }

        public static async Task<FiveYearRainfallReport> GetFiveYearRainfallAsync(FarmerParcelInfo parcel)
        {
            DateTime endDate = DateTime.Today.AddDays(-6);
            DateTime startDate = new DateTime(endDate.Year - 5, 1, 1);

            // 3 Nokta: [0] Parsel Merkezi, [1] Kuzey-Doğu Havzası (~11 km), [2] Güney-Batı Havzası (~11 km)
            double offset = 0.10;
            double[] lats = { parcel.Latitude, parcel.Latitude + offset, parcel.Latitude - offset };
            double[] lons = { parcel.Longitude, parcel.Longitude + offset, parcel.Longitude - offset };

            string latList = string.Join(",", lats.Select(x => x.ToString(CultureInfo.InvariantCulture)));
            string lonList = string.Join(",", lons.Select(x => x.ToString(CultureInfo.InvariantCulture)));
            string sStart = startDate.ToString("yyyy-MM-dd");
            string sEnd = endDate.ToString("yyyy-MM-dd");

            string url = $"https://archive-api.open-meteo.com/v1/archive" +
                         $"?latitude={latList}&longitude={lonList}" +
                         $"&start_date={sStart}&end_date={sEnd}" +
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
                    int year = int.Parse(dates[i].Substring(0, 4));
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

            // Tamamlanmış son 5 tam yıl (2021-2025) üzerinden ortalama al (devam eden yılı ortalamaya katma)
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
                await Task.Delay(1200);
                return await _http.GetStringAsync(url);
            }
        }
    }
}