using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace MersiNova
{
    public static class ThemeManager
    {
        private static readonly string SettingPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MersiNova", "theme.txt");

        // Kodla üretilen elemanlar (sohbet balonları, hava kartları...) için AYRI fırçalar.
        private static readonly Dictionary<string, SolidColorBrush> CodeBrushes = new();

        public static bool IsDark { get; private set; } = true;
        public static event Action<bool>? ThemeChanged;

        // Anahtar -> (Koyu, Açık)
        private static readonly Dictionary<string, (string Dark, string Light)> Palette = new()
        {
            ["AppBg"] = ("#081220", "#F3F8F0"),
            ["Surface"] = ("#0C1B33", "#FFFFFF"),
            ["SurfaceAlt"] = ("#102544", "#EEF6EA"),
            ["SurfaceSunken"] = ("#0A182C", "#E8F1E3"),
            ["SurfaceHi"] = ("#16325C", "#DCEFD5"),
            ["InputBg"] = ("#07101C", "#FFFFFF"),
            ["Border"] = ("#183359", "#DDE8D8"),
            ["BorderStrong"] = ("#1C3D68", "#C3D9BA"),
            ["TextPrimary"] = ("#ECEFF4", "#1F3A2B"),
            ["TextSecondary"] = ("#7E93AA", "#5E7566"),
            ["TextMuted"] = ("#5A718C", "#8CA194"),
            ["TextSoft"] = ("#B2C7DF", "#3D5748"),
            ["OnAccent"] = ("#04121E", "#0E2A16"),
            ["Accent"] = ("#00E676", "#5CC26B"),
            ["AccentText"] = ("#00E676", "#2E7D32"),
            ["AccentSoft"] = ("#16382B", "#DDF3D8"),
            ["Gold"] = ("#FFD600", "#F2B705"),
            ["GoldText"] = ("#FFD600", "#8F6400"),
            ["GoldSoft"] = ("#2E2408", "#FFF3C4"),
            ["Orange"] = ("#FF9800", "#C96F00"),
            ["OrangeSoft"] = ("#381E08", "#FFE8CC"),
            ["Blue"] = ("#38BDF8", "#2B9BD6"),
            ["BlueText"] = ("#38BDF8", "#0B6FA8"),
            ["BlueSoft"] = ("#0C3654", "#DCEEFA"),
            ["Danger"] = ("#FF5252", "#E04A4A"),
            ["DangerText"] = ("#FF8A80", "#C62828"),
            ["DangerSoft"] = ("#260C14", "#FDE7E7"),
            ["BgCard"] = ("#0F2140", "#FFFFFF"),
            ["BgCardAlt"] = ("#152B52", "#EEF6EA"),
            ["BorderMain"] = ("#1E3A5F", "#DDE8D8"),
            ["BorderChip"] = ("#1C3D68", "#C3D9BA"),
            ["AccentGreen"] = ("#00E676", "#3E9B4F"),
            ["AccentGold"] = ("#FFD600", "#C98F00"),
        };

        private static readonly Dictionary<string, (string Dark, string Light)> ColorPalette = new()
        {
            ["GradA"] = ("#00E676", "#8FD98F"),
            ["GradB"] = ("#00B0FF", "#6CC7E8"),
            ["GradC"] = ("#00897B", "#4DB6A0"),
            ["GradGold"] = ("#FFD600", "#F6C945"),
            ["SurfaceColor"] = ("#0C1B33", "#FFFFFF"),
        };

        public static void Init() => Apply(LoadSaved(), save: false);

        public static bool LoadSaved()
        {
            try { return !File.Exists(SettingPath) || File.ReadAllText(SettingPath).Trim() != "light"; }
            catch { return true; }
        }

        public static void Apply(bool dark, bool save = true)
        {
            IsDark = dark;
            var res = Application.Current.Resources;

            foreach (var kv in Palette)
            {
                var color = Parse(dark ? kv.Value.Dark : kv.Value.Light);
                if (res[kv.Key] is SolidColorBrush b && !b.IsFrozen) b.Color = color;
                else res[kv.Key] = new SolidColorBrush(color);

                if (CodeBrushes.TryGetValue(kv.Key, out var cb)) cb.Color = color;
            }

            foreach (var kv in ColorPalette)
                res[kv.Key] = Parse(dark ? kv.Value.Dark : kv.Value.Light);

            if (save) Save();
            ThemeChanged?.Invoke(dark);
        }

        public static SolidColorBrush Brush(string key)
        {
            if (CodeBrushes.TryGetValue(key, out var existing)) return existing;

            if (!Palette.TryGetValue(key, out var pair))
                throw new KeyNotFoundException($"Tema anahtarı bulunamadı: {key}");

            var created = new SolidColorBrush(Parse(IsDark ? pair.Dark : pair.Light));
            CodeBrushes[key] = created;
            return created;
        }
        public static SolidColorBrush Fresh(string key)
        {
            if (!Palette.TryGetValue(key, out var pair))
                throw new KeyNotFoundException($"Tema anahtarı bulunamadı: {key}");
            return new SolidColorBrush(Parse(IsDark ? pair.Dark : pair.Light));
        }
        private static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingPath)!);
                File.WriteAllText(SettingPath, IsDark ? "dark" : "light");
            }
            catch { }
        }
    }
}