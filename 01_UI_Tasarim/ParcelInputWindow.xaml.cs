using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace MersiNova
{
    public partial class ParcelInputWindow : Window
    {
        public FarmerParcelInfo? SelectedParcel { get; private set; }
        public List<FarmerParcelInfo> SelectedParcels { get; private set; } = new();
        private bool _isWebViewReady = false;

        public ParcelInputWindow(IEnumerable<FarmerParcelInfo>? existingParcels = null, bool isFirstRegistration = false)
        {
            InitializeComponent();

            if (isFirstRegistration)
            {
                FirstTimeInfoBanner.Visibility = Visibility.Visible;
            }

            if (existingParcels != null)
            {
                SelectedParcels = existingParcels.ToList();
                if (SelectedParcels.Count > 0)
                {
                    SelectedParcel = SelectedParcels[0];
                }
            }
            Loaded += ParcelInputWindow_Loaded;
        }

        private async void ParcelInputWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await ParcelMapWebView.EnsureCoreWebView2Async();
            ParcelMapWebView.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;
            _isWebViewReady = true;

            RefreshSelectedParcelsUI();

            if (SelectedParcel != null)
                RenderParcelMap(SelectedParcel.Latitude, SelectedParcel.Longitude, SelectedParcel);
            else
                RenderParcelMap(36.5900, 34.2826, null);

            IlComboBox.ItemsSource = TurkeyLocationService.GetCities();
            IlComboBox.SelectedItem = "Mersin";
        }

        private void IlComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IlComboBox.SelectedItem is string selectedCity)
            {
                var districts = TurkeyLocationService.GetDistricts(selectedCity);
                IlceComboBox.ItemsSource = districts;

                if (selectedCity == "Mersin" && districts.Contains("Erdemli"))
                    IlceComboBox.SelectedItem = "Erdemli";
                else if (districts.Count > 0)
                    IlceComboBox.SelectedIndex = 0;
            }
        }

        private async void IlceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IlComboBox.SelectedItem is string selectedCity && IlceComboBox.SelectedItem is string selectedDistrict)
            {
                MahalleComboBox.ItemsSource = null;
                MahalleComboBox.Text = "Mahalleler yükleniyor...";

                var neighborhoods = await TurkeyLocationService.GetNeighborhoodsAsync(selectedCity, selectedDistrict);
                MahalleComboBox.ItemsSource = neighborhoods;

                if (selectedDistrict == "Erdemli" && neighborhoods.Contains("Limonlu"))
                    MahalleComboBox.SelectedItem = "Limonlu";
                else if (neighborhoods.Count > 0)
                    MahalleComboBox.SelectedIndex = 0;
                else
                    MahalleComboBox.Text = "";
            }
        }

        private double ParseAlanDonum()
        {
            string rawAlan = TxtAlan.Text.Replace(',', '.').Trim();
            double.TryParse(rawAlan, NumberStyles.Any, CultureInfo.InvariantCulture, out double alan);
            return alan > 0 ? alan : 10.0;
        }

        private async void CoreWebView2_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                string msg = e.TryGetWebMessageAsString();
                using var doc = JsonDocument.Parse(msg);
                double lat = doc.RootElement.GetProperty("lat").GetDouble();
                double lon = doc.RootElement.GetProperty("lng").GetDouble();

                TxtStatus.Text = "⏳ Tıklanan noktadaki TKGM parseli sorgulanıyor...";
                var clickedParcel = await ParcelService.ResolveParcelByCoordAsync(lat, lon);

                if (clickedParcel != null && clickedParcel.IsOfficialTkgm)
                {
                    if (string.IsNullOrWhiteSpace(clickedParcel.Il)) clickedParcel.Il = IlComboBox.Text.Trim();
                    if (string.IsNullOrWhiteSpace(clickedParcel.Ilce)) clickedParcel.Ilce = IlceComboBox.Text.Trim();

                    if (clickedParcel.AlanM2 <= 0)
                    {
                        clickedParcel.AlanM2 = ParseAlanDonum() * 1000.0;
                    }
                    else
                    {
                        TxtAlan.Text = clickedParcel.AlanDonum.ToString(CultureInfo.InvariantCulture);
                    }

                    SelectedParcel = clickedParcel;
                    MahalleComboBox.Text = clickedParcel.Mahalle;
                    TxtAda.Text = clickedParcel.Ada;
                    TxtParsel.Text = clickedParcel.Parsel;

                    TxtStatus.Text = $"✅ Resmi TKGM Parseli Bulundu: {clickedParcel.DisplayLocation}";
                    TxtCoordDetail.Text = $"Tapu Alanı: {clickedParcel.AlanM2:N2} m² ({clickedParcel.AlanDonum} Dönüm) • Nitelik: {clickedParcel.Nitelik}";
                    BtnListeyeEkle.IsEnabled = true;
                    BtnDevamEt.IsEnabled = true;

                    RenderParcelMap(clickedParcel.Latitude, clickedParcel.Longitude, clickedParcel);
                }
                else
                {
                    TxtStatus.Text = "⚠️ Bu noktada kadastro parseli bulunamadı, tarla içine tıklayın.";
                }
            }
            catch { }
        }

        private async void BtnHaritadaBul_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(IlComboBox.Text) || string.IsNullOrWhiteSpace(IlceComboBox.Text) ||
                string.IsNullOrWhiteSpace(TxtAda.Text) || string.IsNullOrWhiteSpace(TxtParsel.Text))
            {
                MessageBox.Show("Lütfen İl, İlçe, Ada ve Parsel alanlarını eksiksiz doldurun.", "Eksik Bilgi");
                return;
            }

            BtnHaritadaBul.IsEnabled = false;
            TxtStatus.Text = "⏳ TKGM kadastro sunucusundan gerçek parsel sınırı çekiliyor...";

            double alan = ParseAlanDonum();

            SelectedParcel = await ParcelService.ResolveParcelAsync(
                IlComboBox.Text, IlceComboBox.Text, MahalleComboBox.Text, TxtAda.Text, TxtParsel.Text, alan);

            if (SelectedParcel.IsOfficialTkgm && SelectedParcel.AlanDonum > 0)
            {
                TxtAlan.Text = SelectedParcel.AlanDonum.ToString(CultureInfo.InvariantCulture);
                TxtStatus.Text = $"✅ Resmi TKGM Parseli Doğrulandı: {SelectedParcel.DisplayLocation}";
                TxtCoordDetail.Text = $"Gerçek Tapu Alanı: {SelectedParcel.AlanM2:N2} m² ({SelectedParcel.AlanDonum} Dönüm) • Nitelik: {SelectedParcel.Nitelik}";
            }
            else
            {
                if (SelectedParcel.AlanM2 <= 0) SelectedParcel.AlanM2 = alan * 1000.0;
                TxtStatus.Text = $"📍 Mahalle Merkezi Gösteriliyor: {SelectedParcel.DisplayLocation}";
                TxtCoordDetail.Text = "TKGM sunucusu doğrudan yanıt vermedi. Uydu haritasında tarlanızın üzerine tıklayarak gerçek sınırını seçebilirsiniz.";
            }

            if (_isWebViewReady)
            {
                RenderParcelMap(SelectedParcel.Latitude, SelectedParcel.Longitude, SelectedParcel);
            }

            BtnHaritadaBul.IsEnabled = true;
            BtnListeyeEkle.IsEnabled = true;
            BtnDevamEt.IsEnabled = true;
        }

        private void BtnListeyeEkle_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedParcel == null) return;

            // Kullanıcının Alan kutusunda yaptığı son değişikliği uygula
            double guncelAlan = ParseAlanDonum();
            if (SelectedParcel.AlanM2 <= 0 || Math.Abs(SelectedParcel.AlanDonum - guncelAlan) > 0.01)
            {
                SelectedParcel.AlanM2 = guncelAlan * 1000.0;
            }

            bool zatenVar = SelectedParcels.Any(p =>
                p.Il.Equals(SelectedParcel.Il, StringComparison.OrdinalIgnoreCase) &&
                p.Ilce.Equals(SelectedParcel.Ilce, StringComparison.OrdinalIgnoreCase) &&
                p.Ada == SelectedParcel.Ada &&
                p.Parsel == SelectedParcel.Parsel);

            if (zatenVar)
            {
                MessageBox.Show("Bu Ada/Parsel zaten listenizde ekli.", "Bilgi");
                return;
            }

            SelectedParcels.Add(SelectedParcel);
            RefreshSelectedParcelsUI();
            TxtStatus.Text = $"➕ Eklendi: {SelectedParcel.DisplayLocation} ({SelectedParcel.AlanDonum} Dönüm)";
        }

        private void BtnSeciliSil_Click(object sender, RoutedEventArgs e)
        {
            int idx = LstSelectedParcels.SelectedIndex;
            if (idx >= 0 && idx < SelectedParcels.Count)
            {
                SelectedParcels.RemoveAt(idx);
                RefreshSelectedParcelsUI();
            }
        }

        private void RefreshSelectedParcelsUI()
        {
            LstSelectedParcels.Items.Clear();
            for (int i = 0; i < SelectedParcels.Count; i++)
            {
                var p = SelectedParcels[i];
                double donum = p.AlanDonum > 0 ? p.AlanDonum : Math.Round(p.AlanM2 / 1000.0, 2);
                LstSelectedParcels.Items.Add($"{i + 1}. {p.DisplayLocation} — {donum} Dönüm");
            }

            TxtAddedParcelsHeader.Text = $"📋 Seçili Tarlalarım ({SelectedParcels.Count} Adet)";
            BtnDevamEt.IsEnabled = SelectedParcels.Count > 0 || SelectedParcel != null;
            BtnDevamEt.Content = SelectedParcels.Count > 1
                ? $"✅ {SelectedParcels.Count} Parseli Onayla ve Devam Et →"
                : "✅ Seçili Parseli Onayla ve Devam Et →";
        }

        private void BtnDevamEt_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedParcels.Count == 0 && SelectedParcel != null)
            {
                double guncelAlan = ParseAlanDonum();
                if (SelectedParcel.AlanM2 <= 0) SelectedParcel.AlanM2 = guncelAlan * 1000.0;
                SelectedParcels.Add(SelectedParcel);
            }

            if (SelectedParcels.Count == 0) return;

            SelectedParcel = SelectedParcels[0];
            DialogResult = true;
            Close();
        }

        private void RenderParcelMap(double lat, double lon, FarmerParcelInfo? parcel)
        {
            string sLat = lat.ToString(CultureInfo.InvariantCulture);
            string sLon = lon.ToString(CultureInfo.InvariantCulture);
            string zoom = parcel != null ? (parcel.IsOfficialTkgm ? "18" : "15") : "14";

            string layerJs = "";
            if (parcel != null && parcel.IsOfficialTkgm && !string.IsNullOrWhiteSpace(parcel.GeoJsonGeometry))
            {
                string popupText = $"<b>{parcel.DisplayLocation}</b><br>Alan: {parcel.AlanM2:N2} m² ({parcel.AlanDonum} Dönüm)<br>Nitelik: {parcel.Nitelik}";
                layerJs = $@"
                    var geoFeature = {{
                        'type': 'Feature',
                        'geometry': {parcel.GeoJsonGeometry}
                    }};
                    var parcelLayer = L.geoJSON(geoFeature, {{
                        style: {{
                            color: '#00E676',
                            weight: 3,
                            fillColor: '#00E676',
                            fillOpacity: 0.30
                        }}
                    }}).addTo(map);
                    parcelLayer.bindPopup('{popupText}').openPopup();
                    map.fitBounds(parcelLayer.getBounds(), {{ padding: [45, 45] }});
                ";
            }
            else if (parcel != null)
            {
                layerJs = $@"
                    L.marker([{sLat}, {sLon}]).addTo(map)
                     .bindPopup('<b>{parcel.Il} / {parcel.Ilce} / {parcel.Mahalle}</b><br>Haritada tarlanızın üzerine tıklayarak gerçek parseli seçebilirsiniz.')
                     .openPopup();
                ";
            }

            string html = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'/>
    <link rel='stylesheet' href='https://unpkg.com/leaflet@1.9.4/dist/leaflet.css'/>
    <script src='https://unpkg.com/leaflet@1.9.4/dist/leaflet.js'></script>
    <style>
        html, body, #map {{ height: 100%; margin: 0; padding: 0; background: #07111E; cursor: crosshair; }}
        .leaflet-popup-content-wrapper {{ background: #0F233C; color: #fff; border: 1px solid #00E676; }}
        .leaflet-popup-tip {{ background: #0F233C; }}
    </style>
</head>
<body>
    <div id='map'></div>
    <script>
        var map = L.map('map').setView([{sLat}, {sLon}], {zoom});
        L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{{z}}/{{y}}/{{x}}', {{
            attribution: 'Esri Uydu & TKGM MEGSİS',
            maxZoom: 19
        }}).addTo(map);

        {layerJs}

        map.on('click', function(e) {{
            window.chrome.webview.postMessage(JSON.stringify({{
                lat: e.latlng.lat,
                lng: e.latlng.lng
            }}));
        }});
    </script>
</body>
</html>";

            ParcelMapWebView.NavigateToString(html);
        }
    }
}