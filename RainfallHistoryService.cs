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
        public double TotalRainMm { get; set; }
        public double WaterTonPerDonum => Math.Round(TotalRainMm, 1); // 1 mm = 1 ton/dönüm
        public double TotalParcelWaterTons { get; set; }
        public int RainyDaysCount { get; set; }
    }

    public class FiveYearRainfallReport
    {
        public List<YearlyRainfallSummary> YearlyBreakdown { get; set; } = new();
        public double FiveYearAverageMm { get; set; }
        public double FiveYearAverageParcelTons { get; set; }
    }

    public static class RainfallHistoryService
    {
        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };

        public static async Task<FiveYearRainfallReport> GetFiveYearRainfallAsync(FarmerParcelInfo parcel)
        {
            // Arşiv API 5 günlük gecikmeli güncellendiği için bitiş tarihini 6 gün öncesine alıyoruz
            DateTime endDate = DateTime.Today.AddDays(-6);
            DateTime startDate = new DateTime(endDate.Year - 5, 1, 1);

            string sLat = parcel.Latitude.ToString(CultureInfo.InvariantCulture);
            string sLon = parcel.Longitude.ToString(CultureInfo.InvariantCulture);
            string sStart = startDate.ToString("yyyy-MM-dd");
            string sEnd = endDate.ToString("yyyy-MM-dd");

            string url = $"https://archive-api.open-meteo.com/v1/archive" +
                         $"?latitude={sLat}&longitude={sLon}" +
                         $"&start_date={sStart}&end_date={sEnd}" +
                         $"&daily=precipitation_sum" +
                         $"&timezone=Europe%2FIstanbul";

            string json = await _http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);

            var daily = doc.RootElement.GetProperty("daily");
            var dates = daily.GetProperty("time").EnumerateArray().Select(x => x.GetString()!).ToList();
            var rains = daily.GetProperty("precipitation_sum").EnumerateArray()
                .Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : 0.0)
                .ToList();

            var yearlyGroups = new Dictionary<int, (double sumMm, int rainyDays)>();

            for (int i = 0; i < dates.Count; i++)
            {
                int year = int.Parse(dates[i].Substring(0, 4));
                double mm = rains[i];

                if (!yearlyGroups.ContainsKey(year))
                    yearlyGroups[year] = (0, 0);

                var current = yearlyGroups[year];
                yearlyGroups[year] = (current.sumMm + mm, current.rainyDays + (mm >= 1.0 ? 1 : 0));
            }

            var report = new FiveYearRainfallReport();
            foreach (var kv in yearlyGroups.OrderBy(k => k.Key))
            {
                double totalMm = Math.Round(kv.Value.sumMm, 1);
                report.YearlyBreakdown.Add(new YearlyRainfallSummary
                {
                    Year = kv.Key,
                    TotalRainMm = totalMm,
                    TotalParcelWaterTons = Math.Round(totalMm * parcel.AlanDonum, 1),
                    RainyDaysCount = kv.Value.rainyDays
                });
            }

            // Tamamlanmış son 5 yılın ortalamasını hesapla
            var lastFive = report.YearlyBreakdown.TakeLast(5).ToList();
            if (lastFive.Count > 0)
            {
                report.FiveYearAverageMm = Math.Round(lastFive.Average(x => x.TotalRainMm), 1);
                report.FiveYearAverageParcelTons = Math.Round(lastFive.Average(x => x.TotalParcelWaterTons), 1);
            }

            return report;
        }
    }
}