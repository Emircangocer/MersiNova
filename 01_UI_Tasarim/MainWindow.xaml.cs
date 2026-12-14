using MersiNova.Backend_Servisler;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace MersiNova
{
    public partial class MainWindow : Window
    {
        
        private static SolidColorBrush Th(string key) => ThemeManager.Fresh(key);

        private readonly DatabaseService _db;
        private readonly AiService _ai;
        private readonly SpeechService _speech;
        private string? _currentImagePath;
        private bool _isAnalyzing = false;
        private readonly TypingAnimator _typingAnimator;
        private AnalysisResult? _lastResult;
        private YieldEstimate _currentYield = new();

        public string CurrentUsername { get; private set; } = "arda";
        public string CurrentLocation { get; private set; } = "Mersin / Erdemli - Limonlu Mahallesi";
        public double CurrentLatitude { get; private set; } = 36.6025;
        public double CurrentLongitude { get; private set; } = 34.3142;
        public static List<FarmerParcelInfo> ActiveFarmerParcels { get; set; } = new();
        private readonly WeatherService _weather = new();
        private WeatherData? _currentWeatherData;

        private bool _isListening = false;
        private System.Windows.Threading.DispatcherTimer? _silenceTimer;
        private System.Windows.Threading.DispatcherTimer? _waveTimer;
        private System.Windows.Threading.DispatcherTimer? _sampleToastTimer;
        private int _sampleToastSecondsLeft = 10;
        private string _lastVoiceText = "";
        public static FarmerParcelInfo? ActiveFarmerParcel { get; set; }
        private static readonly Random _waveRng = new();

        // ==================== TOPRAK - SU ANALİZ MERKEZİ BİLEŞENLERİ ====================
        private TextBlock? _tsStatusText;
        private Border? _tsResultContainer;
        private TextBlock? _tsScoreBadgeText;
        private TextBlock? _tsKpiSoilPctText;
        private TextBlock? _tsKpiWaterPctText;
        private TextBlock? _tsKpiYieldGainText;
        private TextBlock? _tsKpiProfitGainText;
        private TextBlock? _tsCommentText;
        private TextBlock? _tsDosageText;
        private TextBlock? _tsCropAdviceText;

        private TextBox? _txtParselAdi;
        private TextBox? _txtToprakPh;
        private TextBox? _txtToprakEc;
        private TextBox? _txtOrganikMadde;
        private TextBox? _txtAzotN;
        private TextBox? _txtFosforP;
        private TextBox? _txtPotasyumK;
        private TextBox? _txtDemirFe;
        private TextBox? _txtCinkoZn;
        private TextBox? _txtSuPh;
        private TextBox? _txtSuEc;
        private TextBox? _txtSuSertlik;
        private TextBox? _txtSuSulfat;

        // ==================== TARIMSAL DESTEK & HİBE TAKVİMİ BİLEŞENLERİ ====================
        private StackPanel? _destekCardsPanel;
        private TextBlock? _destekStatusText;
        private TextBlock? _destekKpiCountText;
        private TextBlock? _destekKpiAreaText;
        private TextBlock? _destekKpiTotalGrantText;
        private Border? _destekUrgentBanner;
        private TextBlock? _destekUrgentText;
        private TextBox? _destekSearchBox;
        private ComboBox? _destekCropCombo;
        private TextBlock? _destekLocationBadgeText;
        private Button? _destekFilterAllBtn;
        private Button? _destekFilterUrgentBtn;
        private Button? _destekFilterActiveBtn;
        private string _destekFilterMode = "all";
        private string _destekSelectedCrop = "Tüm Ürünler";
        private List<AgriculturalSupportItem> _currentSupports = new();
        private static ControlTemplate? _supportApplyBtnTemplate;

        private static void SetDyn(FrameworkElement el, DependencyProperty prop, string resourceKey)
            => el.SetResourceReference(prop, resourceKey);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
        private const byte VK_LWIN = 0x5B;
        private const byte VK_H = 0x48;
        private const uint KEYEVENTF_KEYUP = 0x0002;

        public MainWindow() : this("arda", "Mersin / Erdemli - Limonlu Mahallesi", 36.6025, 34.3142)
        {
        }

        public MainWindow(string username, string location) : this(username, location, 36.6025, 34.3142)
        {
        }

        public MainWindow(string username, string location, double? latitude, double? longitude)
        {
            CurrentUsername = string.IsNullOrWhiteSpace(username) ? "arda" : username.Trim();
            CurrentLocation = string.IsNullOrWhiteSpace(location) ? "Mersin / Erdemli - Limonlu Mahallesi" : location.Trim();
            CurrentLatitude = latitude ?? 36.6025;
            CurrentLongitude = longitude ?? 34.3142;

            ThemeManager.Init();
            InitializeComponent();
            _isDarkTheme = ThemeManager.IsDark;
            UpdateThemeToggleText(_isDarkTheme);
            InitializeToprakSuView();
            InitializeDesteklerView();
            _db = new DatabaseService();
            _ai = new AiService();
            _speech = new SpeechService();
            _typingAnimator = new TypingAnimator(Dot1, Dot2, Dot3);

            _speech.SpeakingStateChanged += (isSpeaking) =>
            {
                Dispatcher.Invoke(() =>
                {
                    if (isSpeaking)
                    {
                        LiveVoiceStatusText.Text = "🗣️ MersiNova Konuşuyor...";
                        LiveVoiceStatusText.Foreground = Th("AccentText");
                        VoiceOrbIcon.Text = "🗣️";
                    }
                    else
                    {
                        if (!_isListening)
                        {
                            LiveVoiceStatusText.Text = "🟢 MersiNova Dinlemeye Hazır";
                            LiveVoiceStatusText.Foreground = Th("AccentText");
                            VoiceOrbIcon.Text = "🎙️";
                        }
                    }
                });
            };

            Loaded += MainWindow_Loaded;
            Closed += (s, e) => _speech.Dispose();
 }
        private bool _isDarkTheme = true;

        private void ToggleTheme_Click(object sender, RoutedEventArgs e)
        {
            _isDarkTheme = !_isDarkTheme;
            ApplyTheme(_isDarkTheme);
        }

        private void ApplyTheme(bool isDark)
        {
            ThemeManager.Apply(isDark);
            UpdateThemeToggleText(isDark);
            RefreshCodeBuiltUi();
        }
        private void RefreshCodeBuiltUi()
        {
            // 1) 7 günlük hava kartları
            if (_currentWeatherData != null)
                BuildDailyCardsUI(_currentWeatherData.DailyForecasts);

            // 2) Sohbet balonları
            var bubbles = ChatPanel.Children.Cast<UIElement>().ToList();
            ChatPanel.Children.Clear();
            foreach (var el in bubbles)
            {
                if (el is FrameworkElement fe && fe.Tag is ValueTuple<string, bool> t)
                    ChatPanel.Children.Add(CreateBubble(t.Item1, t.Item2));
            }

            // 3) Sesli sohbet kartları
            var turns = VoiceDialoguePanel.Children.Cast<UIElement>().ToList();
            VoiceDialoguePanel.Children.Clear();
            foreach (var el in turns)
            {
                if (el is FrameworkElement fe && fe.Tag is ValueTuple<string, string, bool, string> v)
                    AddVoiceDialogueTurn(v.Item1, v.Item2, v.Item3, false, v.Item4);
            }

            // 4) Meyve seçim butonları ve aktif sekme vurgusu
            ChatSelectFruit_Click(
                LimonChipsPanel.Visibility == Visibility.Visible ? ChatSelectLimonBtn : ChatSelectPortakalBtn,
                new RoutedEventArgs());
            SyncYieldCropButtons();

            if (AnalysisView.Visibility == Visibility.Visible) TabAnaliz_Click(this, new RoutedEventArgs());
            else if (VoiceChatView.Visibility == Visibility.Visible) TabVoiceChat_Click(this, new RoutedEventArgs());
            else if (RekolteView.Visibility == Visibility.Visible) TabRekolte_Click(this, new RoutedEventArgs());
            else if (SqlDatabaseView.Visibility == Visibility.Visible) TabSql_Click(this, new RoutedEventArgs());
            else if (ToprakSuView.Visibility == Visibility.Visible) TabToprakSu_Click(this, new RoutedEventArgs());
            else if (DesteklerView.Visibility == Visibility.Visible) TabDestekler_Click(this, new RoutedEventArgs());
            else if (WeatherView.Visibility == Visibility.Visible) TabWeather_Click(this, new RoutedEventArgs());
            else if (HalFiyatlariView.Visibility == Visibility.Visible) TabHalFiyatlari_Click(this, new RoutedEventArgs());
        }
        private void UpdateThemeToggleText(bool isDark)
        {
            ThemeToggleButton.ApplyTemplate();
            if (ThemeToggleButton.Template?.FindName("ThemeToggleText", ThemeToggleButton) is TextBlock toggleText)
            {
                toggleText.Text = isDark ? "☀ Açık Mod" : "☾ Koyu Mod";
            }
        }
        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            _db.Initialize();
            SqlDbPathText.Text = $"SQLite Veritabanı: {_db.DatabasePath}";
            LoadRecentAnalyses();
            SetPlaceholder();

            // Populate Yield Crop Items Safely
            if (YieldCropCombo != null)
            {
                YieldCropCombo.ItemsSource = new string[]
                {
                    "🍋 Limon (Mayer / Kütdiken / Enterdonat)",
                    "🍊 Portakal (Washington Navel / Valencia)"
                };
                YieldCropCombo.SelectedIndex = 0;
            }

            RecalculateYieldUI();

            // Populate User & Confirmed Location Badges
            HeaderUsernameText.Text = CurrentUsername;
            HeaderLocationText.Text = CurrentLocation;
            ToastLocationText.Text = $"📍 Doğrulanan Parsel: {CurrentLocation}";
            LoadSahaBannerImage();

            // Load Real Meteorological Live Weather & 7-Day Forecast from MGM/Open-Meteo
            await LoadLiveWeatherAsync();
            await LoadFiveYearParcelRainfallAsync();
            _ = RefreshDesteklerListAsync(speakUrgent: false);

            // Load default Lemon sample
            string sampleLimon = System.IO.Path.Combine(App.SamplesDirectory, "limon.jpg");
            if (!File.Exists(sampleLimon))
            {
                sampleLimon = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Samples", "limon.jpg");
            }
            if (!File.Exists(sampleLimon))
            {
                sampleLimon = System.IO.Path.Combine(Directory.GetCurrentDirectory(), "Samples", "limon.jpg");
            }
            if (File.Exists(sampleLimon))
            {
                LoadImage(sampleLimon);
            }

            // Welcome greeting: MersiNova introduces herself with user requested greeting
            await Task.Delay(400);

            string weatherSummary = _currentWeatherData != null 
                ? $"Şu an `{_currentWeatherData.CurrentTemp:F1}°C`, `{_currentWeatherData.CurrentWeatherDescription}` ({_currentWeatherData.CurrentWeatherIcon}), Nem: `%{_currentWeatherData.CurrentHumidity:F0}`."
                : "Canlı meteoroloji uydusuna bağlanıldı.";

            string welcomeText = $"🍋🍊 **Hoş Geldiniz Sayın {CurrentUsername.ToUpper()}!**\n" +
                                 $"Ben yapay zeka asistanınızım. MersiNova akıllı tarım ve narenciye sisteminize hoş geldiniz!\n\n" +
                                 $"📍 **Kayıtlı Parseliniz:** `{CurrentLocation}`\n" +
                                 $"🌤️ **Canlı Meteoroloji:** {weatherSummary} (Dolu veya zararlı aşırı yağış riski bulunmuyor, hava emniyetli)\n\n" +
                                 $"Limon ve portakal fotoğraflarınızı yükleyerek anlık hastalık teşhisi yapabilir, **'🌱 Toprak - Su'** sekmesinden tahlil PDF'inizi ve gübre reçetenizi analiz edebilir, **'🏛️ Destekler'** sekmesinden güncel hibe takvimini takip edebilir, **'🌾 Rekolte'** sekmesinden gelir hesabı çıkarabilir veya **'🎙️ Sesli Asistan'** ile benimle doğrudan konuşabilirsiniz! 🌱✨";

            string spokenWelcome = $"Hoş geldiniz Sayın {CurrentUsername}! Ben yapay zeka asistanınızım. MersiNova akıllı tarım ve narenciye sisteminize hoş geldiniz! {CurrentLocation} parseliniz için canlı meteoroloji ve yapay zeka modellerimiz hazır. Bugün bahçenizde hava şartları gayet elverişli ve emniyetli görünüyor; dolu veya aşırı sağanak riski bulunmuyor. Teşhis, sulama, rekolte tahmini ve bahçe bakımınızda size yardımcı olmaktan mutluluk duyarım. Bereketli ve harika bir gün dilerim!";

            AddBotMessage(welcomeText, speak: true, speechContent: spokenWelcome);

        }
        private async Task LoadFiveYearParcelRainfallAsync()
        {
            try
            {
                var targetParcels = ActiveFarmerParcels != null && ActiveFarmerParcels.Count > 0
                    ? ActiveFarmerParcels
                    : new List<FarmerParcelInfo>
                    {
                ActiveFarmerParcel ?? new FarmerParcelInfo
                {
                    Il = "Mersin",
                    Ilce = "Erdemli",
                    Mahalle = CurrentLocation,
                    Ada = "-",
                    Parsel = "-",
                    AlanM2 = 10000,
                    Latitude = CurrentLatitude,
                    Longitude = CurrentLongitude
                }
                    };

                TxtRainParcelSubtitle.Text = $"⏳ Seçili {targetParcels.Count} parsel için son 5 yılın meteoroloji arşiv verileri paralel olarak çekiliyor...";

                var cards = await RainfallHistoryService.GetMultiParcelRainfallAsync(targetParcels);
                MultiParcelRainfallItemsControl.ItemsSource = cards;

                double toplamDonum = cards.Sum(c => c.EfektifDonum);
                double toplamYillikTon = cards.Sum(c => c.Report.FiveYearAverageParcelTons);

                TxtRainParcelSubtitle.Text = $"✅ Toplam {cards.Count} Parsel Analiz Edildi • Toplam Arazi: {toplamDonum:N2} Dönüm • Tüm Tarlalara Düşen Ort. Yıllık Su: {toplamYillikTon:N0} Ton/yıl";
            }
            catch (Exception ex)
            {
                TxtRainParcelSubtitle.Text = $"⚠️ Geçmiş yağış verisi alınamadı: {ex.Message}";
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

        // ==================== AGRICULTURAL WEATHER & EARLY WARNING ALERT HANDLERS ====================
        private void ToggleAlertBanner_Click(object sender, RoutedEventArgs e)
        {
            if (WarningSystemBar != null)
            {
                WarningSystemBar.Visibility = WarningSystemBar.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        private void DismissAlert_Click(object sender, RoutedEventArgs e)
        {
            AlertBannerBar.Visibility = Visibility.Collapsed;
        }

        private void CloseToast_Click(object sender, RoutedEventArgs e)
        {
            DismissToastWithAnimation();
        }

        private void ShowSampleWarningToast_Click(object sender, RoutedEventArgs e)
        {
            ShowSampleNotificationToast();
        }

        private void ShowSampleNotificationToast()
        {
            try
            {
                _sampleToastTimer?.Stop();
                _sampleToastSecondsLeft = 10;

                if (ToastCountdownText != null)
                {
                    ToastCountdownText.Text = $"⏱️ {_sampleToastSecondsLeft} saniye sonra kapanacak";
                }
                if (ToastCountdownBar != null)
                {
                    ToastCountdownBar.Value = 10;
                }
                if (ToastLocationText != null)
                {
                    ToastLocationText.Text = $"📍 Doğrulanan Parsel: {CurrentLocation}";
                }

                // Prepare popup for drop animation from top
                ToastPopup.Visibility = Visibility.Visible;
                ToastPopup.Opacity = 0.0;
                ToastTranslate.Y = -160;

                // Animate drop down ("bildirim gibi düşsün")
                var dropAnim = new DoubleAnimation
                {
                    From = -160,
                    To = 0,
                    Duration = TimeSpan.FromMilliseconds(450),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };

                var fadeInAnim = new DoubleAnimation
                {
                    From = 0.0,
                    To = 1.0,
                    Duration = TimeSpan.FromMilliseconds(350)
                };

                ToastTranslate.BeginAnimation(TranslateTransform.YProperty, dropAnim);
                ToastPopup.BeginAnimation(UIElement.OpacityProperty, fadeInAnim);

                // 10-second countdown timer ("10 saniye sonra gitsin")
                _sampleToastTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(1)
                };
                _sampleToastTimer.Tick += (s, ev) =>
                {
                    _sampleToastSecondsLeft--;
                    if (ToastCountdownText != null)
                    {
                        ToastCountdownText.Text = $"⏱️ {_sampleToastSecondsLeft} saniye sonra kapanacak";
                    }
                    if (ToastCountdownBar != null)
                    {
                        ToastCountdownBar.Value = _sampleToastSecondsLeft;
                    }

                    if (_sampleToastSecondsLeft <= 0)
                    {
                        _sampleToastTimer.Stop();
                        DismissToastWithAnimation();
                    }
                };
                _sampleToastTimer.Start();
            }
            catch
            {
            }
        }

        private void DismissToastWithAnimation()
        {
            try
            {
                _sampleToastTimer?.Stop();

                var slideUpAnim = new DoubleAnimation
                {
                    To = -140,
                    Duration = TimeSpan.FromMilliseconds(350),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
                };

                var fadeOutAnim = new DoubleAnimation
                {
                    To = 0.0,
                    Duration = TimeSpan.FromMilliseconds(300)
                };

                fadeOutAnim.Completed += (s, ev) =>
                {
                    ToastPopup.Visibility = Visibility.Collapsed;
                    ToastTranslate.Y = -160;
                };

                ToastTranslate.BeginAnimation(TranslateTransform.YProperty, slideUpAnim);
                ToastPopup.BeginAnimation(UIElement.OpacityProperty, fadeOutAnim);
            }
            catch
            {
                ToastPopup.Visibility = Visibility.Collapsed;
            }
        }

        private void SpeakSampleToast_Click(object sender, RoutedEventArgs e)
        {
            if (_speech.IsVoiceEnabled)
            {
                _speech.SpeakAsync("Örnek uyarı bildirimi: Parselinizde anlık meteorolojik hava değişimi ve kuvvetli rüzgar riski tespit edilmiştir. Bahçenizin ve ağaçlarınızın zarar görmemesi için lütfen dolu tüllerini çekiniz ve fırtına sonrası koruyucu bakır uygulamasını tamamlayınız.");
            }
        }

        private void SpeakWeatherAlert_Click(object sender, RoutedEventArgs e)
        {
            if (_currentWeatherData != null)
            {
                string alertSpeech = $"{CurrentLocation} parseli için canlı meteoroloji raporu: Şu an hava {_currentWeatherData.CurrentTemp:F0} derece ve {_currentWeatherData.CurrentWeatherDescription}. " +
                                     $"{_currentWeatherData.HailWarningText} {_currentWeatherData.RainWarningText}";
                _speech.SpeakAsync(alertSpeech);
            }
            else
            {
                _speech.SpeakAsync($"{CurrentLocation} bölgesi için canlı meteoroloji verileri incelenmektedir.");
            }
        }

        // ==================== NAVIGATION TABS ====================
        private void HideAllViews()
        {
            AnalysisView.Visibility = Visibility.Collapsed;
            VoiceChatView.Visibility = Visibility.Collapsed;
            RekolteView.Visibility = Visibility.Collapsed;
            SqlDatabaseView.Visibility = Visibility.Collapsed;
            ToprakSuView.Visibility = Visibility.Collapsed;
            DesteklerView.Visibility = Visibility.Collapsed;
            WeatherView.Visibility = Visibility.Collapsed;
            HalFiyatlariView.Visibility = Visibility.Collapsed;
        }

        private void TabAnaliz_Click(object sender, RoutedEventArgs e)
        {
            HideAllViews();
            AnalysisView.Visibility = Visibility.Visible;

            ResetTabButtons();
            TabAnalizBtn.Background = Th("SurfaceHi");
            TabAnalizBtn.Foreground = Th("AccentText");
        }

        private void TabVoiceChat_Click(object sender, RoutedEventArgs e)
        {
            HideAllViews();
            VoiceChatView.Visibility = Visibility.Visible;

            ResetTabButtons();
            TabVoiceChatBtn.Background = Th("SurfaceHi");
            TabVoiceChatBtn.Foreground = Th("AccentText");

            if (VoiceDialoguePanel.Children.Count == 0)
            {
                AddVoiceDialogueTurn(
                    "🌿 MersiNova (Yapay Zeka Asistanı)", 
                    "Merhaba! Ben yapay zeka asistanınız MersiNova. Limon ve portakal bahçenizle ilgili tüm sorularınızı dinlemeye hazırım. " +
                    "Aşağıdaki **'🎙️ BENİ DİNLE'** butonuna basarak doğrudan mikrofonunuza konuşabilirsiniz veya hızlı konulardan birini seçebilirsiniz!", 
                    isUser: false, 
                    speak: true);
            }
        }

        private void TabRekolte_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                HideAllViews();
                RekolteView.Visibility = Visibility.Visible;

                ResetTabButtons();
                TabRekolteBtn.Background = Th("SurfaceHi");
                TabRekolteBtn.Foreground = Th("AccentText");

                RecalculateYieldUI();
            }
            catch { }
        }

        private void TabSql_Click(object sender, RoutedEventArgs e)
        {
            HideAllViews();
            SqlDatabaseView.Visibility = Visibility.Visible;

            ResetTabButtons();
            TabSqlBtn.Background = Th("SurfaceHi");
            TabSqlBtn.Foreground = Th("AccentText");

            LoadSqlTable();
        }

        private void TabToprakSu_Click(object sender, RoutedEventArgs e)
        {
            HideAllViews();
            ToprakSuView.Visibility = Visibility.Visible;

            ResetTabButtons();
            TabToprakSuBtn.Background = Th("SurfaceHi");
            TabToprakSuBtn.Foreground = Th("AccentText");
        }

        private async void TabDestekler_Click(object sender, RoutedEventArgs e)
        {
            HideAllViews();
            DesteklerView.Visibility = Visibility.Visible;

            ResetTabButtons();
            TabDesteklerBtn.Background = Th("SurfaceHi");
            TabDesteklerBtn.Foreground = Th("AccentText");

            ReloadDesteklerFromCurrentContext();
            if (_currentSupports.Count == 0)
            {
                await RefreshDesteklerListAsync(speakUrgent: false);
            }
        }
        private async void BtnManageParcels_Click(object sender, RoutedEventArgs e)
        {
            var manageWin = new ParcelInputWindow(existingParcels: ActiveFarmerParcels, isFirstRegistration: false)
            {
                Owner = this
            };

            if (manageWin.ShowDialog() == true && manageWin.SelectedParcels.Count > 0)
            {
                ActiveFarmerParcels = manageWin.SelectedParcels;
                ActiveFarmerParcel = manageWin.SelectedParcels[0];

                // 0. Aktif konum ve koordinatları seçili parsele göre güncelle
                CurrentLocation = ActiveFarmerParcel.DisplayLocation;
                if (ActiveFarmerParcel.Latitude != 0 && ActiveFarmerParcel.Longitude != 0)
                {
                    CurrentLatitude = ActiveFarmerParcel.Latitude;
                    CurrentLongitude = ActiveFarmerParcel.Longitude;
                }

                // 1. Yeni parsel listesini diske kalıcı kaydet
                string aktifKullanici = string.IsNullOrWhiteSpace(HeaderUsernameText.Text) ? CurrentUsername : HeaderUsernameText.Text.Trim();
                ParcelStorageService.SaveUserParcels(aktifKullanici, ActiveFarmerParcels);

                // 2. Üst bardaki konum etiketini güncelle
                HeaderLocationText.Text = ActiveFarmerParcels.Count > 1
                    ? $"{ActiveFarmerParcel.DisplayLocation} (+{ActiveFarmerParcels.Count - 1})"
                    : ActiveFarmerParcel.DisplayLocation;

                // 3. Destekler sekmesini yeni konum, ürün ve parsel alanıyla anında yeniden hesapla
                ReloadDesteklerFromCurrentContext();
                if (TabDesteklerBtn != null)
                {
                    TabDestekler_Click(TabDesteklerBtn, new RoutedEventArgs());
                }

                // 4. Hava Durumu, 5 Yıllık Yağış Analizi ve Hal Fiyatlarını seçili parsel şehrine göre güncelle
                await HalFiyatlariView.SetParcelLocationAsync(GetActiveParcelCity(), GetSavedParcelCities());
                await LoadLiveWeatherAsync();
                await LoadFiveYearParcelRainfallAsync();
            }
        }

        private string GetActiveParcelCity()
        {
            if (ActiveFarmerParcel != null && !string.IsNullOrWhiteSpace(ActiveFarmerParcel.Il))
                return ActiveFarmerParcel.Il.Trim();

            var firstSaved = ActiveFarmerParcels?.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.Il));
            if (firstSaved != null)
                return firstSaved.Il.Trim();

            if (!string.IsNullOrWhiteSpace(CurrentLocation))
            {
                string ilkParca = CurrentLocation.Split('/')[0].Trim();
                if (!string.IsNullOrWhiteSpace(ilkParca))
                    return ilkParca;
            }

            return "Mersin";
        }

        private List<string> GetSavedParcelCities()
        {
            var cities = new List<string>();
            if (ActiveFarmerParcel != null && !string.IsNullOrWhiteSpace(ActiveFarmerParcel.Il))
                cities.Add(ActiveFarmerParcel.Il.Trim());

            if (ActiveFarmerParcels != null)
            {
                foreach (var p in ActiveFarmerParcels)
                {
                    if (!string.IsNullOrWhiteSpace(p.Il))
                        cities.Add(p.Il.Trim());
                }
            }

            if (cities.Count == 0)
                cities.Add(GetActiveParcelCity());

            return cities;
        }

        private async void TabWeather_Click(object sender, RoutedEventArgs e)
        {
            HideAllViews();
            WeatherView.Visibility = Visibility.Visible;

            ResetTabButtons();
            TabWeatherBtn.Background = Th("SurfaceHi");
            TabWeatherBtn.Foreground = Th("AccentText");

            // Hava durumu ve 5 yıllık yağış analizini güncel parsellerle yenile
            await LoadLiveWeatherAsync();
            await LoadFiveYearParcelRainfallAsync();
        }

        private async void TabHalFiyatlari_Click(object sender, RoutedEventArgs e)
        {
            // Seçili/kayıtlı parselin şehrine göre dinamik hal fiyatları sekmesi
            HideAllViews();
            HalFiyatlariView.Visibility = Visibility.Visible;

            ResetTabButtons();
            TabHalFiyatlariBtn.Background = Th("SurfaceHi");
            TabHalFiyatlariBtn.Foreground = Th("AccentText");

            await HalFiyatlariView.SetParcelLocationAsync(GetActiveParcelCity(), GetSavedParcelCities());
        }

        private void BackToAnaliz_Click(object sender, RoutedEventArgs e)
        {
            TabAnaliz_Click(sender, e);
        }

        private void ResetTabButtons()
        {
            TabAnalizBtn.Background = Brushes.Transparent;
            TabAnalizBtn.Foreground = Th("TextSecondary");
            TabVoiceChatBtn.Background = Brushes.Transparent;
            TabVoiceChatBtn.Foreground = Th("TextSecondary");
            TabRekolteBtn.Background = Brushes.Transparent;
            TabRekolteBtn.Foreground = Th("TextSecondary");
            TabSqlBtn.Background = Brushes.Transparent;
            TabSqlBtn.Foreground = Th("TextSecondary");
            TabToprakSuBtn.Background = Brushes.Transparent;
            TabToprakSuBtn.Foreground = Th("TextSecondary");
            TabDesteklerBtn.Background = Brushes.Transparent;
            TabDesteklerBtn.Foreground = Th("TextSecondary");
            TabWeatherBtn.Background = Brushes.Transparent;
            TabWeatherBtn.Foreground = Th("TextSecondary");
            TabHalFiyatlariBtn.Background = Brushes.Transparent;
            TabHalFiyatlariBtn.Foreground = Th("TextSecondary");
        }

        // ==================== TOPRAK & SULAMA SUYU ANALİZ MERKEZİ ====================
        private void InitializeToprakSuView()
        {
            ToprakSuView.Children.Clear();
            SetDyn(ToprakSuView, Panel.BackgroundProperty, "AppBg");

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(28, 18, 28, 28)
            };
            var mainStack = new StackPanel
            {
                MaxWidth = 1060,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            var titleBlock = new TextBlock
            {
                Text = "🌱 Laboratuvar Toprak & Sulama Suyu Analiz Merkezi (Aktif Düzenleme)",
                FontSize = 21,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 6)
            };
            SetDyn(titleBlock, TextBlock.ForegroundProperty, "TextPrimary");
            mainStack.Children.Add(titleBlock);

            var subBlock = new TextBlock
            {
                Text = "PDF raporunu yükleyin veya aşağıdaki kutulardan değerleri doğrudan düzenleyip 'Yeniden Hesapla' butonuna basın.",
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 16)
            };
            SetDyn(subBlock, TextBlock.ForegroundProperty, "TextSecondary");
            mainStack.Children.Add(subBlock);

            var uploadBox = new Border
            {
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(24, 20, 24, 20),
                Cursor = Cursors.Hand,
                AllowDrop = true
            };
            SetDyn(uploadBox, Border.BackgroundProperty, "Surface");
            SetDyn(uploadBox, Border.BorderBrushProperty, "Accent");

            var uploadStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            uploadStack.Children.Add(new TextBlock
            {
                Text = "📄",
                FontSize = 34,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 6)
            });

            var uploadPrompt = new TextBlock
            {
                Text = "Toprak & Su Analiz PDF Dosyasını Seçmek İçin Tıklayın veya Buraya Sürükleyin",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            SetDyn(uploadPrompt, TextBlock.ForegroundProperty, "AccentText");
            uploadStack.Children.Add(uploadPrompt);

            _tsStatusText = new TextBlock
            {
                Text = "PDF yükledikten sonra çıkan tüm değerleri kutucuklardan düzenleyebilirsiniz.",
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0)
            };
            SetDyn(_tsStatusText, TextBlock.ForegroundProperty, "TextSecondary");
            uploadStack.Children.Add(_tsStatusText);
            uploadBox.Child = uploadStack;

            uploadBox.MouseLeftButtonUp += (s, e) => SelectAndAnalyzeSoilWaterPdf();
            uploadBox.DragOver += (s, e) =>
            {
                e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            uploadBox.Drop += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                    if (files.Length > 0 && files[0].EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                        ProcessSoilWaterPdf(files[0]);
                    else
                        MessageBox.Show("Lütfen geçerli bir PDF dosyası bırakın.", "Uyarı", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };

            mainStack.Children.Add(uploadBox);

            // SONUÇ VE AKTİF DÜZENLEME PANELİ
            _tsResultContainer = new Border
            {
                Visibility = Visibility.Visible,
                Margin = new Thickness(0, 18, 0, 0),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(22)
            };
            SetDyn(_tsResultContainer, Border.BackgroundProperty, "Surface");
            SetDyn(_tsResultContainer, Border.BorderBrushProperty, "BorderStrong");

            var resStack = new StackPanel();

            var headerRow = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var karneTitle = new TextBlock
            {
                Text = "📊 Yapay Zeka Tarla Karnesi & Kazanç Projeksiyonu",
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            SetDyn(karneTitle, TextBlock.ForegroundProperty, "TextPrimary");
            headerRow.Children.Add(karneTitle);

            var badge = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 5, 12, 5),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            SetDyn(badge, Border.BackgroundProperty, "AccentSoft");
            SetDyn(badge, Border.BorderBrushProperty, "Accent");

            _tsScoreBadgeText = new TextBlock
            {
                Text = "Aktif Analiz Hazır",
                FontWeight = FontWeights.Bold
            };
            SetDyn(_tsScoreBadgeText, TextBlock.ForegroundProperty, "AccentText");
            badge.Child = _tsScoreBadgeText;
            headerRow.Children.Add(badge);
            resStack.Children.Add(headerRow);

            // 4 KPI KUTUSU
            var kpiGrid = new Grid { Margin = new Thickness(0, 0, 0, 16) };
            for (int i = 0; i < 4; i++)
                kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var kpi1 = CreateKpiBox("🌍 TOPRAK SAĞLIK SKORU", "%0 / 100", "Canlı hesaplanan skor", "Gold", "GoldText", out _tsKpiSoilPctText);
            kpi1.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(kpi1, 0);
            kpiGrid.Children.Add(kpi1);

            var kpi2 = CreateKpiBox("💧 SULAMA SUYU KALİTESİ", "%0 Uygun", "Tuzluluk & sertlik analizi", "Blue", "BlueText", out _tsKpiWaterPctText);
            kpi2.Margin = new Thickness(4, 0, 4, 0);
            Grid.SetColumn(kpi2, 1);
            kpiGrid.Children.Add(kpi2);

            var kpi3 = CreateKpiBox("📈 BEKLENEN VERİM ARTIŞI", "+%0 Tonaj", "Reçete uygulandığında", "Accent", "AccentText", out _tsKpiYieldGainText);
            kpi3.Margin = new Thickness(4, 0, 4, 0);
            Grid.SetColumn(kpi3, 2);
            kpiGrid.Children.Add(kpi3);

            var kpi4 = CreateKpiBox("💰 DEKAR BAŞINA EK KAZANÇ", "+₺0 / da", "Verim + gübre tasarrufu", "Orange", "Orange", out _tsKpiProfitGainText);
            kpi4.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(kpi4, 3);
            kpiGrid.Children.Add(kpi4);

            resStack.Children.Add(kpiGrid);

            // AKTİF DÜZENLENEBİLİR PARAMETRE KARTLARI (SOL: TOPRAK, SAĞ: SU)
            var paramGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            paramGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            paramGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            paramGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // SOL KART: TOPRAK ÖLÇÜMLERİ
            var soilCard = new Border
            {
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16)
            };
            SetDyn(soilCard, Border.BackgroundProperty, "SurfaceAlt");
            SetDyn(soilCard, Border.BorderBrushProperty, "Gold");

            var soilStack = new StackPanel();
            var soilTitle = new TextBlock
            {
                Text = "🔬 TOPRAK TAHLİL DEĞERLERİ (DÜZENLENEBİLİR)",
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 10)
            };
            SetDyn(soilTitle, TextBlock.ForegroundProperty, "GoldText");
            soilStack.Children.Add(soilTitle);

            soilStack.Children.Add(CreateEditableRow("Parsel Adı:", string.IsNullOrWhiteSpace(CurrentLocation) ? "Erdemli Parsel-1" : CurrentLocation, out _txtParselAdi, 230));
            soilStack.Children.Add(CreateEditablePairRow("Toprak pH:", "7.82", out _txtToprakPh, "Tuzluluk EC (dS/m):", "1.95", out _txtToprakEc));
            soilStack.Children.Add(CreateEditablePairRow("Organik Madde (%):", "1.42", out _txtOrganikMadde, "Azot N (ppm):", "210", out _txtAzotN));
            soilStack.Children.Add(CreateEditablePairRow("Fosfor P (ppm):", "9.2", out _txtFosforP, "Potasyum K (ppm):", "460", out _txtPotasyumK));
            soilStack.Children.Add(CreateEditablePairRow("Demir Fe (ppm):", "2.8", out _txtDemirFe, "Çinko Zn (ppm):", "0.48", out _txtCinkoZn));
            soilCard.Child = soilStack;
            Grid.SetColumn(soilCard, 0);
            paramGrid.Children.Add(soilCard);

            // SAĞ KART: SULAMA SUYU ÖLÇÜMLERİ
            var waterCard = new Border
            {
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16)
            };
            SetDyn(waterCard, Border.BackgroundProperty, "SurfaceAlt");
            SetDyn(waterCard, Border.BorderBrushProperty, "Blue");

            var waterStack = new StackPanel();
            var waterTitle = new TextBlock
            {
                Text = "🚰 SULAMA SUYU DEĞERLERİ (DÜZENLENEBİLİR)",
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 10)
            };
            SetDyn(waterTitle, TextBlock.ForegroundProperty, "BlueText");
            waterStack.Children.Add(waterTitle);

            waterStack.Children.Add(CreateEditableRow("Sulama Suyu pH:", "7.45", out _txtSuPh, 110));
            waterStack.Children.Add(CreateEditableRow("Su Tuzluluğu EC (dS/m):", "1.35", out _txtSuEc, 110));
            waterStack.Children.Add(CreateEditableRow("Su Sertliği (mg/L):", "240", out _txtSuSertlik, 110));
            waterStack.Children.Add(CreateEditableRow("Sülfat Oranı (mg/L):", "210", out _txtSuSulfat, 110));

            var recalcBtn = CreateRoundedActionButton("🔄 Değerleri Güncelle & Yeniden Hesapla", "Accent", "OnAccent");
            recalcBtn.Margin = new Thickness(0, 12, 0, 0);
            recalcBtn.Click += (s, e) => RecalculateFromEditableBoxes(speakResult: true);
            waterStack.Children.Add(recalcBtn);

            waterCard.Child = waterStack;
            Grid.SetColumn(waterCard, 2);
            paramGrid.Children.Add(waterCard);

            resStack.Children.Add(paramGrid);

            var dosageCard = CreateInfoSubCard("🧪 DEKAR BAŞINA NET UYGULAMA & DOZAJ REÇETESİ (HEMEN UYGULA)", out _tsDosageText, "AccentText");
            dosageCard.Margin = new Thickness(0, 0, 0, 14);
            resStack.Children.Add(dosageCard);

            var commentCard = CreateInfoSubCard("💡 NEDEN BU İŞLEMLERİ YAPMALISINIZ? (BİLİMSEL & EKONOMİK ANALİZ)", out _tsCommentText, "Orange");
            commentCard.Margin = new Thickness(0, 0, 0, 14);
            resStack.Children.Add(commentCard);

            var cropCard = CreateInfoSubCard("🌾 SONRAKİ AŞAMADA NE EKİLMELİ? (ÜRÜN UYUM YÜZDELERİ)", out _tsCropAdviceText, "BlueText");
            resStack.Children.Add(cropCard);

            _tsResultContainer.Child = resStack;
            mainStack.Children.Add(_tsResultContainer);

            scroll.Content = mainStack;
            ToprakSuView.Children.Add(scroll);

            Dispatcher.InvokeAsync(() => RecalculateFromEditableBoxes(speakResult: false));
        }

        private static Button CreateRoundedActionButton(string content, string bgKey, string fgKey, string? borderKey = null)
        {
            var btn = new Button
            {
                Content = content,
                FontWeight = FontWeights.Bold,
                FontSize = 12.5,
                Padding = new Thickness(14, 9, 14, 9),
                BorderThickness = borderKey != null ? new Thickness(1.2) : new Thickness(0),
                Cursor = Cursors.Hand
            };
            SetDyn(btn, Control.BackgroundProperty, bgKey);
            SetDyn(btn, Control.ForegroundProperty, fgKey);
            if (borderKey != null) SetDyn(btn, Control.BorderBrushProperty, borderKey);

            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            borderFactory.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            borderFactory.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            borderFactory.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            borderFactory.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

            var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            cpFactory.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cpFactory.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(cpFactory);

            btn.Template = new ControlTemplate(typeof(Button)) { VisualTree = borderFactory };
            return btn;
        }

        private StackPanel CreateEditableRow(string label, string defaultVal, out TextBox tb, double boxWidth)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 7) };
            var lbl = new TextBlock
            {
                Text = label,
                Width = 165,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            SetDyn(lbl, TextBlock.ForegroundProperty, "TextSoft");
            row.Children.Add(lbl);

            tb = CreateStyledNumberBox(defaultVal, boxWidth);
            row.Children.Add(tb);
            return row;
        }

        private Grid CreateEditablePairRow(string label1, string val1, out TextBox tb1, string label2, string val2, out TextBox tb2)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var p1 = new StackPanel { Orientation = Orientation.Horizontal };
            var lbl1 = new TextBlock { Text = label1, Width = 135, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            SetDyn(lbl1, TextBlock.ForegroundProperty, "TextSoft");
            p1.Children.Add(lbl1);
            tb1 = CreateStyledNumberBox(val1, 75);
            p1.Children.Add(tb1);
            Grid.SetColumn(p1, 0);
            g.Children.Add(p1);

            var p2 = new StackPanel { Orientation = Orientation.Horizontal };
            var lbl2 = new TextBlock { Text = label2, Width = 135, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            SetDyn(lbl2, TextBlock.ForegroundProperty, "TextSoft");
            p2.Children.Add(lbl2);
            tb2 = CreateStyledNumberBox(val2, 75);
            p2.Children.Add(tb2);
            Grid.SetColumn(p2, 2);
            g.Children.Add(p2);

            return g;
        }

        private TextBox CreateStyledNumberBox(string text, double width)
        {
            var tb = new TextBox
            {
                Text = text,
                Width = width,
                Padding = new Thickness(7, 4, 7, 4),
                BorderThickness = new Thickness(1.2),
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5
            };
            SetDyn(tb, Control.BackgroundProperty, "InputBg");
            SetDyn(tb, Control.ForegroundProperty, "TextPrimary");
            SetDyn(tb, Control.BorderBrushProperty, "BorderStrong");
            SetDyn(tb, System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "Accent");

            tb.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    RecalculateFromEditableBoxes(speakResult: true);
                }
            };
            return tb;
        }

        private static double ParseBoxDouble(TextBox? tb, double fallback = 0)
        {
            if (tb == null || string.IsNullOrWhiteSpace(tb.Text)) return fallback;
            string clean = tb.Text.Trim().Replace(',', '.');
            return double.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out double val) ? val : fallback;
        }

        private void RecalculateFromEditableBoxes(bool speakResult)
        {
            try
            {
                var sonuc = new ToprakSuAnalizSonucu
                {
                    ParselBilgisi = string.IsNullOrWhiteSpace(_txtParselAdi?.Text) ? CurrentLocation : _txtParselAdi.Text.Trim(),
                    ToprakPh = ParseBoxDouble(_txtToprakPh),
                    ToprakEc = ParseBoxDouble(_txtToprakEc),
                    OrganikKarbon = ParseBoxDouble(_txtOrganikMadde),
                    AzotN = ParseBoxDouble(_txtAzotN),
                    FosforP = ParseBoxDouble(_txtFosforP),
                    PotasyumK = ParseBoxDouble(_txtPotasyumK),
                    DemirFe = ParseBoxDouble(_txtDemirFe),
                    CinkoZn = ParseBoxDouble(_txtCinkoZn),
                    SuPh = ParseBoxDouble(_txtSuPh),
                    SuEcDsM = ParseBoxDouble(_txtSuEc),
                    SuSertlik = ParseBoxDouble(_txtSuSertlik),
                    SuSulfat = ParseBoxDouble(_txtSuSulfat)
                };

                var servis = new SoilWaterAnalysisService();
                servis.AnlikOzelRaporUret(sonuc);
                UISonuclariniGuncelle(sonuc);

                if (_tsStatusText != null)
                    _tsStatusText.Text = $"✅ Canlı Güncellendi: {sonuc.ParselBilgisi} (Değerleri değiştirip 'Yeniden Hesapla'ya basabilirsiniz)";

                if (speakResult)
                {
                    string sesli = $"{sonuc.ParselBilgisi} için değerler güncellendi. Toprak sağlık skorunuz yüzde {sonuc.ToprakSaglikYuzdesi}, " +
                                   $"beklenen verim artışı yüzde {sonuc.BeklenenVerimArtisiYuzde} ve dekara ek kazanç {sonuc.DekarBasinaEkKazancTl:N0} lira olarak yeniden hesaplandı.";
                    _speech.SpeakAsync(sesli);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Hesaplama hatası: {ex.Message}", "MersiNova", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void UISonuclariniGuncelle(ToprakSuAnalizSonucu sonuc)
        {
            if (_tsScoreBadgeText != null) _tsScoreBadgeText.Text = $"🏅 {sonuc.VerimlilikDurumu}";
            if (_tsKpiSoilPctText != null) _tsKpiSoilPctText.Text = $"%{sonuc.ToprakSaglikYuzdesi} / 100";
            if (_tsKpiWaterPctText != null) _tsKpiWaterPctText.Text = $"%{sonuc.SuKaliteYuzdesi} Uygun";
            if (_tsKpiYieldGainText != null) _tsKpiYieldGainText.Text = $"+%{sonuc.BeklenenVerimArtisiYuzde} Verim";
            if (_tsKpiProfitGainText != null) _tsKpiProfitGainText.Text = $"+₺{sonuc.DekarBasinaEkKazancTl:N0} / da";

            if (_tsDosageText != null) _tsDosageText.Text = sonuc.DekarDozajRecetesi;
            if (_tsCommentText != null) _tsCommentText.Text = sonuc.DetayliYorum;
            if (_tsCropAdviceText != null) _tsCropAdviceText.Text = sonuc.SonrakiAsamaEkimOnerisi;
        }

        private Border CreateKpiBox(string label, string defaultValue, string subLabel, string borderKey, string valueKey, out TextBlock valueBlock)
        {
            var box = new Border
            {
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 12, 14, 12)
            };
            SetDyn(box, Border.BackgroundProperty, "SurfaceAlt");
            SetDyn(box, Border.BorderBrushProperty, borderKey);

            var sp = new StackPanel();
            var lbl = new TextBlock { Text = label, FontSize = 10.5, FontWeight = FontWeights.Bold };
            SetDyn(lbl, TextBlock.ForegroundProperty, "TextSecondary");
            sp.Children.Add(lbl);

            valueBlock = new TextBlock
            {
                Text = defaultValue,
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 4, 0, 2)
            };
            SetDyn(valueBlock, TextBlock.ForegroundProperty, valueKey);
            sp.Children.Add(valueBlock);

            var sub = new TextBlock { Text = subLabel, FontSize = 11 };
            SetDyn(sub, TextBlock.ForegroundProperty, "TextSecondary");
            sp.Children.Add(sub);

            box.Child = sp;
            return box;
        }

        private Border CreateInfoSubCard(string title, out TextBlock bodyTextBlock, string titleKey)
        {
            var card = new Border
            {
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16)
            };
            SetDyn(card, Border.BackgroundProperty, "SurfaceAlt");
            SetDyn(card, Border.BorderBrushProperty, "BorderStrong");

            var sp = new StackPanel();
            var hdr = new TextBlock
            {
                Text = title,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            SetDyn(hdr, TextBlock.ForegroundProperty, titleKey);
            sp.Children.Add(hdr);

            bodyTextBlock = new TextBlock
            {
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 20
            };
            SetDyn(bodyTextBlock, TextBlock.ForegroundProperty, "TextPrimary");
            sp.Children.Add(bodyTextBlock);
            card.Child = sp;
            return card;
        }

        private void SelectAndAnalyzeSoilWaterPdf()
        {
            var pdfSecici = new OpenFileDialog
            {
                Title = "Toprak ve Su Analiz Raporunu Seçin (PDF)",
                Filter = "PDF Belgeleri (*.pdf)|*.pdf"
            };
            if (pdfSecici.ShowDialog() == true)
                ProcessSoilWaterPdf(pdfSecici.FileName);
        }

        private void ProcessSoilWaterPdf(string filePath)
        {
            try
            {
                var analizServisi = new SoilWaterAnalysisService();
                var sonuc = analizServisi.PdfAnalizEt(filePath, CurrentLocation);

                if (_txtParselAdi != null) _txtParselAdi.Text = sonuc.ParselBilgisi;
                if (_txtToprakPh != null) _txtToprakPh.Text = sonuc.ToprakPh.ToString(CultureInfo.InvariantCulture);
                if (_txtToprakEc != null) _txtToprakEc.Text = sonuc.ToprakEc.ToString(CultureInfo.InvariantCulture);
                if (_txtOrganikMadde != null) _txtOrganikMadde.Text = sonuc.OrganikKarbon.ToString(CultureInfo.InvariantCulture);
                if (_txtAzotN != null) _txtAzotN.Text = sonuc.AzotN.ToString(CultureInfo.InvariantCulture);
                if (_txtFosforP != null) _txtFosforP.Text = sonuc.FosforP.ToString(CultureInfo.InvariantCulture);
                if (_txtPotasyumK != null) _txtPotasyumK.Text = sonuc.PotasyumK.ToString(CultureInfo.InvariantCulture);
                if (_txtDemirFe != null) _txtDemirFe.Text = sonuc.DemirFe.ToString(CultureInfo.InvariantCulture);
                if (_txtCinkoZn != null) _txtCinkoZn.Text = sonuc.CinkoZn.ToString(CultureInfo.InvariantCulture);

                if (_txtSuPh != null) _txtSuPh.Text = sonuc.SuPh.ToString(CultureInfo.InvariantCulture);
                if (_txtSuEc != null) _txtSuEc.Text = sonuc.SuEcDsM.ToString(CultureInfo.InvariantCulture);
                if (_txtSuSertlik != null) _txtSuSertlik.Text = sonuc.SuSertlik.ToString(CultureInfo.InvariantCulture);
                if (_txtSuSulfat != null) _txtSuSulfat.Text = sonuc.SuSulfat.ToString(CultureInfo.InvariantCulture);

                UISonuclariniGuncelle(sonuc);

                if (_tsStatusText != null)
                {
                    _tsStatusText.Text = sonuc.PdfMetniOkunduMu
                        ? $"✅ PDF Yüklendi: {sonuc.ParselBilgisi} — Kutulardan dilediğiniz değeri düzenleyip yeniden hesaplatabilirsiniz."
                        : "⚠️ PDF metni otomatik çözülemedi — Lütfen kutucuklara değerleri el ile girip 'Yeniden Hesapla'ya basın.";
                }

                string sesliOzet = sonuc.PdfMetniOkunduMu
                    ? $"{sonuc.ParselBilgisi} analiz edildi. Toprak sağlık skorunuz yüzde {sonuc.ToprakSaglikYuzdesi}. Kutulardan değerleri dilediğiniz gibi düzenleyebilirsiniz."
                    : "PDF dosyasındaki sayılar otomatik okunamadı. Ekrandaki kutucuklara değerleri yazıp yeniden hesapla butonuna basabilirsiniz.";
                _speech.SpeakAsync(sesliOzet);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"PDF analizi sırasında hata oluştu: {ex.Message}", "MersiNova Analiz Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ==================== OTONOM TARIMSAL DESTEK & HİBE TAKVİMİ ====================
        private List<FarmerParcelInfo> GetEffectiveParcels()
        {
            if (ActiveFarmerParcels != null && ActiveFarmerParcels.Count > 0)
                return ActiveFarmerParcels;
            if (ActiveFarmerParcel != null)
                return new List<FarmerParcelInfo> { ActiveFarmerParcel };

            string parsedIl = "Mersin";
            string parsedIlce = "Erdemli";
            if (!string.IsNullOrWhiteSpace(CurrentLocation))
            {
                var parts = CurrentLocation.Split(new[] { '/', '-' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 1 && !string.IsNullOrWhiteSpace(parts[0]))
                    parsedIl = parts[0].Trim();
                if (parts.Length >= 2 && !string.IsNullOrWhiteSpace(parts[1]))
                    parsedIlce = parts[1].Trim();
            }

            return new List<FarmerParcelInfo>
            {
                new FarmerParcelInfo
                {
                    Il = parsedIl,
                    Ilce = parsedIlce,
                    Mahalle = CurrentLocation,
                    AlanM2 = 10000,
                    Latitude = CurrentLatitude,
                    Longitude = CurrentLongitude
                }
            };
        }

        private void ReloadDesteklerFromCurrentContext()
        {
            var parcels = GetEffectiveParcels();
            var filtered = AgriculturalSupportService.GetAllSupports(parcels, CurrentLocation, _destekSelectedCrop);
            RenderDestekCards(filtered);
        }

        private void InitializeDesteklerView()
        {
            DesteklerView.Children.Clear();
            SetDyn(DesteklerView, Panel.BackgroundProperty, "AppBg");

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(28, 18, 28, 28)
            };
            var mainStack = new StackPanel
            {
                MaxWidth = 1060,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            // Başlık & Kontrol Satırı
            var topGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel();
            var titleBlock = new TextBlock
            {
                Text = "🏛️ Tarımsal Destek & Hibe Takvimi (Otonom Güncelleme)",
                FontSize = 21,
                FontWeight = FontWeights.Bold
            };
            SetDyn(titleBlock, TextBlock.ForegroundProperty, "TextPrimary");
            titleStack.Children.Add(titleBlock);

            _destekStatusText = new TextBlock
            {
                Text = "Tarım ve Orman Bakanlığı aktif destekleme kalemleri parsel alanınıza göre hesaplanıyor...",
                FontSize = 12.5,
                Margin = new Thickness(0, 4, 0, 0)
            };
            SetDyn(_destekStatusText, TextBlock.ForegroundProperty, "TextSecondary");
            titleStack.Children.Add(_destekStatusText);
            Grid.SetColumn(titleStack, 0);
            topGrid.Children.Add(titleStack);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var speakBtn = CreateRoundedActionButton("🔊 Destek Özetini Dinle", "SurfaceHi", "AccentText", "Accent");
            speakBtn.Margin = new Thickness(0, 0, 10, 0);
            speakBtn.Click += (s, e) => SpeakDesteklerSummary();
            btnRow.Children.Add(speakBtn);

            var refreshBtn = CreateRoundedActionButton("🔄 Güncel Destekleri Sorgula", "Accent", "OnAccent");
            refreshBtn.Click += async (s, e) => await RefreshDesteklerListAsync(speakUrgent: false, forceRefresh: true);
            btnRow.Children.Add(refreshBtn);

            Grid.SetColumn(btnRow, 1);
            topGrid.Children.Add(btnRow);
            mainStack.Children.Add(topGrid);

            // Acil Başvuru Uyarı Bandı
            _destekUrgentBanner = new Border
            {
                Visibility = Visibility.Collapsed,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16, 11, 16, 11),
                Margin = new Thickness(0, 0, 0, 14)
            };
            SetDyn(_destekUrgentBanner, Border.BackgroundProperty, "DangerSoft");
            SetDyn(_destekUrgentBanner, Border.BorderBrushProperty, "Danger");

            _destekUrgentText = new TextBlock
            {
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            SetDyn(_destekUrgentText, TextBlock.ForegroundProperty, "DangerText");
            _destekUrgentBanner.Child = _destekUrgentText;
            mainStack.Children.Add(_destekUrgentBanner);

            // 3 Özet KPI Kartı
            var kpiGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            for (int i = 0; i < 3; i++)
                kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var k1 = CreateKpiBox("📋 AKTİF DESTEK PROGRAMI", "0 Program", "Süresi devam eden başvurular", "Accent", "AccentText", out _destekKpiCountText);
            k1.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(k1, 0);
            kpiGrid.Children.Add(k1);

            var k2 = CreateKpiBox("📐 HESAPLANAN PARSEL ALANI", "10,0 Dönüm", "Kayıtlı ÇKS / TKGM parsel toplamı", "Blue", "BlueText", out _destekKpiAreaText);
            k2.Margin = new Thickness(4, 0, 4, 0);
            Grid.SetColumn(k2, 1);
            kpiGrid.Children.Add(k2);

            var k3 = CreateKpiBox("💰 TAHMİNİ TOPLAM HİBE POTANSİYELİ", "₺0", "Tüm uygun desteklerin toplamı", "Gold", "GoldText", out _destekKpiTotalGrantText);
            k3.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(k3, 2);
            kpiGrid.Children.Add(k3);

            mainStack.Children.Add(kpiGrid);

            // Arama, Konum, Ürün ve Hızlı Filtre Çubuğu (Bellek içi hızlı filtreleme)
            var filterBar = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 14)
            };
            SetDyn(filterBar, Border.BackgroundProperty, "Surface");
            SetDyn(filterBar, Border.BorderBrushProperty, "Border");

            var filterOuter = new StackPanel();

            var filterTopRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var locPill = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            SetDyn(locPill, Border.BackgroundProperty, "BlueSoft");
            SetDyn(locPill, Border.BorderBrushProperty, "Blue");

            _destekLocationBadgeText = new TextBlock
            {
                Text = "📍 Konum: Mersin",
                FontSize = 11.5,
                FontWeight = FontWeights.Bold
            };
            SetDyn(_destekLocationBadgeText, TextBlock.ForegroundProperty, "BlueText");
            locPill.Child = _destekLocationBadgeText;
            DockPanel.SetDock(locPill, Dock.Left);
            filterTopRow.Children.Add(locPill);

            var cropPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(cropPanel, Dock.Right);
            var cropLabel = new TextBlock
            {
                Text = "🌱 Ürün Filtresi:",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            SetDyn(cropLabel, TextBlock.ForegroundProperty, "TextSecondary");
            cropPanel.Children.Add(cropLabel);

            _destekCropCombo = new ComboBox
            {
                Width = 225,
                FontSize = 11.5,
                Padding = new Thickness(8, 4, 8, 4),
                ItemsSource = new[]
                {
                    "Tüm Ürünler",
                    "Narenciye (Limon / Portakal)",
                    "Örtü Altı / Sera / Muz",
                    "Fındık",
                    "Çay",
                    "Hububat (Buğday / Arpa)",
                    "Baklagil (Nohut / Mercimek)",
                    "Pamuk / Ayçiçeği / Çeltik",
                    "Zeytin / Meyve"
                },
                SelectedIndex = 0
            };
            _destekCropCombo.SelectionChanged += (s, e) =>
            {
                if (_destekCropCombo.SelectedItem is string chosen)
                {
                    _destekSelectedCrop = chosen;
                    ReloadDesteklerFromCurrentContext();
                }
            };
            cropPanel.Children.Add(_destekCropCombo);
            filterTopRow.Children.Add(cropPanel);

            var locHint = new TextBlock
            {
                Text = "Üst menüden il/ilçe veya parsel değiştirdiğinizde destekler otomatik güncellenir.",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(4, 0, 12, 0)
            };
            SetDyn(locHint, TextBlock.ForegroundProperty, "TextMuted");
            filterTopRow.Children.Add(locHint);
            filterOuter.Children.Add(filterTopRow);

            var filterGrid = new Grid();
            filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var searchBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 12, 0)
            };
            SetDyn(searchBorder, Border.BackgroundProperty, "InputBg");
            SetDyn(searchBorder, Border.BorderBrushProperty, "BorderStrong");

            var searchRow = new DockPanel();
            var searchIcon = new TextBlock
            {
                Text = "🔍",
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            DockPanel.SetDock(searchIcon, Dock.Left);
            searchRow.Children.Add(searchIcon);

            _destekSearchBox = new TextBox
            {
                FontSize = 12.5,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Destek adı, kategori, bölge veya başvuru yerine göre filtreleyin"
            };
            SetDyn(_destekSearchBox, TextBox.ForegroundProperty, "TextPrimary");
            SetDyn(_destekSearchBox, TextBox.CaretBrushProperty, "Accent");
            _destekSearchBox.TextChanged += (s, e) => RenderFilteredDestekCards();
            searchRow.Children.Add(_destekSearchBox);
            searchBorder.Child = searchRow;
            Grid.SetColumn(searchBorder, 0);
            filterGrid.Children.Add(searchBorder);

            var filterBtnPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _destekFilterAllBtn = CreateDestekFilterPill("Tümü", "all");
            _destekFilterUrgentBtn = CreateDestekFilterPill("🚨 Acil (≤15 Gün)", "urgent");
            _destekFilterActiveBtn = CreateDestekFilterPill("✅ Aktif", "active");
            _destekFilterAllBtn.Margin = new Thickness(0, 0, 6, 0);
            _destekFilterUrgentBtn.Margin = new Thickness(0, 0, 6, 0);

            filterBtnPanel.Children.Add(_destekFilterAllBtn);
            filterBtnPanel.Children.Add(_destekFilterUrgentBtn);
            filterBtnPanel.Children.Add(_destekFilterActiveBtn);
            Grid.SetColumn(filterBtnPanel, 1);
            filterGrid.Children.Add(filterBtnPanel);

            filterOuter.Children.Add(filterGrid);
            filterBar.Child = filterOuter;
            mainStack.Children.Add(filterBar);
            UpdateDestekFilterButtonStyles();

            _destekCardsPanel = new StackPanel();
            mainStack.Children.Add(_destekCardsPanel);

            scroll.Content = mainStack;
            DesteklerView.Children.Add(scroll);

            ReloadDesteklerFromCurrentContext();
        }

        private Button CreateDestekFilterPill(string label, string mode)
        {
            var btn = new Button
            {
                Content = label,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(12, 6, 12, 6),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1),
                Template = GetSupportApplyButtonTemplate()
            };
            btn.Click += (s, e) =>
            {
                _destekFilterMode = mode;
                UpdateDestekFilterButtonStyles();
                RenderFilteredDestekCards();
            };
            return btn;
        }

        private void UpdateDestekFilterButtonStyles()
        {
            void ApplyStyle(Button? btn, bool selected)
            {
                if (btn == null) return;
                SetDyn(btn, Button.BackgroundProperty, selected ? "AccentSoft" : "SurfaceAlt");
                SetDyn(btn, Button.ForegroundProperty, selected ? "AccentText" : "TextSoft");
                SetDyn(btn, Button.BorderBrushProperty, selected ? "Accent" : "BorderStrong");
            }

            ApplyStyle(_destekFilterAllBtn, _destekFilterMode == "all");
            ApplyStyle(_destekFilterUrgentBtn, _destekFilterMode == "urgent");
            ApplyStyle(_destekFilterActiveBtn, _destekFilterMode == "active");
        }

        private static ControlTemplate GetSupportApplyButtonTemplate()
        {
            if (_supportApplyBtnTemplate != null)
                return _supportApplyBtnTemplate;

            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            borderFactory.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) });
            borderFactory.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) });
            borderFactory.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) });
            borderFactory.SetBinding(Border.PaddingProperty, new Binding("Padding") { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) });

            var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            contentFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            contentFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(contentFactory);

            template.VisualTree = borderFactory;
            template.Seal();
            _supportApplyBtnTemplate = template;
            return _supportApplyBtnTemplate;
        }

        private async Task RefreshDesteklerListAsync(bool speakUrgent, bool forceRefresh = false)
        {
            try
            {
                if (_destekStatusText != null)
                    _destekStatusText.Text = "⏳ Güncel tarımsal destek ve hibe duyuruları senkronize ediliyor...";

                var parcels = GetEffectiveParcels();
                var list = await AgriculturalSupportService.GetLatestSupportsAsync(
                    parcels,
                    forceRefresh,
                    CurrentLocation,
                    _destekSelectedCrop);
                RenderDestekCards(list);

                if (speakUrgent)
                {
                    SpeakDesteklerSummary();
                }
            }
            catch (Exception ex)
            {
                if (_destekStatusText != null)
                    _destekStatusText.Text = $"⚠️ Destek listesi güncellenirken hata oluştu: {ex.Message}";
            }
        }

        private void RenderDestekCards(List<AgriculturalSupportItem> items)
        {
            // Süresi geçmiş veya geçersiz kayıtların UI katmanında da gösterilmesini kesin olarak engelle
            DateTime today = DateTime.Today;
            _currentSupports = (items ?? new List<AgriculturalSupportItem>())
                .Where(x => AgriculturalSupportService.IsSupportValidAndActive(x, today))
                .ToList();

            var effectiveParcels = GetEffectiveParcels();
            var activeProvinces = AgriculturalSupportService.ExtractActiveProvinces(effectiveParcels, CurrentLocation);
            string provinceSummary = activeProvinces.Count > 0 ? string.Join(", ", activeProvinces) : "Türkiye Geneli";

            double donum = _currentSupports.Count > 0 && _currentSupports[0].ToplamDonum > 0
                ? _currentSupports[0].ToplamDonum
                : AgriculturalSupportService.HesaplaToplamDonum(effectiveParcels);

            double totalPotential = _currentSupports.Sum(x => x.TahminiToplamDestek);
            var urgentList = _currentSupports.Where(x => x.AcilBildirimMi).ToList();

            if (_destekLocationBadgeText != null)
                _destekLocationBadgeText.Text = $"📍 Aktif İl: {provinceSummary}";

            if (_destekKpiCountText != null) _destekKpiCountText.Text = $"{_currentSupports.Count} Aktif Destek";
            if (_destekKpiAreaText != null) _destekKpiAreaText.Text = $"{donum:N1} Dönüm (Da)";
            if (_destekKpiTotalGrantText != null) _destekKpiTotalGrantText.Text = $"₺{totalPotential:N0}";

            if (_destekStatusText != null)
            {
                string cropSuffix = _destekSelectedCrop == "Tüm Ürünler" ? "" : $" • Ürün: {_destekSelectedCrop}";
                _destekStatusText.Text = _currentSupports.Count > 0
                    ? $"✅ {provinceSummary} için {_currentSupports.Count} uygun 2026 destekleme programı • Alan: {donum:N1} Da{cropSuffix}"
                    : $"{provinceSummary} konumu ve seçili filtreler için aktif tarımsal destek kaydı bulunamadı.";
            }

            if (_destekUrgentBanner != null && _destekUrgentText != null)
            {
                if (urgentList.Count > 0)
                {
                    string names = string.Join("  •  ", urgentList.Select(u =>
                        u.KalanGun == 0 ? $"{u.DestekAdi} (SON GÜN!)" : $"{u.DestekAdi} (Son {u.KalanGun} gün)"));
                    _destekUrgentText.Text = $"🚨 ACİL BAŞVURU UYARISI ({urgentList.Count} Destekte Son 15 Gün!):  {names}";
                    _destekUrgentBanner.Visibility = Visibility.Visible;
                }
                else
                {
                    _destekUrgentBanner.Visibility = Visibility.Collapsed;
                }
            }

            RenderFilteredDestekCards();
        }

        private void RenderFilteredDestekCards()
        {
            if (_destekCardsPanel == null) return;
            _destekCardsPanel.Children.Clear();

            string query = (_destekSearchBox?.Text ?? string.Empty).Trim();
            IEnumerable<AgriculturalSupportItem> filtered = _currentSupports;

            if (_destekFilterMode == "urgent")
                filtered = filtered.Where(x => x.AcilBildirimMi);
            else if (_destekFilterMode == "active")
                filtered = filtered.Where(x => x.AktifMi);

            if (!string.IsNullOrEmpty(query))
            {
                filtered = filtered.Where(x =>
                    x.DestekAdi.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                    x.Kategori.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                    x.Aciklama.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                    x.BasvuruYeri.Contains(query, StringComparison.CurrentCultureIgnoreCase));
            }

            var visibleItems = filtered.ToList();

            if (visibleItems.Count == 0)
            {
                var emptyCard = new Border
                {
                    CornerRadius = new CornerRadius(14),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(24, 28, 24, 28),
                    Margin = new Thickness(0, 4, 0, 12)
                };
                SetDyn(emptyCard, Border.BackgroundProperty, "Surface");
                SetDyn(emptyCard, Border.BorderBrushProperty, "BorderStrong");

                var emptyText = new TextBlock
                {
                    Text = _currentSupports.Count == 0
                        ? "📭 Şu anda başvuru süresi açık ve parsel alanınıza uygun tarımsal destek bulunmuyor."
                        : "🔎 Seçili filtre veya arama kriterine uygun tarımsal destek kaydı bulunamadı.",
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
                SetDyn(emptyText, TextBlock.ForegroundProperty, "TextSecondary");
                emptyCard.Child = emptyText;
                _destekCardsPanel.Children.Add(emptyCard);
                return;
            }

            var sharedBtnTemplate = GetSupportApplyButtonTemplate();

            foreach (var item in visibleItems)
            {
                string accentKey = item.AcilBildirimMi ? "Danger" : (item.BaslamadiMi ? "Gold" : "Accent");
                string badgeBgKey = item.AcilBildirimMi ? "DangerSoft" : (item.BaslamadiMi ? "GoldSoft" : "AccentSoft");
                string badgeFgKey = item.AcilBildirimMi ? "DangerText" : (item.BaslamadiMi ? "GoldText" : "AccentText");

                var card = new Border
                {
                    BorderThickness = new Thickness(1.2),
                    CornerRadius = new CornerRadius(14),
                    Margin = new Thickness(0, 0, 0, 12),
                    ClipToBounds = true
                };
                SetDyn(card, Border.BackgroundProperty, "Surface");
                SetDyn(card, Border.BorderBrushProperty, item.AcilBildirimMi ? "Danger" : "BorderStrong");

                var outerGrid = new Grid();
                outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
                outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                // Sol durum şeridi (hızlı görsel tarama için)
                var leftStrip = new Border();
                SetDyn(leftStrip, Border.BackgroundProperty, accentKey);
                Grid.SetColumn(leftStrip, 0);
                outerGrid.Children.Add(leftStrip);

                var stack = new StackPanel { Margin = new Thickness(18, 15, 18, 15) };
                Grid.SetColumn(stack, 1);

                // Üst Satır: Destek Adı + Kategori + Durum Rozeti + Başvuru Butonu
                var headerDock = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };

                var rightActions = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Top
                };
                DockPanel.SetDock(rightActions, Dock.Right);

                var badgeBorder = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 5, 10, 5),
                    VerticalAlignment = VerticalAlignment.Center
                };
                SetDyn(badgeBorder, Border.BackgroundProperty, badgeBgKey);
                SetDyn(badgeBorder, Border.BorderBrushProperty, accentKey);

                var badgeTxt = new TextBlock
                {
                    Text = item.DurumRozeti,
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold
                };
                SetDyn(badgeTxt, TextBlock.ForegroundProperty, badgeFgKey);
                badgeBorder.Child = badgeTxt;
                rightActions.Children.Add(badgeBorder);

                bool hasDirectLink = item.ResmiLinkDogrulandiMi;
                string safeTargetUrl = item.GuvenliResmiLink;

                var applyBtn = new Button
                {
                    Content = hasDirectLink ? "Başvuruya Git ↗" : "Resmi Portal ↗",
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Padding = new Thickness(13, 6, 13, 6),
                    Margin = new Thickness(8, 0, 0, 0),
                    Cursor = Cursors.Hand,
                    BorderThickness = new Thickness(hasDirectLink ? 0 : 1),
                    Template = sharedBtnTemplate,
                    ToolTip = hasDirectLink
                        ? $"Resmi başvuru sayfasını aç: {safeTargetUrl}"
                        : "Bu destek için doğrudan başvuru bağlantısı eksik veya hatalı. Tarım ve Orman Bakanlığı ana sayfası açılır."
                };

                if (hasDirectLink)
                {
                    SetDyn(applyBtn, Button.BackgroundProperty, "Accent");
                    SetDyn(applyBtn, Button.ForegroundProperty, "OnAccent");
                }
                else
                {
                    SetDyn(applyBtn, Button.BackgroundProperty, "SurfaceHi");
                    SetDyn(applyBtn, Button.ForegroundProperty, "TextPrimary");
                    SetDyn(applyBtn, Button.BorderBrushProperty, "BorderStrong");
                }

                applyBtn.Click += async (s, ev) => await OpenOfficialSupportUrlAsync(safeTargetUrl, applyBtn);

                rightActions.Children.Add(applyBtn);
                headerDock.Children.Add(rightActions);

                var titleCol = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
                var nameTxt = new TextBlock
                {
                    Text = $"🏛️ {item.DestekAdi}",
                    FontSize = 15.5,
                    FontWeight = FontWeights.Bold,
                    TextWrapping = TextWrapping.Wrap
                };
                SetDyn(nameTxt, TextBlock.ForegroundProperty, "TextPrimary");
                titleCol.Children.Add(nameTxt);

                var tagRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                tagRow.Children.Add(CreateSupportChip($"🏷️ {item.Kategori}", "SurfaceAlt", "Border", "TextSoft"));
                tagRow.Children.Add(item.BolgeselOzelMi
                    ? CreateSupportChip($"🗺️ Bölge Özel: {item.Bolge}", "BlueSoft", "Blue", "BlueText")
                    : CreateSupportChip($"🌍 {item.Bolge}", "SurfaceAlt", "Border", "TextSoft"));
                if (item.MinAlanDekar > 0)
                {
                    tagRow.Children.Add(CreateSupportChip($"📐 Min. {item.MinAlanDekar:N0} Da", "GoldSoft", "Gold", "GoldText"));
                }
                if (!hasDirectLink)
                {
                    tagRow.Children.Add(CreateSupportChip("ℹ️ Genel Bakanlık Yönlendirmesi", "GoldSoft", "Gold", "GoldText"));
                }
                titleCol.Children.Add(tagRow);

                headerDock.Children.Add(titleCol);
                stack.Children.Add(headerDock);

                // Açıklama
                if (!string.IsNullOrWhiteSpace(item.Aciklama))
                {
                    var descTxt = new TextBlock
                    {
                        Text = item.Aciklama,
                        FontSize = 13,
                        LineHeight = 20,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, 12)
                    };
                    SetDyn(descTxt, TextBlock.ForegroundProperty, "TextSoft");
                    stack.Children.Add(descTxt);
                }

                // Yapılandırılmış 3 Sütunlu Bilgi Şeridi
                var infoStrip = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(12, 10, 12, 10)
                };
                SetDyn(infoStrip, Border.BackgroundProperty, "SurfaceAlt");
                SetDyn(infoStrip, Border.BorderBrushProperty, "Border");

                var infoGrid = new Grid();
                infoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star) });
                infoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
                infoGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });

                var colDate = CreateSupportInfoColumn("📅 BAŞVURU DÖNEMİ", item.TarihAraligiText, null, null, "BlueText");
                colDate.Margin = new Thickness(0, 0, 10, 0);
                Grid.SetColumn(colDate, 0);
                infoGrid.Children.Add(colDate);

                var colGrant = CreateSupportInfoColumn(
                    "💰 TAHMİNİ HİBE HESABI",
                    item.TahminiTutarText,
                    item.HesaplamaDetayText,
                    item.KatsayiDetayText,
                    "GoldText");
                colGrant.Margin = new Thickness(0, 0, 10, 0);
                Grid.SetColumn(colGrant, 1);
                infoGrid.Children.Add(colGrant);

                var colPlace = CreateSupportInfoColumn("📍 BAŞVURU YERİ", string.IsNullOrWhiteSpace(item.BasvuruYeri) ? "İlçe Tarım ve Orman Müdürlüğü" : item.BasvuruYeri, null, null, "TextPrimary");
                Grid.SetColumn(colPlace, 2);
                infoGrid.Children.Add(colPlace);

                infoStrip.Child = infoGrid;
                stack.Children.Add(infoStrip);

                outerGrid.Children.Add(stack);
                card.Child = outerGrid;
                _destekCardsPanel.Children.Add(card);
            }
        }

        private static StackPanel CreateSupportInfoColumn(string label, string value, string? subValue, string? extraValue, string valueFgKey)
        {
            var sp = new StackPanel();
            var lbl = new TextBlock
            {
                Text = label,
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 3)
            };
            SetDyn(lbl, TextBlock.ForegroundProperty, "TextMuted");
            sp.Children.Add(lbl);

            var val = new TextBlock
            {
                Text = value,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap
            };
            SetDyn(val, TextBlock.ForegroundProperty, valueFgKey);
            sp.Children.Add(val);

            if (!string.IsNullOrWhiteSpace(subValue))
            {
                var sub = new TextBlock
                {
                    Text = subValue,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                SetDyn(sub, TextBlock.ForegroundProperty, "AccentText");
                sp.Children.Add(sub);
            }

            if (!string.IsNullOrWhiteSpace(extraValue))
            {
                var extra = new TextBlock
                {
                    Text = extraValue,
                    FontSize = 10.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                };
                SetDyn(extra, TextBlock.ForegroundProperty, "TextSecondary");
                sp.Children.Add(extra);
            }

            return sp;
        }

        internal static async Task OpenOfficialSupportUrlAsync(string? rawUrl, Button? sourceButton = null)
        {
            object? originalContent = sourceButton?.Content;
            if (sourceButton != null)
            {
                sourceButton.IsEnabled = false;
                sourceButton.Content = "Doğrulanıyor...";
            }

            try
            {
                var (resolvedUrl, redirected, note) = await AgriculturalSupportService.ResolveReachableOfficialUrlAsync(rawUrl);

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = resolvedUrl,
                    UseShellExecute = true
                });

                if (redirected && !string.IsNullOrWhiteSpace(note))
                {
                    // Kullanıcıyı bloklamadan güvenli yönlendirme bilgisini log/tooltip olarak yansıt
                    if (sourceButton != null)
                        sourceButton.ToolTip = $"{note}\nAçılan adres: {resolvedUrl}";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Resmi site açılırken hata oluştu:\n{ex.Message}", "Bağlantı Hatası", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                if (sourceButton != null)
                {
                    sourceButton.Content = originalContent;
                    sourceButton.IsEnabled = true;
                }
            }
        }

        private static Border CreateSupportChip(string text, string bgKey, string borderKey, string fgKey)
        {
            var chip = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 8, 6)
            };
            SetDyn(chip, Border.BackgroundProperty, bgKey);
            SetDyn(chip, Border.BorderBrushProperty, borderKey);

            var tb = new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold
            };
            SetDyn(tb, TextBlock.ForegroundProperty, fgKey);
            chip.Child = tb;
            return chip;
        }

        private void SpeakDesteklerSummary()
        {
            if (_currentSupports.Count == 0)
            {
                _speech.SpeakAsync("Şu anda aktif tarımsal destekleme kaydı bulunmuyor.");
                return;
            }

            double donum = AgriculturalSupportService.HesaplaToplamDonum(GetEffectiveParcels());
            double total = _currentSupports.Sum(x => x.TahminiToplamDestek);
            var urgent = _currentSupports.Where(x => x.AcilBildirimMi).ToList();

            string speech = $"{donum:N1} dönüm kayıtlı parseliniz için toplam {_currentSupports.Count} adet aktif tarımsal destek programı bulunuyor. " +
                            $"Tahmini toplam hibe potansiyeliniz {total:N0} Türk Lirasıdır. ";
            if (urgent.Count > 0)
            {
                speech += $"Dikkat! {urgent.Count} destek programında son başvuru tarihine 15 günden az kaldı: " +
                          string.Join(", ", urgent.Select(u => $"{u.DestekAdi} için son {u.KalanGun} gün")) + ".";
            }
            _speech.SpeakAsync(speech);
        }

        // ==================== LIVE METEOROLOGICAL SERVICE & CARD BUILDER ====================
        private async void RefreshWeather_Click(object sender, RoutedEventArgs e)
        {
            await LoadLiveWeatherAsync();
            await LoadFiveYearParcelRainfallAsync();
        }

        private void SpeakWeatherReport_Click(object sender, RoutedEventArgs e)
        {
            if (_currentWeatherData == null) return;
            string speech = $"Meteoroloji genel müdürlüğü ve radar uydusu {_currentWeatherData.LocationName} raporu: " +
                            $"Şu an sıcaklık {_currentWeatherData.CurrentTemp:F0} derece, bağıl nem yüzde {_currentWeatherData.CurrentHumidity:F0}, rüzgar saatte {_currentWeatherData.CurrentWindSpeed:F0} kilometre. " +
                            $"{_currentWeatherData.HailWarningText}. {_currentWeatherData.RainWarningText}";
            _speech.SpeakAsync(speech);
        }

        private async Task LoadLiveWeatherAsync()
        {
            try
            {
                // Arka planda 5 yıllık parsel yağış verisini beklemeden başlat (önbelleğe alır)
                _ = LoadFiveYearParcelRainfallAsync();
                _currentWeatherData = await _weather.GetWeatherAsync(CurrentLatitude, CurrentLongitude, CurrentLocation);

                // Update Header Badges & Ticker
                HeaderUsernameText.Text = CurrentUsername;
                HeaderLocationText.Text = _currentWeatherData.LocationName;
                ToastLocationText.Text = $"📍 Doğrulanan Parsel: {_currentWeatherData.LocationName}";
                LiveWeatherTickerText.Text = $"📍 {_currentWeatherData.LocationName} • {_currentWeatherData.CurrentTemp:F1}°C • {_currentWeatherData.CurrentWeatherIcon} {_currentWeatherData.CurrentWeatherDescription} • Nem: %{_currentWeatherData.CurrentHumidity:F0} • Rüzgar: {_currentWeatherData.CurrentWindSpeed:F0} km/s";

                // Update Hail Alert Badge
                if (AlertHailBadgeBorder != null && AlertHailTitleText != null)
                {
                    if (_currentWeatherData.HasSevereHailWarning)
                    {
                        AlertHailBadgeBorder.Background = Th("DangerSoft");
                        AlertHailBadgeBorder.BorderBrush = Th("Danger");
                        AlertHailTitleText.Text = "🚨 DOLU RİSKİ";
                        AlertHailTitleText.Foreground = Th("DangerText");
                        AlertHailText.Text = _currentWeatherData.HailWarningText;
                    }
                    else
                    {
                        AlertHailBadgeBorder.Background = Th("SurfaceAlt");
                        AlertHailBadgeBorder.BorderBrush = Th("Accent");
                        AlertHailTitleText.Text = "🛡️ DOLU DURUMU";
                        AlertHailTitleText.Foreground = Th("AccentText");
                        AlertHailText.Text = "Dolu riski bulunmuyor; hava narenciye için emniyetli.";
                    }
                }

                // Update Rain Alert Badge
                if (AlertRainBadgeBorder != null && AlertRainTitleText != null)
                {
                    if (_currentWeatherData.HasRainWarning)
                    {
                        AlertRainBadgeBorder.Background = Th("SurfaceAlt");
                        AlertRainBadgeBorder.BorderBrush = Th("Danger");
                        AlertRainTitleText.Text = "🌧️ SAĞANAK UYARISI";
                        AlertRainTitleText.Foreground = Th("DangerText");
                        AlertRainText.Text = _currentWeatherData.RainWarningText;
                    }
                    else
                    {
                        AlertRainBadgeBorder.Background = Th("SurfaceAlt");
                        AlertRainBadgeBorder.BorderBrush = Th("Blue");
                        AlertRainTitleText.Text = "☀️ YAĞIŞ RAPORU";
                        AlertRainTitleText.Foreground = Th("BlueText");
                        AlertRainText.Text = "Aşırı sağanak beklenmiyor; narenciye için elverişli.";
                    }
                }

                // Keep AlertBannerBar collapsed by default unless user toggles it
                if (AlertBannerBar != null)
                {
                    AlertBannerBar.Visibility = Visibility.Collapsed;
                }

                // Update Saha Analizi 7-Day Weather & Google Earth Card
                if (SahaWeatherLocationText != null) SahaWeatherLocationText.Text = _currentWeatherData.LocationName;
                if (SahaHeroWeatherIcon != null) SahaHeroWeatherIcon.Text = _currentWeatherData.CurrentWeatherIcon;
                if (SahaHeroTempText != null) SahaHeroTempText.Text = $"{_currentWeatherData.CurrentTemp:F1}°C";
                if (SahaHeroDescText != null) SahaHeroDescText.Text = _currentWeatherData.CurrentWeatherDescription;
                if (SahaBannerLocationText != null) SahaBannerLocationText.Text = $"📍 {_currentWeatherData.LocationName} Parseli";
                if (SahaHeroParamsText != null) SahaHeroParamsText.Text = $"💧 Nem: %{_currentWeatherData.CurrentHumidity:F0}  •  💨 Rüzgar: {_currentWeatherData.CurrentWindSpeed:F0} km/s  •  🌧️ Yağış: {_currentWeatherData.CurrentPrecipitation:F1} mm";

                // Update WeatherView
                WeatherViewLocationText.Text = _currentWeatherData.LocationName;
                WeatherViewCoordsText.Text = $"🌐 {_currentWeatherData.Latitude:F4}° K, {_currentWeatherData.Longitude:F4}° D";

                HeroWeatherIcon.Text = _currentWeatherData.CurrentWeatherIcon;
                HeroTempText.Text = _currentWeatherData.CurrentTemp.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
                HeroWeatherDesc.Text = _currentWeatherData.CurrentWeatherDescription;
                HeroHumidityText.Text = $"%{_currentWeatherData.CurrentHumidity:F0}";
                HeroWindText.Text = $"{_currentWeatherData.CurrentWindSpeed:F0} km/s";
                HeroRainText.Text = $"{_currentWeatherData.CurrentPrecipitation:F1} mm";
                HeroRiskText.Text = _currentWeatherData.HasSevereHailWarning ? "Dolu Riski!" : "Risk Yok (Emniyetli)";
                HeroRiskText.Foreground = _currentWeatherData.HasSevereHailWarning 
                    ? Th("DangerText") 
                    : Th("AccentText");

                // Weather advice box: reassuring when no risk
                if (WeatherAdviceBorder != null && WeatherAdviceTitle != null && WeatherAdviceIcon != null)
                {
                    if (_currentWeatherData.HasSevereHailWarning || _currentWeatherData.HasRainWarning)
                    {
                        WeatherAdviceBorder.Background = Th("DangerSoft");
                        WeatherAdviceBorder.BorderBrush = Th("Danger");
                        WeatherAdviceIcon.Text = "🚨";
                        WeatherAdviceTitle.Text = "METEOROLOJİK ERKEN UYARI VE ALINACAK ZİRAİ TEDBİRLER";
                        WeatherAdviceTitle.Foreground = Th("DangerText");
                        WeatherAdviceDetailText.Text = $"{_currentWeatherData.HailWarningText}\n\n{_currentWeatherData.RainWarningText}";
                    }
                    else
                    {
                        WeatherAdviceBorder.Background = Th("AccentSoft");
                        WeatherAdviceBorder.BorderBrush = Th("Accent");
                        WeatherAdviceIcon.Text = "🛡️";
                        WeatherAdviceTitle.Text = "METEOROLOJİK DEĞERLENDİRME: HAVA ŞARTLARI EMNİYETLİ";
                        WeatherAdviceTitle.Foreground = Th("AccentText");
                        WeatherAdviceDetailText.Text = $"📍 {_currentWeatherData.LocationName} bölgesinde narenciyeye zarar verebilecek dolu, fırtına veya aşırı sağanak yağış riski bulunmamaktadır. Hava şartları sulama, gübreleme ve rutin bahçe bakımı için tamamen elverişli ve emniyetli seyretmektedir.";
                    }
                    // Afet Radarı kartını erken uyarı kutusuyla senkronize et
                    if (WeatherAdviceDetailText.Text.Contains("şiddetli yağış") || WeatherAdviceDetailText.Text.Contains("Don riski") || WeatherAdviceDetailText.Text.Contains("dolu"))
                    {
                        HeroRiskText.Text = "Yağış / Hava Riski";
                        HeroRiskText.Foreground = Th("Orange");
                    }
                    else
                    {
                        HeroRiskText.Text = "Risk Yok (Emniyetli)";
                        HeroRiskText.Foreground = Th("AccentText");
                    }
                }

                BuildDailyCardsUI(_currentWeatherData.DailyForecasts);
            }
            catch
            {
            }
        }

        private void ToggleSahaWeather_Click(object sender, RoutedEventArgs e)
        {
            if (SahaWeatherContentGrid.Visibility == Visibility.Visible)
            {
                SahaWeatherContentGrid.Visibility = Visibility.Collapsed;
                ToggleSahaWeatherBtn.Content = "▼";
            }
            else
            {
                SahaWeatherContentGrid.Visibility = Visibility.Visible;
                ToggleSahaWeatherBtn.Content = "▲";
            }
        }

        private void LoadSahaBannerImage()
        {
            try
            {
                string[] candidates = [
                    System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "limonlu_google_earth.jpg"),
                    System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Samples", "limonlu_google_earth.jpg"),
                    System.IO.Path.Combine(App.SamplesDirectory, "limonlu_google_earth.jpg"),
                    System.IO.Path.Combine(Directory.GetCurrentDirectory(), "limonlu_google_earth.jpg"),
                    System.IO.Path.Combine(Directory.GetCurrentDirectory(), "Samples", "limonlu_google_earth.jpg"),
                    @"C:\Users\HALİDE\.gemini\antigravity-ide\scratch\MersiNova\limonlu_google_earth.jpg",
                    System.IO.Path.Combine(App.SamplesDirectory, "limonlu_earth_satellite.jpg")
                ];

                foreach (var path in candidates)
                {
                    if (File.Exists(path))
                    {
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.UriSource = new Uri(path, UriKind.Absolute);
                        bitmap.EndInit();
                        bitmap.Freeze();
                        SahaWeatherBannerImage.Source = bitmap;
                        break;
                    }
                }
            }
            catch { }
        }

        private void BuildDailyCardsUI(List<DayForecast> forecasts)
        {
            DailyCardsPanel.Children.Clear();
            foreach (var f in forecasts)
            {
                var card = new Border
                {
                    Width = 150,
                    Height = 220,
                    Background = Th("Surface"),
                    BorderBrush = f.RainProb >= 50 
                        ? Th("Blue") 
                        : Th("Border"),
                    BorderThickness = new Thickness(1.5),
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(12, 10, 12, 10),
                    Margin = new Thickness(0, 0, 10, 0)
                };

                var sp = new StackPanel();

                // Day Name & Date
                var dayTxt = new TextBlock
                {
                    Text = f.DayName,
                    FontWeight = FontWeights.Bold,
                    FontSize = 13,
                    Foreground = Th("TextPrimary"),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                var dateTxt = new TextBlock
                {
                    Text = f.Date.ToString("dd MMMM", new System.Globalization.CultureInfo("tr-TR")),
                    FontSize = 10,
                    Foreground = Th("TextSecondary"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 1, 0, 4)
                };

                // Icon
                var iconTxt = new TextBlock
                {
                    Text = f.Icon,
                    FontSize = 32,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 2)
                };

                // Description
                var descTxt = new TextBlock
                {
                    Text = f.Description,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Th("GoldText"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };

                // Temp Max / Min
                var tempSp = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 4, 0, 4)
                };
                var maxT = new TextBlock
                {
                    Text = $"{f.MaxTemp:F0}°",
                    FontWeight = FontWeights.Bold,
                    FontSize = 14,
                    Foreground = Th("DangerText"),
                    Margin = new Thickness(0, 0, 6, 0)
                };
                var minT = new TextBlock
                {
                    Text = $"{f.MinTemp:F0}°",
                    FontSize = 13,
                    Foreground = Th("BlueText")
                };
                tempSp.Children.Add(maxT);
                tempSp.Children.Add(minT);

                // Rain Prob badge
                var rainBadge = new Border
                {
                    Background = f.RainProb >= 50 
                        ? Th("BlueSoft") 
                        : Th("SurfaceAlt"),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(6, 2, 6, 2),
                    Margin = new Thickness(0, 2, 0, 4),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                var rainTxt = new TextBlock
                {
                    Text = $"🌧️ %{f.RainProb} • {f.RainAmount:F0}mm",
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = f.RainProb >= 50 
                        ? Th("BlueText") 
                        : Th("TextSecondary")
                };
                rainBadge.Child = rainTxt;

                // Agricultural Tip
                var tipTxt = new TextBlock
                {
                    Text = f.AgriculturalTip,
                    FontSize = 9.5,
                    Foreground = Th("AccentText"),
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    MaxHeight = 32
                };

                sp.Children.Add(dayTxt);
                sp.Children.Add(dateTxt);
                sp.Children.Add(iconTxt);
                sp.Children.Add(descTxt);
                sp.Children.Add(tempSp);
                sp.Children.Add(rainBadge);
                sp.Children.Add(tipTxt);

                card.Child = sp;
                DailyCardsPanel.Children.Add(card);
            }

            // Also populate 1-Week Cards in Saha Analizi (Saha Analizi Üst Paneli)
            if (DailyCardsPanelSaha != null)
            {
                DailyCardsPanelSaha.Children.Clear();
                foreach (var f in forecasts)
                {
                    var card = new Border
                    {
                        Width = 130,
                        Height = 138,
                        Background = Th("Surface"),
                        BorderBrush = f.RainProb >= 50 
                            ? Th("Blue") 
                            : Th("Border"),
                        BorderThickness = new Thickness(1.2),
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(8, 6, 8, 6),
                        Margin = new Thickness(0, 0, 8, 0)
                    };

                    var sp = new StackPanel();

                    // Day Name & Date
                    var dayTxt = new TextBlock
                    {
                        Text = f.DayName,
                        FontWeight = FontWeights.Bold,
                        FontSize = 11.5,
                        Foreground = Th("TextPrimary"),
                        HorizontalAlignment = HorizontalAlignment.Center
                    };
                    var dateTxt = new TextBlock
                    {
                        Text = f.Date.ToString("dd MMM", new System.Globalization.CultureInfo("tr-TR")),
                        FontSize = 9.5,
                        Foreground = Th("TextSecondary"),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 0, 0, 2)
                    };

                    // Icon
                    var iconTxt = new TextBlock
                    {
                        Text = f.Icon,
                        FontSize = 24,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 1, 0, 1)
                    };

                    // Temp Max / Min
                    var tempSp = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 2, 0, 2)
                    };
                    var maxT = new TextBlock
                    {
                        Text = $"{f.MaxTemp:F0}°",
                        FontWeight = FontWeights.Bold,
                        FontSize = 12.5,
                        Foreground = Th("DangerText"),
                        Margin = new Thickness(0, 0, 4, 0)
                    };
                    var minT = new TextBlock
                    {
                        Text = $"{f.MinTemp:F0}°",
                        FontSize = 11.5,
                        Foreground = Th("BlueText")
                    };
                    tempSp.Children.Add(maxT);
                    tempSp.Children.Add(minT);

                    // Rain Prob badge
                    var rainBadge = new Border
                    {
                        Background = f.RainProb >= 50 
                            ? Th("BlueSoft") 
                            : Th("SurfaceAlt"),
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(6, 1, 6, 1),
                        Margin = new Thickness(0, 1, 0, 2),
                        HorizontalAlignment = HorizontalAlignment.Center
                    };
                    var rainTxt = new TextBlock
                    {
                        Text = $"🌧️ %{f.RainProb}",
                        FontSize = 9.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = f.RainProb >= 50 
                            ? Th("BlueText") 
                            : Th("TextSecondary")
                    };
                    rainBadge.Child = rainTxt;

                    // Agricultural Tip
                    var tipTxt = new TextBlock
                    {
                        Text = f.AgriculturalTip,
                        FontSize = 8.5,
                        Foreground = Th("AccentText"),
                        TextWrapping = TextWrapping.Wrap,
                        TextAlignment = TextAlignment.Center,
                        MaxHeight = 24,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };

                    sp.Children.Add(dayTxt);
                    sp.Children.Add(dateTxt);
                    sp.Children.Add(iconTxt);
                    sp.Children.Add(tempSp);
                    sp.Children.Add(rainBadge);
                    sp.Children.Add(tipTxt);

                    card.Child = sp;
                    DailyCardsPanelSaha.Children.Add(card);
                }
            }
        }

        // ==================== FRUIT SELECTION (LİMON / PORTAKAL) FOR CHAT ====================
        private void ChatSelectFruit_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn) return;
            string fruit = (btn.Tag as string) ?? "limon";

            if (fruit == "limon")
            {
                LimonChipsPanel.Visibility = Visibility.Visible;
                PortakalChipsPanel.Visibility = Visibility.Collapsed;
                ChatActiveFruitSubtitle.Text = "🍋 Limon Reçeteleri";
                ChatActiveFruitSubtitle.Foreground = Th("GoldText");

                ChatSelectLimonBtn.Background = Th("GoldSoft");
                ChatSelectLimonBtn.BorderBrush = Th("Gold");
                ChatLimonBtnText.Foreground = Th("GoldText");
                ChatLimonBtnText.FontWeight = FontWeights.Bold;

                ChatSelectPortakalBtn.Background = Th("SurfaceAlt");
                ChatSelectPortakalBtn.BorderBrush = Th("BorderStrong");
                ChatPortakalBtnText.Foreground = Th("TextSecondary");
                ChatPortakalBtnText.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                LimonChipsPanel.Visibility = Visibility.Collapsed;
                PortakalChipsPanel.Visibility = Visibility.Visible;
                ChatActiveFruitSubtitle.Text = "🍊 Portakal Reçeteleri";
                ChatActiveFruitSubtitle.Foreground = Th("Orange");

                ChatSelectPortakalBtn.Background = Th("OrangeSoft");
                ChatSelectPortakalBtn.BorderBrush = Th("Orange");
                ChatPortakalBtnText.Foreground = Th("Orange");
                ChatPortakalBtnText.FontWeight = FontWeights.Bold;

                ChatSelectLimonBtn.Background = Th("SurfaceAlt");
                ChatSelectLimonBtn.BorderBrush = Th("BorderStrong");
                ChatLimonBtnText.Foreground = Th("TextSecondary");
                ChatLimonBtnText.FontWeight = FontWeights.SemiBold;
            }

            ChipsScrollViewer.ScrollToHorizontalOffset(0);
        }

        // ==================== HORIZONTAL CHIPS SCROLLING ====================
        private void ScrollChipsLeft_Click(object sender, RoutedEventArgs e)
        {
            ChipsScrollViewer.ScrollToHorizontalOffset(ChipsScrollViewer.HorizontalOffset - 180);
        }

        private void ScrollChipsRight_Click(object sender, RoutedEventArgs e)
        {
            ChipsScrollViewer.ScrollToHorizontalOffset(ChipsScrollViewer.HorizontalOffset + 180);
        }

        // ==================== DEDICATED LIVE TWO-WAY VOICE & LISTENING ====================
        private void ToggleListen_Click(object sender, RoutedEventArgs e)
        {
            if (!_isListening)
            {
                StartListening();
            }
            else
            {
                StopListeningAndProcess();
            }
        }

        private void StartListening()
        {
            _isListening = true;
            _speech.Stop();

            ListenBtnText.Text = "🔴 DİNLİYORUM... (Konuşmanız Bitince Cevaplar)";
            ListenBtnIcon.Text = "🔴";
            LiveVoiceStatusText.Text = "🎙️ Sizi Dinliyorum... Lütfen Konuşun";
            LiveVoiceStatusText.Foreground = Th("DangerText");
            LiveVoiceSubText.Text = "Mikrofonunuz dinleniyor. Sözünüz bitince otomatik yanıtlayacağım.";
            VoiceOrbIcon.Text = "👂";

            SoundWaveBars.Visibility = Visibility.Visible;
            FinishSpeakingBtn.Visibility = Visibility.Visible;

            StartWaveAnimation();

            LiveVoiceInputBox.Focus();
            if (LiveVoiceInputBox.Text == (string)LiveVoiceInputBox.Tag)
            {
                LiveVoiceInputBox.Text = "";
            }
            _lastVoiceText = LiveVoiceInputBox.Text;

            // Trigger Windows native dictation (Win + H)
            TriggerWindowsVoiceTyping();

            // Auto silence-detection timer: when user stops speaking for 1.8 seconds, answer!
            _silenceTimer?.Stop();
            _silenceTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(1800)
            };
            _silenceTimer.Tick += (s, e) =>
            {
                string currentText = LiveVoiceInputBox.Text.Trim();
                if (!string.IsNullOrEmpty(currentText) && currentText != (string)LiveVoiceInputBox.Tag)
                {
                    if (currentText == _lastVoiceText)
                    {
                        StopListeningAndProcess();
                    }
                    else
                    {
                        _lastVoiceText = currentText;
                    }
                }
            };
            _silenceTimer.Start();
        }

        private void StopListeningAndProcess()
        {
            if (!_isListening) return;
            _isListening = false;
            _silenceTimer?.Stop();
            StopWaveAnimation();

            ListenBtnText.Text = "BENİ DİNLE (Konuşmaya Başla)";
            ListenBtnIcon.Text = "🎙️";
            SoundWaveBars.Visibility = Visibility.Collapsed;
            FinishSpeakingBtn.Visibility = Visibility.Collapsed;

            string spoken = LiveVoiceInputBox.Text.Trim();
            if (!string.IsNullOrEmpty(spoken) && spoken != (string)LiveVoiceInputBox.Tag)
            {
                LiveVoiceInputBox.Text = "";
                ExecuteVoiceDialogue(spoken);
            }
            else
            {
                LiveVoiceStatusText.Text = "🟢 Nova Dinlemeye Hazır";
                LiveVoiceStatusText.Foreground = Th("AccentText");
                LiveVoiceSubText.Text = "Soru sormak için 'Beni Dinle'ye basabilir veya soru yazabilirsiniz.";
                VoiceOrbIcon.Text = "🎙️";
            }
        }

        private void FinishSpeaking_Click(object sender, RoutedEventArgs e)
        {
            StopListeningAndProcess();
        }

        private void TriggerWindowsVoiceTyping()
        {
            try
            {
                keybd_event(VK_LWIN, 0, 0, UIntPtr.Zero);
                keybd_event(VK_H, 0, 0, UIntPtr.Zero);
                keybd_event(VK_H, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                keybd_event(VK_LWIN, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
            catch { }
        }

        private void StartWaveAnimation()
        {
            _waveTimer?.Stop();
            _waveTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(120)
            };
            _waveTimer.Tick += (s, e) =>
            {
                Wave1.Height = _waveRng.Next(8, 28);
                Wave2.Height = _waveRng.Next(16, 42);
                Wave3.Height = _waveRng.Next(24, 48);
                Wave4.Height = _waveRng.Next(14, 38);
                Wave5.Height = _waveRng.Next(8, 26);
            };
            _waveTimer.Start();
        }

        private void StopWaveAnimation()
        {
            _waveTimer?.Stop();
            _waveTimer = null;
        }

        private void QuickVoice_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Content is string question)
            {
                string cleanQ = Regex.Replace(question, @"^[\uD83C-\uDBFF\uDC00-\uDFFF\u2600-\u27BF\s]+", "").Trim();
                ExecuteVoiceDialogue(cleanQ);
            }
        }

        private void SendLiveVoiceMessage_Click(object sender, RoutedEventArgs e)
        {
            string text = LiveVoiceInputBox.Text.Trim();
            if (string.IsNullOrEmpty(text) || text == (string)LiveVoiceInputBox.Tag) return;

            LiveVoiceInputBox.Text = "";
            ExecuteVoiceDialogue(text);
        }

        private void LiveVoiceInputBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                SendLiveVoiceMessage_Click(sender, e);
            }
        }

        private async void ExecuteVoiceDialogue(string userQuestion)
        {
            AnimateVoiceOrb();

            // Add user turn
            AddVoiceDialogueTurn("👤 Siz", userQuestion, isUser: true);

            LiveVoiceStatusText.Text = "🔍 Google & Veri Tabanı Taranıyor, Kaynaklar İnceleniyor...";
            VoiceOrbIcon.Text = "🌐";
            var (replyText, speechText) = await _ai.ChatAsync(userQuestion, _currentImagePath);

            LiveVoiceStatusText.Text = "🌿 MersiNova Kaynakları Sentezledi & Cevaplıyor...";
            VoiceOrbIcon.Text = "🔊";

            // Add MersiNova turn with authentic Turkish speech
            AddVoiceDialogueTurn("🌿 MersiNova (Yapay Zeka Asistanı)", replyText, isUser: false, speak: true, speechContent: speechText);
        }

        private void AddVoiceDialogueTurn(string sender, string message, bool isUser, bool speak = false, string? speechContent = null)
        {
            var card = new Border
            {
                Background = (isUser ? Th("SurfaceAlt") : Th("Surface")),
                BorderBrush = (isUser ? Th("Accent") : Th("Border")),
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 10)
            };

            var stack = new StackPanel();

            var header = new TextBlock
            {
                Text = sender,
                Foreground = (isUser ? Th("AccentText") : Th("BlueText")),
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 4)
            };
            stack.Children.Add(header);

            var tb = new TextBlock
            {
                Foreground = Th("TextPrimary"),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19
            };
            FormatMarkdownText(tb, message);
            stack.Children.Add(tb);

            if (!isUser)
            {
                var replayBtn = new Button
                {
                    Content = "🔊 MersiNova'yı Tekrar Dinle",
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = Th("AccentText"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 6, 0, 0),
                    Cursor = Cursors.Hand
                };
                replayBtn.Click += (s, e) => _speech.SpeakAsync(speechContent ?? message);
                stack.Children.Add(replayBtn);
            }
            card.Tag = (sender, message, isUser, speechContent ?? message);
            card.Child = stack;
            VoiceDialoguePanel.Children.Add(card);

            Dispatcher.InvokeAsync(() => VoiceDialogueScrollViewer.ScrollToEnd());

            if (speak)
            {
                _speech.SpeakAsync(speechContent ?? message);
            }
        }

        private void ClearVoiceDialogue_Click(object sender, RoutedEventArgs e)
        {
            VoiceDialoguePanel.Children.Clear();
            GeminiAgriBrain.ClearHistory();
        }

        private void AnimateVoiceOrb()
        {
            var anim = new DoubleAnimation(130, 150, TimeSpan.FromMilliseconds(250))
            {
                AutoReverse = true
            };
            VoiceOrbBorder.BeginAnimation(WidthProperty, anim);
            VoiceOrbBorder.BeginAnimation(HeightProperty, anim);
        }

        // ==================== REKOLTE & VERİM ENGINE ====================
        private void JumpToYieldCalc_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                TabRekolte_Click(sender, e);
                if (_lastResult != null && YieldCropCombo != null)
                {
                    string plant = _lastResult.DetectedPlant.ToLowerInvariant();
                    if (plant.Contains("portakal") && YieldCropCombo.Items.Count > 1)
                    {
                        YieldCropCombo.SelectedIndex = 1;
                    }
                    else if (YieldCropCombo.Items.Count > 0)
                    {
                        YieldCropCombo.SelectedIndex = 0;
                    }
                }
            }
            catch { }
        }

        // ==================== CROP SELECTION (LİMON / PORTAKAL) FOR REKOLTE ====================
        private void YieldSelectCrop_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (sender is not Button btn) return;
                string crop = (btn.Tag as string) ?? "limon";

                if (crop == "limon")
                {
                    if (YieldCropCombo != null && YieldCropCombo.Items.Count > 0)
                        YieldCropCombo.SelectedIndex = 0;
                }
                else
                {
                    if (YieldCropCombo != null && YieldCropCombo.Items.Count > 1)
                        YieldCropCombo.SelectedIndex = 1;
                }

                SyncYieldCropButtons();
                RecalculateYieldUI();
            }
            catch { }
        }

        private void SyncYieldCropButtons()
        {
            if (YieldCropCombo == null || YieldSelectLimonBtn == null || YieldSelectPortakalBtn == null) return;

            bool isLimon = YieldCropCombo.SelectedIndex <= 0;
            if (isLimon)
            {
                YieldSelectLimonBtn.Background = Th("GoldSoft");
                YieldSelectLimonBtn.BorderBrush = Th("Gold");
                YieldLimonBtnText.Foreground = Th("GoldText");
                YieldLimonBtnText.FontWeight = FontWeights.Bold;

                YieldSelectPortakalBtn.Background = Th("SurfaceAlt");
                YieldSelectPortakalBtn.BorderBrush = Th("BorderStrong");
                YieldPortakalBtnText.Foreground = Th("TextSecondary");
                YieldPortakalBtnText.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                YieldSelectPortakalBtn.Background = Th("OrangeSoft");
                YieldSelectPortakalBtn.BorderBrush = Th("Orange");
                YieldPortakalBtnText.Foreground = Th("Orange");
                YieldPortakalBtnText.FontWeight = FontWeights.Bold;

                YieldSelectLimonBtn.Background = Th("SurfaceAlt");
                YieldSelectLimonBtn.BorderBrush = Th("BorderStrong");
                YieldLimonBtnText.Foreground = Th("TextSecondary");
                YieldLimonBtnText.FontWeight = FontWeights.SemiBold;
            }
        }

        private void YieldInput_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            SyncYieldCropButtons();
            RecalculateYieldUI();
        }

        private void RecalculateYieldUI()
        {
            try
            {
                if (TreeCountSlider == null || FruitPerTreeSlider == null || FruitWeightSlider == null || PricePerKgSlider == null)
                    return;

                int trees = (int)TreeCountSlider.Value;
                int fruits = (int)FruitPerTreeSlider.Value;
                double weight = FruitWeightSlider.Value;
                double price = PricePerKgSlider.Value;
                string selectedText = YieldCropCombo?.SelectedItem?.ToString() ?? "Limon";
                string cropName = selectedText.ToLowerInvariant().Contains("portakal") ? "Portakal" : "Limon";

                TreeCountValueText.Text = $"{trees:N0} Ağaç";
                FruitPerTreeValueText.Text = $"{fruits:N0} Meyve";
                FruitWeightValueText.Text = $"{weight:F0} g";
                PricePerKgValueText.Text = $"{price:F0} TL/kg";

                _currentYield = _ai.CalculateYield(trees, fruits, cropName, weight, price);

                NetTonajKpiText.Text = $"{_currentYield.NetTonnageTon:F2} Ton";
                GrossTonajSubText.Text = $"(Brüt: {_currentYield.GrossTonnageTon:F2} Ton)";
                EstimatedRevenueKpiText.Text = $"₺{_currentYield.EstimatedRevenue:N0} TL";
                TotalFruitCountText.Text = $"{_currentYield.TotalFruitCount:N0} Adet";
                CrateCountText.Text = $"~{_currentYield.CrateCount:N0} Standart Kasa";
                WeeklyWaterText.Text = $"~{_currentYield.WaterNeedLitersWeekly:N0} Litre / Hafta";
                LaborDaysText.Text = $"4 İşçi ile ~{_currentYield.HarvestLaborDays} Gün";

                NovaYieldSummaryText.Text = $"{trees:N0} ağaç ve ağaç başına ortalama {fruits:N0} meyve ile yaklaşık {_currentYield.NetTonnageTon:F2} ton net {cropName} rekoltesi tahmin edilmektedir. " +
                                           $"Tahmini ciro beklentisi ₺{_currentYield.EstimatedRevenue:N0} TL olup, hasat için yaklaşık {_currentYield.CrateCount} standart kasa gerekecektir.";
            }
            catch { }
        }

        private void SpeakYield_Click(object sender, RoutedEventArgs e)
        {
            string speech = $"{_currentYield.TreeCount} ağaç ve ortalama {_currentYield.FruitsPerTree} meyve sayısı ile toplam yaklaşık {_currentYield.NetTonnageTon:F1} ton net rekolte hesaplandı. " +
                           $"Tahmini piyasa getirisi yaklaşık {_currentYield.EstimatedRevenue:N0} Türk Lirasıdır. Yaklaşık {_currentYield.CrateCount} kasa hazırlamanız gerekecektir.";
            _speech.SpeakAsync(speech);
        }

        private void SaveYieldToSql_Click(object sender, RoutedEventArgs e)
        {
            _db.SaveYieldEstimate(_currentYield, "Parsel Rekolte Simülasyonu");
            MessageBox.Show("Rekolte ve gelir hesabı SQLite veritabanına başarıyla kaydedildi!", "MersiNova SQL", MessageBoxButton.OK, MessageBoxImage.Information);
            AddBotMessage($"💾 **Rekolte Kaydedildi:** {_currentYield.CropName} için {_currentYield.NetTonnageTon:F2} Ton ve ₺{_currentYield.EstimatedRevenue:N0} TL gelir tahmini SQL veritabanına işlendi.");
        }

        // ==================== VOICE / SPEECH TOGGLE ====================
        private void VoiceToggle_Click(object sender, RoutedEventArgs e)
        {
            _speech.IsVoiceEnabled = !_speech.IsVoiceEnabled;
            if (_speech.IsVoiceEnabled)
            {
                VoiceStatusText.Text = "MersiNova: Açık";
                VoiceStatusText.Foreground = Th("AccentText");
                VoiceIcon.Text = "🔊";
                _speech.SpeakAsync("MersiNova sesli asistan aktif edildi.");
            }
            else
            {
                _speech.Stop();
                VoiceStatusText.Text = "MersiNova: Sessiz";
                VoiceStatusText.Foreground = Th("TextSecondary");
                VoiceIcon.Text = "🔇";
            }
        }



        private void OpenGoogleEarthWeb_Click(object sender, MouseButtonEventArgs e)
        {
            try
            {
                string url = $"https://earth.google.com/web/@{CurrentLatitude},{CurrentLongitude},35a,1200d,35y,0h,0t,0r";
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch { }
        }

        private void VoiceAsk_Click(object sender, RoutedEventArgs e)
        {
            TabVoiceChat_Click(sender, e);
        }

        private void ReplaySpeech_Click(object sender, RoutedEventArgs e)
        {
            if (_lastResult != null)
            {
                _speech.SpeakAsync(_lastResult.SpeechText);
            }
        }

        // ==================== SQL DATABASE VIEW ====================
        private void LoadSqlTable()
        {
            try
            {
                DataTable dt = _db.ExecuteRawQuery("SELECT Id, TarlaAdi, UrunTuru, OlgunlukDurumu, OlgunlukYuzdesi, SulamaGunu, IlacGubreGunu, Tarih FROM TarlaAnalizleri ORDER BY Id DESC;");
                SqlRecordsDataGrid.ItemsSource = dt.DefaultView;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"SQL Hatası: {ex.Message}", "MersiNova SQL", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ExecuteSql_Click(object sender, RoutedEventArgs e)
        {
            string query = SqlQueryBox.Text.Trim();
            if (string.IsNullOrEmpty(query)) return;

            try
            {
                DataTable dt = _db.ExecuteRawQuery(query);
                SqlRecordsDataGrid.ItemsSource = dt.DefaultView;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Sorgu Hatası: {ex.Message}", "SQL Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ==================== PHOTO SELECTION & CAMERA ====================
        private void UploadButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Tarla Meyve/Sebze Fotoğrafı Seçin",
                Filter = "Görsel Dosyaları|*.jpg;*.jpeg;*.png;*.bmp;*.webp|Tüm Dosyalar|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                LoadImage(dialog.FileName);
            }
        }

        private async void TakePhoto_Click(object sender, RoutedEventArgs e)
        {
            var flashAnim = new DoubleAnimation(0.9, 0.0, TimeSpan.FromMilliseconds(400));
            ShutterFlash.BeginAnimation(OpacityProperty, flashAnim);

            string samplesDir = App.SamplesDirectory;
            if (!Directory.Exists(samplesDir) || Directory.GetFiles(samplesDir, "*.jpg").Length == 0)
            {
                samplesDir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Samples");
            }
            if (!Directory.Exists(samplesDir) || Directory.GetFiles(samplesDir, "*.jpg").Length == 0)
            {
                samplesDir = System.IO.Path.Combine(Directory.GetCurrentDirectory(), "Samples");
            }
            string[] sampleFiles = Directory.Exists(samplesDir) ? Directory.GetFiles(samplesDir, "*.jpg") : Array.Empty<string>();

            string capturedPath = "";
            if (sampleFiles.Length > 0)
            {
                int nextIdx = new Random().Next(sampleFiles.Length);
                capturedPath = sampleFiles[nextIdx];
            }
            else
            {
                capturedPath = _currentImagePath ?? "";
            }

            if (!string.IsNullOrEmpty(capturedPath) && File.Exists(capturedPath))
            {
                LoadImage(capturedPath);
                AddUserMessage("📸 Kamera ile anlık tarla fotoğrafı çekildi!");
                await StartAnalysisAsync();
            }
            else
            {
                UploadButton_Click(sender, e);
            }
        }

        private void SampleCrop_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string crop)
            {
                string path = System.IO.Path.Combine(App.SamplesDirectory, $"{crop}.jpg");
                if (!File.Exists(path))
                {
                    path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Samples", $"{crop}.jpg");
                }
                if (!File.Exists(path))
                {
                    path = System.IO.Path.Combine(Directory.GetCurrentDirectory(), "Samples", $"{crop}.jpg");
                }
                if (File.Exists(path))
                {
                    LoadImage(path);
                    string name = crop.Equals("limon", StringComparison.OrdinalIgnoreCase) ? "🍋 Limon" : "🍊 Portakal";
                    AddUserMessage($"🔍 {name} Bahçesi görseli yüklendi. YOLO v8 analizi başlatılıyor.");
                    _ = StartAnalysisAsync();
                }
            }
        }

        private void DropZone_Click(object sender, MouseButtonEventArgs e)
        {
            UploadButton_Click(sender, e);
        }

        private void DropZone_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effects = DragDropEffects.Copy;
            else
                e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        private void DropZone_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files.Length > 0)
                {
                    LoadImage(files[0]);
                }
            }
        }

        private void LoadImage(string path)
        {
            try
            {
                _currentImagePath = path;
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(path, UriKind.RelativeOrAbsolute);
                bitmap.EndInit();

                PreviewImage.Source = bitmap;
                PreviewImage.Visibility = Visibility.Visible;
                DropPlaceholder.Visibility = Visibility.Collapsed;
                YoloOverlayCanvas.Visibility = Visibility.Collapsed;

                AnalyzeButton.IsEnabled = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Görsel yüklenemedi: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ==================== YOLO AI ANALYSIS ====================
        private async void AnalyzeButton_Click(object sender, RoutedEventArgs e)
        {
            await StartAnalysisAsync();
        }

        private async Task StartAnalysisAsync()
        {
            if (_isAnalyzing || string.IsNullOrEmpty(_currentImagePath)) return;

            _isAnalyzing = true;
            AnalyzeButton.IsEnabled = false;
            AnalyzeBtnText.Text = "Analiz Ediliyor...";
            ShowTyping(true);

            try
            {
                var result = await _ai.AnalyzeImageAsync(_currentImagePath);
                _lastResult = result;

                ShowTyping(false);

                // Render YOLO Bounding Box over Image
                RenderYoloOverlay(result);

                // Populate KPI Dashboard Cards
                PlantTitleText.Text = $"🌿 {result.DetectedPlant} ({result.ScientificName})";
                RipenessText.Text = result.RipenessLabel;
                RipenessScore.Text = result.RipenessScore;
                RipenessScore.Foreground = result.RipenessColor;
                RipenessBadge.Background = new SolidColorBrush(Color.FromArgb(40, result.RipenessColor.Color.R, result.RipenessColor.Color.G, result.RipenessColor.Color.B));
                
                double targetWidth = Math.Clamp((result.RipenessPercentage / 100.0) * 360, 20, 360);
                RipenessProgressBar.Width = targetWidth;
                RipenessProgressBar.Background = result.RipenessColor;

                // Sulama KPI
                WaterDaysKpi.Text = $"{result.WaterDays} Gün Sonra";
                WaterText.Text = result.WaterRecommendation;

                // İlaç / Gübre KPI
                PesticideDaysKpi.Text = $"{result.PesticideDays} Gün Sonra";
                PesticideText.Text = result.PesticideRecommendation;

                // Hasat KPI
                HarvestText.Text = result.HarvestEstimate;

                // Hastalık & Tedavi KPI
                DiseaseTitleText.Text = result.DetectedDisease;
                DiseasePrescriptionText.Text = result.DiseasePrescription;

                // Reveal Result Card
                ResultCard.Visibility = Visibility.Visible;
                var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(450));
                ResultCard.BeginAnimation(OpacityProperty, anim);

                // Bot Chat Dialogue & Female Speech Synthesis
                AddBotMessage(result.ChatSummary, speak: true, speechContent: result.SpeechText);

                // Save to SQLite Database
                _db.SaveAnalysis(result, _currentImagePath, "Saha / Sera Parseli A-1");
                LoadRecentAnalyses();
            }
            catch (Exception ex)
            {
                ShowTyping(false);
                AddBotMessage($"⚠️ Analiz gerçekleştirilirken hata oluştu: {ex.Message}");
            }
            finally
            {
                _isAnalyzing = false;
                AnalyzeButton.IsEnabled = true;
                AnalyzeBtnText.Text = "Analiz Et";
            }
        }

        private void RenderYoloOverlay(AnalysisResult res)
        {
            YoloOverlayCanvas.Visibility = Visibility.Visible;
            double canvasW = DropZone.ActualWidth > 0 ? DropZone.ActualWidth : 500;
            double canvasH = DropZone.ActualHeight > 0 ? DropZone.ActualHeight : 320;

            double boxW = canvasW * 0.48;
            double boxH = canvasH * 0.65;
            double boxLeft = (canvasW - boxW) / 2.0;
            double boxTop = (canvasH - boxH) / 2.0;

            Canvas.SetLeft(YoloBoundingBox, boxLeft);
            Canvas.SetTop(YoloBoundingBox, boxTop);
            YoloBoundingBox.Width = boxW;
            YoloBoundingBox.Height = boxH;

            YoloTagText.Text = $"YOLOv8x: {res.DetectedPlant} ({res.YoloConfidence})";
            YoloMaturityTag.Text = $"Olgunluk: {res.RipenessScore}";

            var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300));
            YoloBoundingBox.BeginAnimation(OpacityProperty, anim);
        }

        // ==================== CHAT & USER INPUT ====================
        private void SetPlaceholder()
        {
            UserInputBox.Text = (string)UserInputBox.Tag;
            UserInputBox.Foreground = Th("TextMuted");
        }

        private void UserInputBox_GotFocus(object sender, RoutedEventArgs e)
        {
            if (UserInputBox.Text == (string)UserInputBox.Tag)
            {
                UserInputBox.Text = "";
                UserInputBox.Foreground = Th("TextPrimary");
            }
        }

        private void UserInputBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(UserInputBox.Text))
                SetPlaceholder();
        }

        private void UserInputBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                e.Handled = true;
                SendMessage();
            }
        }

        private void SendButton_Click(object sender, RoutedEventArgs e)
        {
            SendMessage();
        }

        private void Chip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button chip && chip.Tag is string question)
            {
                UserInputBox.Text = question;
                SendMessage();
            }
        }

        private async void SendMessage()
        {
            string text = UserInputBox.Text.Trim();
            if (string.IsNullOrEmpty(text) || text == (string)UserInputBox.Tag) return;

            AddUserMessage(text);
            UserInputBox.Text = "";
            SetPlaceholder();

            await ProcessUserQuery(text);
        }

        private async Task ProcessUserQuery(string query)
        {
            TypingIndicatorText.Text = "🔍 Google & Web Veritabanı taranıyor, kaynaklar inceleniyor...";
            ShowTyping(true);
            var (replyText, speechText) = await _ai.ChatAsync(query, _currentImagePath);
            ShowTyping(false);

            AddBotMessage(replyText, speak: true, speechContent: speechText);
        }

        private void AddUserMessage(string text)
        {
            var bubble = CreateBubble(text, isUser: true);
            ChatPanel.Children.Add(bubble);
            ScrollToBottom();
        }

        private void AddBotMessage(string text, bool speak = false, string? speechContent = null)
        {
            var bubble = CreateBubble(text, isUser: false);
            ChatPanel.Children.Add(bubble);
            ScrollToBottom();

            if (speak)
            {
                _speech.SpeakAsync(speechContent ?? text);
            }
        }

        private UIElement CreateBubble(string text, bool isUser)
        {
            var wrapper = new Grid { Margin = new Thickness(0, 5, 0, 5) };

            var bubble = new Border
            {
                CornerRadius = isUser
                    ? new CornerRadius(16, 16, 3, 16)
                    : new CornerRadius(16, 16, 16, 3),
                Padding = new Thickness(14, 10, 14, 10),
                MaxWidth = 400,
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left
            };

            if (isUser)
            {
                var grad = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 0)
                };
                grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x00, 0xE6, 0x76), 0));
                grad.GradientStops.Add(new GradientStop(Color.FromRgb(0x00, 0x89, 0x7B), 1));
                bubble.Background = grad;
            }
            else
            {
                bubble.Background = Th("Surface");
                bubble.BorderBrush = Th("Border");
                bubble.BorderThickness = new Thickness(1);
            }

            var stack = new StackPanel();

            var tb = new TextBlock
            {
                Foreground = isUser ? Th("OnAccent") : Th("TextPrimary"),
                FontSize = 12.5,
                FontWeight = isUser ? FontWeights.SemiBold : FontWeights.Normal,
                FontFamily = new FontFamily("Segoe UI"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18
            };

            FormatMarkdownText(tb, text);
            stack.Children.Add(tb);

            if (!isUser)
            {
                var listenBtn = new Button
                {
                    Content = "🔊 MersiNova'yı Dinle",
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = Th("AccentText"),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 6, 0, 0),
                    Cursor = Cursors.Hand
                };
                listenBtn.Click += (s, e) => _speech.SpeakAsync(text);
                stack.Children.Add(listenBtn);
            }

            bubble.Child = stack;
            wrapper.Children.Add(bubble);
            wrapper.Tag = (text, isUser);
            return wrapper;
        }

        private static void FormatMarkdownText(TextBlock tb, string raw)
        {
            var parts = raw.Split(new[] { "**" }, StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++)
            {
                if (i % 2 == 1)
                {
                    tb.Inlines.Add(new System.Windows.Documents.Bold(new System.Windows.Documents.Run(parts[i])));
                }
                else
                {
                    tb.Inlines.Add(new System.Windows.Documents.Run(parts[i]));
                }
            }
        }

        private void ScrollToBottom()
        {
            Dispatcher.InvokeAsync(() => ChatScrollViewer.ScrollToEnd());
        }

        private void ShowTyping(bool show)
        {
            TypingIndicator.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                _typingAnimator.Start();
                ScrollToBottom();
            }
            else
            {
                _typingAnimator.Stop();
            }
        }

        // ==================== SQL HISTORY LIST ====================
        private void LoadRecentAnalyses()
        {
            var all = _db.GetAllAnalyses();
            var items = all.Take(4).Select(r => new
            {
                Label = $"🌿 {r.TarlaAdi} — {r.UrunTuru} ({r.OlgunlukDurumu})",
                Date = r.Tarih
            }).ToList();

            RecentList.ItemsSource = items;
            NoHistoryText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public class TypingAnimator
    {
        private readonly Ellipse[] _dots;
        private System.Windows.Threading.DispatcherTimer? _timer;
        private int _step = 0;

        public TypingAnimator(Ellipse d1, Ellipse d2, Ellipse d3)
        {
            _dots = new[] { d1, d2, d3 };
        }

        public void Start()
        {
            _timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(350)
            };
            _timer.Tick += (s, e) =>
            {
                for (int i = 0; i < 3; i++)
                    _dots[i].Opacity = (i == _step % 3) ? 1.0 : 0.3;
                _step++;
            };
            _timer.Start();
        }

        public void Stop()
        {
            _timer?.Stop();
            _timer = null;
            foreach (var d in _dots) d.Opacity = 1;
        }

        private async void BtnOpenSupportUrl_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn)
            {
                await MainWindow.OpenOfficialSupportUrlAsync(btn.Tag as string, btn);
            }
        }

    }
    


    }