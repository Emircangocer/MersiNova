using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MersiNova.Backend_Servisler
{
    public class ToprakSuAnalizSonucu
    {
        public string ParselBilgisi { get; set; } = "";
        public string OkunanHamMetin { get; set; } = "";
        public bool PdfMetniOkunduMu { get; set; }

        public double ToprakPh { get; set; }
        public double ToprakEc { get; set; }
        public double OrganikKarbon { get; set; }
        public double AzotN { get; set; }
        public double FosforP { get; set; }
        public double PotasyumK { get; set; }
        public double DemirFe { get; set; }
        public double CinkoZn { get; set; }

        public double SuPh { get; set; }
        public double SuEcDsM { get; set; }
        public double SuSertlik { get; set; }
        public double SuSulfat { get; set; }

        public int ToprakSaglikYuzdesi { get; set; }
        public int SuKaliteYuzdesi { get; set; }
        public int BeklenenVerimArtisiYuzde { get; set; }
        public int GubreTasarrufYuzdesi { get; set; }
        public double DekarBasinaEkKazancTl { get; set; }

        public string VerimlilikDurumu { get; set; } = "";
        public string DetayliYorum { get; set; } = "";
        public string DekarDozajRecetesi { get; set; } = "";
        public string SonrakiAsamaEkimOnerisi { get; set; } = "";
    }

    public class SoilWaterAnalysisService
    {
        private static string HexToUnicode(string hex)
        {
            if (string.IsNullOrEmpty(hex) || hex.Length % 2 != 0) return "";
            byte[] bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return Encoding.BigEndianUnicode.GetString(bytes);
        }

        public string PdfMetniniCikar(string pdfDosyaYolu)
        {
            byte[] pdfBytes = File.ReadAllBytes(pdfDosyaYolu);
            var tumAkislar = new List<string>
            {
                Encoding.UTF8.GetString(pdfBytes),
                Encoding.Latin1.GetString(pdfBytes)
            };

            string latinText = Encoding.Latin1.GetString(pdfBytes);
            int pos = 0;
            while (true)
            {
                int streamIdx = latinText.IndexOf("stream", pos, StringComparison.Ordinal);
                if (streamIdx < 0) break;

                int dataStart = streamIdx + 6;
                if (dataStart < pdfBytes.Length && pdfBytes[dataStart] == '\r') dataStart++;
                if (dataStart < pdfBytes.Length && pdfBytes[dataStart] == '\n') dataStart++;

                int endStreamIdx = latinText.IndexOf("endstream", dataStart, StringComparison.Ordinal);
                if (endStreamIdx < 0) break;

                int length = endStreamIdx - dataStart;
                if (length > 4)
                {
                    bool acildi = false;
                    try
                    {
                        using var ms = new MemoryStream(pdfBytes, dataStart, length);
                        using var zlib = new ZLibStream(ms, CompressionMode.Decompress);
                        using var sr = new StreamReader(zlib, Encoding.Latin1);
                        tumAkislar.Add(sr.ReadToEnd());
                        acildi = true;
                    }
                    catch { }

                    if (!acildi && length > 6)
                    {
                        try
                        {
                            using var ms = new MemoryStream(pdfBytes, dataStart + 2, length - 2);
                            using var def = new DeflateStream(ms, CompressionMode.Decompress);
                            using var sr = new StreamReader(def, Encoding.Latin1);
                            tumAkislar.Add(sr.ReadToEnd());
                        }
                        catch { }
                    }
                }
                pos = endStreamIdx + 9;
            }

            var cmap4 = new Dictionary<int, string>();
            var cmap2 = new Dictionary<int, string>();

            foreach (var akis in tumAkislar)
            {
                if (!akis.Contains("beginbfchar") && !akis.Contains("beginbfrange")) continue;

                foreach (Match block in Regex.Matches(akis, @"beginbfchar([\s\S]*?)endbfchar"))
                {
                    foreach (Match pair in Regex.Matches(block.Groups[1].Value, @"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>"))
                    {
                        string src = pair.Groups[1].Value;
                        int code = Convert.ToInt32(src, 16);
                        string dst = HexToUnicode(pair.Groups[2].Value);
                        if (src.Length == 4) cmap4[code] = dst;
                        else if (src.Length == 2) cmap2[code] = dst;
                    }
                }

                foreach (Match block in Regex.Matches(akis, @"beginbfrange([\s\S]*?)endbfrange"))
                {
                    foreach (Match rng in Regex.Matches(block.Groups[1].Value, @"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>"))
                    {
                        string sHex = rng.Groups[1].Value;
                        int start = Convert.ToInt32(sHex, 16);
                        int end = Convert.ToInt32(rng.Groups[2].Value, 16);
                        int dstStart = Convert.ToInt32(rng.Groups[3].Value, 16);

                        for (int code = start; code <= end && (code - start) < 1024; code++)
                        {
                            string ch = char.ConvertFromUtf32(dstStart + (code - start));
                            if (sHex.Length == 4) cmap4[code] = ch;
                            else if (sHex.Length == 2) cmap2[code] = ch;
                        }
                    }
                }
            }

            var cozulmus = new StringBuilder();
            foreach (var akis in tumAkislar)
            {
                if (akis.Contains("begincmap")) continue;

                foreach (Match m in Regex.Matches(akis, @"\(([^()\\]*(?:\\.[^()\\]*)*)\)"))
                {
                    string parca = m.Groups[1].Value.Replace(@"\(", "(").Replace(@"\)", ")").Replace(@"\\", @"\");
                    cozulmus.Append(parca).Append(' ');
                }

                foreach (Match hm in Regex.Matches(akis, @"<([0-9A-Fa-f]{2,})>"))
                {
                    string hex = hm.Groups[1].Value;
                    if (cmap4.Count > 0 && hex.Length % 4 == 0)
                    {
                        for (int i = 0; i < hex.Length; i += 4)
                        {
                            int code = Convert.ToInt32(hex.Substring(i, 4), 16);
                            if (cmap4.TryGetValue(code, out string? ch))
                                cozulmus.Append(ch);
                        }
                        cozulmus.Append(' ');
                    }
                    else if (cmap2.Count > 0 && hex.Length % 2 == 0)
                    {
                        for (int i = 0; i < hex.Length; i += 2)
                        {
                            int code = Convert.ToInt32(hex.Substring(i, 2), 16);
                            if (cmap2.TryGetValue(code, out string? ch))
                                cozulmus.Append(ch);
                        }
                        cozulmus.Append(' ');
                    }
                }
            }

            return Regex.Replace(cozulmus.ToString(), @"\s+", " ").Trim();
        }

        public ToprakSuAnalizSonucu PdfAnalizEt(string pdfDosyaYolu, string parselAdi = "Erdemli Parsel-1")
        {
            string metin = PdfMetniniCikar(pdfDosyaYolu);

            double tPh = ParametreYakala(metin, @"Toprak\s*pH\D{0,120}?(\d+[.,]\d+)", 0);
            double tEc = ParametreYakala(metin, @"Tuzluluk\s*EC\D{0,120}?(\d+[.,]\d+)", 0);
            double om = ParametreYakala(metin, @"Organik\s*Madde\D{0,120}?(\d+[.,]\d+)", 0);
            double n = ParametreYakala(metin, @"Azot\s*\(?N\)?\D{0,120}?(\d+(?:[.,]\d+)?)", 0);
            double p = ParametreYakala(metin, @"Fosfor\s*\(?P\)?\D{0,120}?(\d+(?:[.,]\d+)?)", 0);
            double k = ParametreYakala(metin, @"Potasyum\s*\(?K\)?\D{0,120}?(\d+(?:[.,]\d+)?)", 0);
            double fe = ParametreYakala(metin, @"Demir\s*\(?Fe\)?\D{0,120}?(\d+[.,]\d+)", 0);
            double zn = ParametreYakala(metin, @"(?:Çinko|Cinko|Zn)\s*\(?Zn\)?\D{0,120}?(\d+[.,]\d+)", 0);

            double sPh = ParametreYakala(metin, @"Su\s*pH\D{0,120}?(\d+[.,]\d+)", 0);
            double sEc = ParametreYakala(metin, @"Su\s*EC\D{0,120}?(\d+[.,]\d+)", 0);
            double sertlik = ParametreYakala(metin, @"Sertlik\D{0,120}?(\d+(?:[.,]\d+)?)", 0);
            double sulfat = ParametreYakala(metin, @"(?:Sülfat|Sulfat)\D{0,120}?(\d+(?:[.,]\d+)?)", 0);

            if (tPh == 0 || sPh == 0 || tPh == tEc)
            {
                var sayilar = Regex.Matches(metin, @"\b\d+(?:[.,]\d+)?\b")
                    .Select(m => double.TryParse(m.Value.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out double v) ? v : -1)
                    .Where(v => v >= 0 && v != 2025 && v != 2026)
                    .ToList();

                for (int i = 0; i <= sayilar.Count - 12; i++)
                {
                    if (sayilar[i] >= 4.5 && sayilar[i] <= 9.5 &&
                        sayilar[i + 1] >= 0.1 && sayilar[i + 1] <= 15 &&
                        sayilar[i + 8] >= 4.5 && sayilar[i + 8] <= 9.5)
                    {
                        tPh = sayilar[i];
                        tEc = sayilar[i + 1];
                        om = sayilar[i + 2];
                        n = sayilar[i + 3];
                        p = sayilar[i + 4];
                        k = sayilar[i + 5];
                        fe = sayilar[i + 6];
                        zn = sayilar[i + 7];
                        sPh = sayilar[i + 8];
                        sEc = sayilar[i + 9];
                        sertlik = sayilar[i + 10];
                        sulfat = sayilar[i + 11];
                        break;
                    }
                }
            }

            bool okundu = tPh > 0 || tEc > 0 || n > 0;

            var parselMatch = Regex.Match(metin, @"Parsel\s*:\s*(.+?)(?=\s*Toprak\s*Analizi|\s*Parametre|$)", RegexOptions.IgnoreCase);
            string okunanParsel = parselMatch.Success
                ? parselMatch.Groups[1].Value.Trim()
                : Path.GetFileNameWithoutExtension(pdfDosyaYolu);

            var sonuc = new ToprakSuAnalizSonucu
            {
                ParselBilgisi = okunanParsel,
                OkunanHamMetin = metin,
                PdfMetniOkunduMu = okundu,
                ToprakPh = tPh,
                ToprakEc = tEc,
                OrganikKarbon = om,
                AzotN = n,
                FosforP = p,
                PotasyumK = k,
                DemirFe = fe,
                CinkoZn = zn,
                SuPh = sPh,
                SuEcDsM = sEc > 20 ? Math.Round(sEc / 1000.0, 3) : sEc,
                SuSertlik = sertlik,
                SuSulfat = sulfat
            };

            AnlikOzelRaporUret(sonuc);
            return sonuc;
        }

        private double ParametreYakala(string metin, string pattern, double varsayilan)
        {
            var match = Regex.Match(metin, pattern, RegexOptions.IgnoreCase);
            if (match.Success)
            {
                string val = match.Groups[1].Value.Replace(',', '.');
                if (double.TryParse(val, NumberStyles.Any, CultureInfo.InvariantCulture, out double parsed))
                    return parsed;
            }
            return varsayilan;
        }

        // Hem PDF sonrası hem ekrandan elle düzeltme yapıldığında çağrılan canlı hesaplama motoru
        public void AnlikOzelRaporUret(ToprakSuAnalizSonucu s)
        {
            if (s.ToprakPh <= 0 && s.ToprakEc <= 0 && s.AzotN <= 0)
            {
                s.VerimlilikDurumu = "Veri Bekleniyor — Yukarıdaki Kutulardan Değer Girin veya PDF Yükleyin";
                s.DekarDozajRecetesi = "⚠️ PDF'ten otomatik sayı okunamadıysa yukarıdaki Toprak & Su Ölçümleri kutularına değerleri yazıp '🔄 Yeniden Hesapla' butonuna basabilirsiniz.";
                s.DetayliYorum = "Aktif düzenleme modu hazır: Herhangi bir parametreyi değiştirdiğinizde tüm analiz anında güncellenir.";
                s.SonrakiAsamaEkimOnerisi = "Değerler girildiğinde ürün uyum yüzdeleri burada listelenecektir.";
                return;
            }

            double puan = 100.0;
            double phSapma = Math.Abs(s.ToprakPh - 6.8);
            if (phSapma > 0.25) puan -= (phSapma - 0.25) * 19.0;
            if (s.ToprakEc > 1.0) puan -= (s.ToprakEc - 1.0) * 14.5;
            puan += (s.OrganikKarbon - 2.0) * 4.5;
            if (s.AzotN < 160) puan -= (160 - s.AzotN) * 0.09;
            if (s.FosforP < 15) puan -= (15 - s.FosforP) * 0.65;
            if (s.PotasyumK < 220) puan -= (220 - s.PotasyumK) * 0.05;
            if (s.DemirFe < 4.5) puan -= (4.5 - s.DemirFe) * 2.6;

            s.ToprakSaglikYuzdesi = Math.Clamp((int)Math.Round(puan), 28, 98);

            double suPuan = 100.0;
            if (s.SuEcDsM > 0.70) suPuan -= (s.SuEcDsM - 0.70) * 23.0;
            if (s.SuSertlik > 190) suPuan -= (s.SuSertlik - 190) * 0.06;
            if (s.SuPh > 7.4) suPuan -= (s.SuPh - 7.4) * 13.0;
            s.SuKaliteYuzdesi = Math.Clamp((int)Math.Round(suPuan), 25, 99);

            s.BeklenenVerimArtisiYuzde = Math.Clamp((int)Math.Round((100 - s.ToprakSaglikYuzdesi) * 0.68 + 9), 11, 46);
            double tasarrufTl = (s.AzotN > 260 ? 1500 : 0) + (s.FosforP > 28 ? 1250 : 0) + (s.PotasyumK > 340 ? 1700 : 0);
            s.DekarBasinaEkKazancTl = Math.Round((s.BeklenenVerimArtisiYuzde * 390.0) + tasarrufTl, 0);

            s.VerimlilikDurumu = $"%{s.ToprakSaglikYuzdesi} Toprak Sağlığı • %{s.SuKaliteYuzdesi} Su Kalitesi • +%{s.BeklenenVerimArtisiYuzde} Artış Fırsatı";

            var dozaj = new StringBuilder();
            if (s.ToprakPh > 7.35)
            {
                double kukurt = Math.Round((s.ToprakPh - 6.8) * 34.0, 1);
                dozaj.AppendLine($"• pH Düşürücü Kükürt: Toprak pH ({s.ToprakPh}) yüksek olduğu için dekara {kukurt} kg mikronize elementel kükürt uygulayın.");
            }
            else if (s.ToprakPh < 6.45)
            {
                double kirec = Math.Round((6.7 - s.ToprakPh) * 110.0, 0);
                dozaj.AppendLine($"• Asidite Giderici Tarım Kireci: Toprak pH ({s.ToprakPh}) hafif asidik; dekara {kirec} kg dolomit / tarım kireci verin.");
            }
            else
            {
                dozaj.AppendLine($"• pH Dengede ({s.ToprakPh}): Kükürt veya kireç uygulaması gerekmiyor (dekara ~1.400 TL tasarruf).");
            }

            if (s.AzotN < 180)
            {
                double nKg = Math.Round((180 - s.AzotN) * 0.23, 1);
                dozaj.AppendLine($"• Azot (N) Gübrelemesi: Mevcut Azot ({s.AzotN} ppm) düşük; dekara {nKg} kg Amonyum Sülfat (%21 N) uygulayın.");
            }
            else
            {
                dozaj.AppendLine($"• Azot (N) Fazlası ({s.AzotN} ppm): Azotlu gübreyi bu dönem tamamen kesin (dekara ~1.500 TL tasarruf).");
            }

            if (s.FosforP < 18)
            {
                double pKg = Math.Round((18 - s.FosforP) * 1.65, 1);
                dozaj.AppendLine($"• Fosfor (P) Gübrelemesi: Fosfor ({s.FosforP} ppm) yetersiz; dekara {pKg} kg MAP (12-61-0) verin.");
            }
            else
            {
                dozaj.AppendLine($"• Fosfor (P) Yeterli ({s.FosforP} ppm): Toprakta fosfor rezervi zengin, ekstra fosfor gübresi kullanmayın.");
            }

            if (s.PotasyumK < 250)
            {
                double kKg = Math.Round((250 - s.PotasyumK) * 0.20, 1);
                dozaj.AppendLine($"• Potasyum (K) Gübrelemesi: Potasyum ({s.PotasyumK} ppm) düşük; dekara {kKg} kg Potasyum Sülfat uygulayın.");
            }
            else
            {
                dozaj.AppendLine($"• Potasyum (K) Yüksek ({s.PotasyumK} ppm): Potasyumlu gübre alımını durdurun (dekara ~1.700 TL tasarruf).");
            }

            if (s.DemirFe < 4.5 || s.CinkoZn < 0.8)
            {
                double fe = s.DemirFe < 4.5 ? Math.Round((4.5 - s.DemirFe) * 0.95, 2) : 0.3;
                double zn = s.CinkoZn < 0.8 ? Math.Round((0.8 - s.CinkoZn) * 650, 0) : 100;
                dozaj.AppendLine($"• Demir & Çinko Takviyesi: Mevcut Fe ({s.DemirFe} ppm) ve Zn ({s.CinkoZn} ppm) için dekara {fe} kg Fe-EDDHA + {zn} gr Çinko Sülfat verin.");
            }
            else
            {
                dozaj.AppendLine($"• Mikro Elementler Zengin (Fe: {s.DemirFe} ppm, Zn: {s.CinkoZn} ppm): Ekstra demir/çinko şelatına gerek yoktur.");
            }

            var yorum = new StringBuilder();
            yorum.AppendLine($"• [{s.ParselBilgisi}] Genel Durum: Toprak sağlığı %{s.ToprakSaglikYuzdesi}, su kalitesi %{s.SuKaliteYuzdesi}. Bu reçete ile dekara +{s.DekarBasinaEkKazancTl:N0} TL ek gelir öngörülmektedir.");

            if (s.ToprakEc > 2.0 || s.SuEcDsM > 1.5)
            {
                double yikama = Math.Round((s.ToprakEc + s.SuEcDsM) * 4.5, 0);
                yorum.AppendLine($"• Yüksek Tuzluluk (Toprak EC: {s.ToprakEc} dS/m, Su EC: {s.SuEcDsM} dS/m): Kök yanmasını önlemek için sulama süresini %{yikama} uzatarak tuz yıkaması yapın.");
            }
            else
            {
                yorum.AppendLine($"• Düşük Tuzluluk Avantajı (Toprak EC: {s.ToprakEc} dS/m, Su EC: {s.SuEcDsM} dS/m): Tuz stresi yok, verilen gübrenin %94'ü köklere geçer.");
            }

            if (s.SuSertlik > 260)
                yorum.AppendLine($"• Sert Su Uyarısı ({s.SuSertlik} mg/L, Su pH: {s.SuPh}): Damla sulama memelerinin kireçten tıkanmaması için ayda 1 kez nitrik/fosforik asit uygulaması yapın.");
            else
                yorum.AppendLine($"• Yumuşak/İdeal Sulama Suyu (Sertlik: {s.SuSertlik} mg/L, Sülfat: {s.SuSulfat} mg/L): Damla sulama sisteminde kireç tıkanması riski bulunmuyor.");

            int seraUyum = Math.Clamp(96 - (int)(Math.Max(0, s.ToprakEc - 1.1) * 17) + (s.OrganikKarbon > 2.2 ? 3 : -4), 40, 98);
            int narenciyeUyum = Math.Clamp(95 - (int)(Math.Max(0, s.ToprakEc - 1.1) * 18) - (int)(Math.Max(0, s.ToprakPh - 7.4) * 14), 42, 97);
            int narZeytinUyum = Math.Clamp(94 - (int)(Math.Max(0, s.ToprakEc - 2.8) * 10), 65, 96);
            int islahUyum = Math.Clamp(82 + (s.ToprakEc > 2.0 ? 12 : 0), 70, 96);

            var adaylar = new List<(int Uyum, string Metin)>
            {
                (seraUyum, $"• Örtü Altı Domates, Kapya Biber & Çilek: %{seraUyum} Uyum — Toprak EC ({s.ToprakEc} dS/m) ve Organik Madde (%{s.OrganikKarbon}) değerlerine göre hesaplandı."),
                (narenciyeUyum, $"• Enterdonat / Lamas Limon & Portakal: %{narenciyeUyum} Uyum — Toprak pH ({s.ToprakPh}) ve Su EC ({s.SuEcDsM} dS/m) değerlerine göre narenciye uygunluğu."),
                (narZeytinUyum, $"• Hicaz Nar & Sarı Ulak Zeytin: %{narZeytinUyum} Uyum — Mevcut tuzluluk ve kireç koşullarında yüksek dayanım ve getiri."),
                (islahUyum, $"• Enginar, Kuşkonmaz & Yonca (Tuz Islahı): %{islahUyum} Uyum — Yüksek EC ({s.ToprakEc} dS/m) durumunda toprağı temizleyerek verime hazırlar.")
            };

            var ekim = new StringBuilder();
            foreach (var item in adaylar.OrderByDescending(x => x.Uyum).Take(3))
                ekim.AppendLine(item.Metin);

            s.DetayliYorum = yorum.ToString().Trim();
            s.DekarDozajRecetesi = dozaj.ToString().Trim();
            s.SonrakiAsamaEkimOnerisi = ekim.ToString().Trim();
        }
    }
}