using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace MersiNova
{
    public class AgriculturalSupportItem
    {
        public int Id { get; set; }
        public string DestekAdi { get; set; } = string.Empty;
        public string Kategori { get; set; } = string.Empty;
        public DateTime BaslangicTarihi { get; set; }
        public DateTime BitisTarihi { get; set; }
        public double BirimDestekTutari { get; set; }
        public string BasvuruYeri { get; set; } = string.Empty;
        public string Aciklama { get; set; } = string.Empty;
        // AgriculturalSupportItem sınıfının içine ekle:
        public string ResmiLink { get; set; } = "https://www.tarimorman.gov.tr";
        public double MinAlanDekar { get; set; } = 0;
        public double ToplamDonum { get; set; }
        public double TahminiToplamDestek => Math.Round(BirimDestekTutari * ToplamDonum, 2);
        public int KalanGun => (BitisTarihi.Date - DateTime.Today).Days;
        public bool AktifMi => DateTime.Today >= BaslangicTarihi.Date && DateTime.Today <= BitisTarihi.Date;
        public bool AcilBildirimMi => AktifMi && KalanGun <= 15;

        public string DurumRozeti
        {
            get
            {
                if (KalanGun < 0) return "Süresi Doldu";
                if (DateTime.Today < BaslangicTarihi.Date) return $"Başlamasına {(BaslangicTarihi.Date - DateTime.Today).Days} Gün Var";
                if (KalanGun == 0) return "SON GÜN!";
                if (KalanGun <= 15) return $"ACİL • Son {KalanGun} Gün";
                return $"Aktif • {KalanGun} Gün Kaldı";
            }
        }

        public string TarihAraligiText => $"{BaslangicTarihi:dd.MM.yyyy} - {BitisTarihi:dd.MM.yyyy}";
        public string BirimTutarText => $"{BirimDestekTutari:N0} ₺ / Dönüm";
        public string TahminiKazancText => ToplamDonum > 0
    ? $"Tahmini Hibe: {(BirimDestekTutari * ToplamDonum):N0} ₺ ({ToplamDonum:N1} Da)"
    : $"Birim Hibe: {BirimDestekTutari:N0} ₺/Da (Alan girilmedi)";
    }

    public static class AgriculturalSupportService
    {
        // GitHub repondaki canlı JSON adresi (Otonom bot burayı her gece günceller)
        private const string RemoteJsonUrl =
            "https://raw.githubusercontent.com/Emircangocer/MersiNova/master/04_Assets_ve_Scriptler/destekler_2026.json";

        private static readonly string LocalDataPath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            "04_Assets_ve_Scriptler",
            "destekler_2026.json");

        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        private static string ResolveExistingDataPath()
        {
            if (File.Exists(LocalDataPath))
                return LocalDataPath;

            string cwdCandidate = Path.Combine(Directory.GetCurrentDirectory(), "04_Assets_ve_Scriptler", "destekler_2026.json");
            if (File.Exists(cwdCandidate))
                return cwdCandidate;

            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            for (int i = 0; i < 4 && dir != null; i++, dir = dir.Parent)
            {
                string parentCandidate = Path.Combine(dir.FullName, "04_Assets_ve_Scriptler", "destekler_2026.json");
                if (File.Exists(parentCandidate))
                    return parentCandidate;
            }

            return LocalDataPath;
        }

        /// <summary>
        /// Önce GitHub'daki güncel listeyi çeker, yerel dosyayı yeniler ve süresi bitenleri otomatik temizler.
        /// </summary>
        public static async Task<List<AgriculturalSupportItem>> GetLatestSupportsAsync(IEnumerable<FarmerParcelInfo>? parcels = null)
        {
            await SyncFromRemoteAsync();
            return GetAllSupports(parcels);
        }

       

        private static async Task SyncFromRemoteAsync()
        {
            try
            {
                string remoteJson = await _http.GetStringAsync(RemoteJsonUrl);
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var parsed = JsonSerializer.Deserialize<List<AgriculturalSupportItem>>(remoteJson, options);

                if (parsed != null && parsed.Count > 0)
                {
                    // Süresi geçmiş olanları diske yazarken de tamamen sil
                    var activeOnly = parsed.Where(x => x.BitisTarihi.Date >= DateTime.Today).ToList();
                    string cleanJson = JsonSerializer.Serialize(activeOnly, new JsonSerializerOptions { WriteIndented = true });

                    Directory.CreateDirectory(Path.GetDirectoryName(LocalDataPath)!);
                    await File.WriteAllTextAsync(LocalDataPath, cleanJson);
                }
            }
            catch
            {
                // İnternet yoksa veya GitHub erişilemezse mevcut yerel dosyadan devam et
            }
        }

        public static List<AgriculturalSupportItem> GetAllSupports(IEnumerable<FarmerParcelInfo>? parcels = null)
        {
            double toplamDonum = HesaplaToplamDonum(parcels);
            string readPath = ResolveExistingDataPath();

            if (!File.Exists(readPath))
                return new List<AgriculturalSupportItem>();

            string json = File.ReadAllText(readPath);
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var list = JsonSerializer.Deserialize<List<AgriculturalSupportItem>>(json, options)
                       ?? new List<AgriculturalSupportItem>();

            var aktifDestekler = new List<AgriculturalSupportItem>();

            foreach (var item in list)
            {
                // 1. Süresi biten destekleri (KalanGun < 0) otomatik eler
                if (item.KalanGun < 0)
                    continue;

                // 2. 50 Da ve üzeri şartı olan destekleri, parsel alanı girilmişse ve yetersizse eler
                if (toplamDonum > 0 && item.MinAlanDekar > toplamDonum)
                    continue;

                item.ToplamDonum = toplamDonum;

                // 3. Resmi link boş kalmışsa varsayılan Tarım Bakanlığı adresini ata
                if (string.IsNullOrWhiteSpace(item.ResmiLink))
                    item.ResmiLink = "https://www.tarimorman.gov.tr";

                aktifDestekler.Add(item);
            }

            return aktifDestekler
                .OrderBy(x => x.BitisTarihi)
                .ToList();
        }

        public static async Task<List<AgriculturalSupportItem>> GetUrgentNotificationsAsync(IEnumerable<FarmerParcelInfo>? parcels = null)
        {
            var latest = await GetLatestSupportsAsync(parcels);
            return latest.Where(x => x.AcilBildirimMi).ToList();
        }

        public static double HesaplaToplamDonum(IEnumerable<FarmerParcelInfo>? parcels)
        {
            var list = parcels?.ToList() ?? new List<FarmerParcelInfo>();
            if (list.Count == 0) return 10.0;

            double sum = 0;
            foreach (var p in list)
            {
                if (p.AlanDonum > 0) sum += p.AlanDonum;
                else if (p.AlanM2 > 0) sum += p.AlanM2 / 1000.0;
                else sum += 10.0;
            }
            return Math.Round(sum, 2);
        }
    }
}
