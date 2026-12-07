using Microsoft.Web.WebView2.Core;
using System;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace MersiNova
{
    public partial class ParcelInputWindow : Window
    {
        public FarmerParcelInfo? SelectedParcel { get; private set; }
        private bool _isWebViewReady = false;

        public ParcelInputWindow()
        {
            InitializeComponent();
            Loaded += ParcelInputWindow_Loaded;
        }

        private async void ParcelInputWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await ParcelMapWebView.EnsureCoreWebView2Async();
            ParcelMapWebView.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;
            _isWebViewReady = true;

            // Pencere ilk açıldığında varsayılan uydu haritasını yükle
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
                    SelectedParcel = clickedParcel;
                    string il = IlComboBox.Text.Trim();
                    string ilce = IlceComboBox.Text.Trim();
                    MahalleComboBox.Text = clickedParcel.Mahalle;
                    TxtAda.Text = clickedParcel.Ada;
                    TxtParsel.Text = clickedParcel.Parsel;
                    string rawAlan = TxtAlan.Text.Replace(',', '.').Trim();
                    double.TryParse(rawAlan, NumberStyles.Any, CultureInfo.InvariantCulture, out double alan);
                    if (alan <= 0) alan = 10;

                    TxtStatus.Text = $"✅ Resmi TKGM Parseli Bulundu: {clickedParcel.DisplayLocation}";
                    TxtCoordDetail.Text = $"Tapu Alanı: {clickedParcel.AlanM2:N2} m² ({clickedParcel.AlanDonum} Dönüm) • Nitelik: {clickedParcel.Nitelik}";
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

            double.TryParse(TxtAlan.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out double alan);
            if (alan <= 0) alan = 10;

            SelectedParcel = await ParcelService.ResolveParcelAsync(
                IlComboBox.Text, IlceComboBox.Text, MahalleComboBox.Text, TxtAda.Text, TxtParsel.Text, alan);

            if (SelectedParcel.IsOfficialTkgm)
            {
                TxtAlan.Text = SelectedParcel.AlanDonum.ToString(CultureInfo.InvariantCulture);
                TxtStatus.Text = $"✅ Resmi TKGM Parseli Doğrulandı: {SelectedParcel.DisplayLocation}";
                TxtCoordDetail.Text = $"Gerçek Tapu Alanı: {SelectedParcel.AlanM2:N2} m² ({SelectedParcel.AlanDonum} Dönüm) • Nitelik: {SelectedParcel.Nitelik}\nKoordinat: {SelectedParcel.Latitude:F5}° K, {SelectedParcel.Longitude:F5}° D";
            }
            else
            {
                TxtStatus.Text = $"📍 Mahalle Merkezi Gösteriliyor: {SelectedParcel.DisplayLocation}";
                TxtCoordDetail.Text = "TKGM sunucusu doğrudan yanıt vermedi. Uydu haritasında tarlanızın üzerine doğrudan tıklayarak gerçek sınırını seçebilirsiniz.";
            }

            if (_isWebViewReady)
            {
                RenderParcelMap(SelectedParcel.Latitude, SelectedParcel.Longitude, SelectedParcel);
            }

            BtnHaritadaBul.IsEnabled = true;
            BtnDevamEt.IsEnabled = true;
        }

        private void BtnDevamEt_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedParcel == null) return;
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