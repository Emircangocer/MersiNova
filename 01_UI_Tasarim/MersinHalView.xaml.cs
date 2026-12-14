using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MersiNova
{
    /// <summary>
    /// Uygulama içi sekme: Kullanıcının seçili/kayıtlı parselinin bulunduğu şehre (ile) göre
    /// dinamik olarak hal verilerini çeker ve gösterir.
    /// Renkler DynamicResource ile ThemeManager'a bağlı olduğu için açık/koyu moda otomatik uyar.
    /// </summary>
    public partial class MersinHalView : UserControl
    {
        private static readonly CultureInfo Tr = new("tr-TR");
        private static readonly string[] NarenciyeAnahtarlari =
        {
            "LİMON", "PORTAKAL", "MANDALİNA", "GREYFURT", "TURUNÇ", "ALTINTOP", "BERGAMOT", "KUMKUAT"
        };

        private readonly MersinHalService _service = new();
        private readonly DispatcherTimer _otoYenileTimer = new() { Interval = TimeSpan.FromMinutes(15) };

        private string _aktifSehir = "Mersin";
        private string _yuklenenSehir = "";
        private string _filtreMod = "limon";
        private List<HalFiyat> _tumFiyatlar = new();
        private HalFiyatSonucu? _sonSonuc;
        private bool _yukleniyor;
        private bool _sehirKodlaDegisiyor;
        private DateTime _sonYukleme = DateTime.MinValue;

        public MersinHalView()
        {
            InitializeComponent();
            _otoYenileTimer.Tick += async (_, _) => await YukleAsync(forceRefresh: true);
            FiltreButonlariniGuncelle();
        }

        /// <summary>
        /// MainWindow üzerinden seçili/kayıtlı parselin şehrini (ve varsa diğer parsel şehirlerini) günceller.
        /// Şehir değiştiyse görünür durumdayken anında yeni şehrin hal verilerini çeker.
        /// </summary>
        public async Task SetParcelLocationAsync(string? sehir, IEnumerable<string>? kayitliSehirler = null)
        {
            string yeniSehir = string.IsNullOrWhiteSpace(sehir) ? "Mersin" : sehir.Trim();
            bool sehirDegisti = MersinHalService.NormalizeKey(yeniSehir) != MersinHalService.NormalizeKey(_aktifSehir);
            _aktifSehir = yeniSehir;

            var sehirListesi = (kayitliSehirler ?? Enumerable.Empty<string>())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Distinct(StringComparer.Create(Tr, true))
                .ToList();

            if (!sehirListesi.Any(s => MersinHalService.NormalizeKey(s) == MersinHalService.NormalizeKey(_aktifSehir)))
                sehirListesi.Insert(0, _aktifSehir);

            _sehirKodlaDegisiyor = true;
            if (sehirListesi.Count > 1)
            {
                ParcelSehirPanel.Visibility = Visibility.Visible;
                SehirCombo.ItemsSource = sehirListesi;
                SehirCombo.SelectedItem = sehirListesi.FirstOrDefault(s => MersinHalService.NormalizeKey(s) == MersinHalService.NormalizeKey(_aktifSehir));
            }
            else
            {
                ParcelSehirPanel.Visibility = Visibility.Collapsed;
            }
            _sehirKodlaDegisiyor = false;

            BaslikGuncelle();

            if (sehirDegisti)
            {
                _sonYukleme = DateTime.MinValue;
                _tumFiyatlar.Clear();
                FiyatGrid.ItemsSource = null;
            }

            if (IsVisible && (sehirDegisti || MersinHalService.NormalizeKey(_yuklenenSehir) != MersinHalService.NormalizeKey(_aktifSehir)))
            {
                await YukleAsync(forceRefresh: false);
            }
        }

        private void BaslikGuncelle()
        {
            BaslikText.Text = $"{_aktifSehir} Hal Fiyatları";
            SehirRozetText.Text = $"📍 Parsel İli: {_aktifSehir}";
        }

        private async void UserControl_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible)
            {
                _otoYenileTimer.Start();
                bool farkliSehir = MersinHalService.NormalizeKey(_yuklenenSehir) != MersinHalService.NormalizeKey(_aktifSehir);
                if (farkliSehir || (DateTime.Now - _sonYukleme).TotalMinutes >= 5)
                    await YukleAsync(forceRefresh: false);
            }
            else
            {
                _otoYenileTimer.Stop();
            }
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e) => _otoYenileTimer.Stop();

        private async void Yenile_Click(object sender, RoutedEventArgs e) => await YukleAsync(forceRefresh: true);

        private async void SehirCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_sehirKodlaDegisiyor || SehirCombo.SelectedItem is not string seciliSehir) return;
            _aktifSehir = seciliSehir;
            BaslikGuncelle();
            await YukleAsync(forceRefresh: false);
        }

        public async Task YukleAsync(bool forceRefresh = false)
        {
            if (_yukleniyor) return;
            _yukleniyor = true;
            YenileButton.IsEnabled = false;

            string hedefSehir = _aktifSehir;
            BaslikGuncelle();
            DurumText.Text = $"{hedefSehir} hal verileri çekiliyor...";

            if (_tumFiyatlar.Count == 0 || MersinHalService.NormalizeKey(_yuklenenSehir) != MersinHalService.NormalizeKey(hedefSehir))
            {
                BosText.Text = $"{hedefSehir} hal fiyatları yükleniyor...";
                BosText.Visibility = Visibility.Visible;
            }

            try
            {
                var sonuc = await _service.GetSehirHalFiyatlariAsync(hedefSehir, forceRefresh);
                _sonSonuc = sonuc;
                _tumFiyatlar = sonuc.Fiyatlar;
                _yuklenenSehir = hedefSehir;
                _sonYukleme = DateTime.Now;

                KaynakText.Text = sonuc.Kaynak;
                VeriTarihiText.Text = $"Veri tarihi: {sonuc.VeriTarihi.ToString("dd MMMM yyyy dddd", Tr)}";
                SonGuncellemeText.Text = $"Son güncelleme: {sonuc.CekilmeZamani:HH:mm:ss}";

                // Seçilen şehirde limon kaydı yoksa kullanıcı boş ekran görmesin diye otomatik tüm ürünleri göster
                if (_filtreMod == "limon" && _tumFiyatlar.Count > 0 && !_tumFiyatlar.Any(f => f.Urun.ToUpper(Tr).Contains("LİMON")))
                {
                    _filtreMod = "tumu";
                    FiltreButonlariniGuncelle();
                }

                FiltreUygula();
            }
            catch (Exception ex)
            {
                DurumText.Text = $"{hedefSehir} hal verileri alınamadı: {ex.Message}";
                if (_tumFiyatlar.Count == 0)
                {
                    BosText.Text = $"{hedefSehir} hal verilerine ulaşılamadı.\nİnternet bağlantınızı kontrol edip 🔄 Yenile'ye basın.";
                    BosText.Visibility = Visibility.Visible;
                }
            }
            finally
            {
                _yukleniyor = false;
                YenileButton.IsEnabled = true;
            }
        }

        private void FiltreMod_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string mod)
            {
                _filtreMod = mod;
                FiltreButonlariniGuncelle();
                FiltreUygula();
            }
        }

        private void AramaBox_TextChanged(object sender, TextChangedEventArgs e) => FiltreUygula();

        private void FiltreButonlariniGuncelle()
        {
            SetPillState(FiltreLimonBtn, _filtreMod == "limon");
            SetPillState(FiltreNarenciyeBtn, _filtreMod == "narenciye");
            SetPillState(FiltreTumuBtn, _filtreMod == "tumu");
        }

        private static void SetPillState(Button btn, bool active)
        {
            btn.SetResourceReference(BackgroundProperty, active ? "SurfaceHi" : "SurfaceAlt");
            btn.SetResourceReference(ForegroundProperty, active ? "AccentText" : "TextSecondary");
            btn.SetResourceReference(BorderBrushProperty, active ? "Accent" : "Border");
        }

        private void FiltreUygula()
        {
            IEnumerable<HalFiyat> q = _tumFiyatlar;

            if (_filtreMod == "limon")
                q = q.Where(f => f.Urun.ToUpper(Tr).Contains("LİMON"));
            else if (_filtreMod == "narenciye")
                q = q.Where(f => NarenciyeAnahtarlari.Any(k => f.Urun.ToUpper(Tr).Contains(k)));

            string arama = (AramaBox?.Text ?? "").Trim().ToUpper(Tr);
            if (arama.Length > 0)
            {
                q = q.Where(f =>
                    f.Urun.ToUpper(Tr).Contains(arama) ||
                    f.Cinsi.ToUpper(Tr).Contains(arama) ||
                    f.Sube.ToUpper(Tr).Contains(arama));
            }

            var liste = q.ToList();
            FiyatGrid.ItemsSource = liste;
            OzetiGuncelle(liste);

            if (_tumFiyatlar.Count == 0)
            {
                BosText.Text = $"{_aktifSehir} için güncel hal fiyatı bulunamadı.";
                BosText.Visibility = Visibility.Visible;
                DurumText.Text = "";
                return;
            }

            if (liste.Count == 0)
            {
                BosText.Text = _filtreMod == "limon"
                    ? $"{_aktifSehir} halinde bugün limon kaydı bulunamadı. '📦 Tüm Ürünler' sekmesine tıklayabilirsiniz."
                    : "Arama kriterine uyan ürün bulunamadı.";
                BosText.Visibility = Visibility.Visible;
            }
            else
            {
                BosText.Visibility = Visibility.Collapsed;
            }

            if (_sonSonuc != null)
            {
                if (_sonSonuc.IsUlusalFallback)
                {
                    DurumText.Text = $"{_aktifSehir} için dijital hal bülteni bulunamadı; T.C. Ticaret Bakanlığı Ulusal Hal Ortalaması ({liste.Count} kayıt) gösteriliyor.";
                }
                else if (_sonSonuc.VeriTarihi.Date == DateTime.Today)
                {
                    DurumText.Text = $"{_aktifSehir} — bugünün {liste.Count} hal kaydı gösteriliyor (toplam {_tumFiyatlar.Count} ürün).";
                }
                else
                {
                    DurumText.Text = $"{_aktifSehir} — en son {_sonSonuc.VeriTarihi:dd.MM.yyyy} tarihli {liste.Count} hal kaydı gösteriliyor (toplam {_tumFiyatlar.Count} ürün).";
                }
            }
        }

        private void OzetiGuncelle(List<HalFiyat> liste)
        {
            var gecerli = liste.Where(f => f.OrtFiyat > 0).ToList();
            if (gecerli.Count == 0)
            {
                OrtalamaText.Text = EnDusukText.Text = EnYuksekText.Text = "—";
                EnDusukDetayText.Text = EnYuksekDetayText.Text = "";
                return;
            }

            decimal ort = gecerli.Average(f => f.OrtFiyat);
            var enDusuk = gecerli.OrderBy(f => f.OrtFiyat).First();
            var enYuksek = gecerli.OrderByDescending(f => f.OrtFiyat).First();

            OrtalamaText.Text = $"{ort.ToString("N2", Tr)} ₺";
            EnDusukText.Text = $"{enDusuk.OrtFiyat.ToString("N2", Tr)} ₺";
            EnDusukDetayText.Text = $"{enDusuk.Sube} · {enDusuk.UrunTamAdi}";
            EnYuksekText.Text = $"{enYuksek.OrtFiyat.ToString("N2", Tr)} ₺";
            EnYuksekDetayText.Text = $"{enYuksek.Sube} · {enYuksek.UrunTamAdi}";
        }
    }
}
