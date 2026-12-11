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
    /// Uygulama içi sekme: Mersin hal'indeki SADECE limon fiyatları.
    /// Renkler DynamicResource ile ThemeManager'a bağlı olduğu için açık/koyu moda otomatik uyar.
    /// </summary>
    public partial class MersinHalView : UserControl
    {
        private static readonly CultureInfo Tr = new("tr-TR");

        private readonly MersinHalService _service = new();
        private readonly DispatcherTimer _otoYenileTimer = new() { Interval = TimeSpan.FromMinutes(15) };

        private bool _yukleniyor;
        private DateTime _sonYukleme = DateTime.MinValue;

        public MersinHalView()
        {
            InitializeComponent();
            _otoYenileTimer.Tick += async (_, _) => await YukleAsync();
        }

        private async void UserControl_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible)
            {
                _otoYenileTimer.Start();
                // Sekme her açıldığında, veri 5 dakikadan eskiyse tazele
                if ((DateTime.Now - _sonYukleme).TotalMinutes >= 5)
                    await YukleAsync();
            }
            else
            {
                _otoYenileTimer.Stop();
            }
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e) => _otoYenileTimer.Stop();

        private async void Yenile_Click(object sender, RoutedEventArgs e) => await YukleAsync();

        public async Task YukleAsync()
        {
            if (_yukleniyor) return;
            _yukleniyor = true;
            YenileButton.IsEnabled = false;
            DurumText.Text = "Mersin Büyükşehir Belediyesi'nden limon fiyatları çekiliyor...";
            if (FiyatGrid.Items.Count == 0)
            {
                BosText.Text = "Limon fiyatları yükleniyor...";
                BosText.Visibility = Visibility.Visible;
            }

            try
            {
                var sonuc = await _service.GetGuncelLimonFiyatlariAsync();
                var liste = sonuc.Fiyatlar;
                _sonYukleme = DateTime.Now;

                FiyatGrid.ItemsSource = liste;
                VeriTarihiText.Text = $"Veri tarihi: {sonuc.VeriTarihi.ToString("dd MMMM yyyy dddd", Tr)}";
                SonGuncellemeText.Text = $"Son güncelleme: {sonuc.CekilmeZamani:HH:mm:ss}";

                OzetiGuncelle(liste);

                if (liste.Count == 0)
                {
                    BosText.Text = "Son 7 günde Mersin hal'inde limon fiyatı bulunamadı.";
                    BosText.Visibility = Visibility.Visible;
                    DurumText.Text = "";
                }
                else
                {
                    BosText.Visibility = Visibility.Collapsed;
                    DurumText.Text = sonuc.VeriTarihi.Date == DateTime.Today
                        ? $"Bugünün {liste.Count} limon fiyatı gösteriliyor."
                        : $"Bugün için henüz fiyat girilmedi; en son {sonuc.VeriTarihi:dd.MM.yyyy} tarihli {liste.Count} limon fiyatı gösteriliyor.";
                }
            }
            catch (Exception ex)
            {
                DurumText.Text = "Bağlantı hatası: " + ex.Message;
                if (FiyatGrid.Items.Count == 0)
                {
                    BosText.Text = "Mersin hal verilerine ulaşılamadı.\nİnternet bağlantınızı kontrol edip 🔄 Yenile'ye basın.";
                    BosText.Visibility = Visibility.Visible;
                }
            }
            finally
            {
                _yukleniyor = false;
                YenileButton.IsEnabled = true;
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
            EnDusukDetayText.Text = $"{enDusuk.Sube} · {enDusuk.Cinsi} · {enDusuk.Turu}";
            EnYuksekText.Text = $"{enYuksek.OrtFiyat.ToString("N2", Tr)} ₺";
            EnYuksekDetayText.Text = $"{enYuksek.Sube} · {enYuksek.Cinsi} · {enYuksek.Turu}";
        }
    }
}
