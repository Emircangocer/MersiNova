#!/usr/bin/env python3
"""
MersiNova tema dönüştürücü.

Kullanım (proje klasöründe):
    python migrate_theme.py MainWindow.xaml MainWindow.xaml.cs App.xaml

- Her dosyanın yanına .bak yedeği alır.
- XAML: Background/Foreground/BorderBrush/Fill... içindeki "#RRGGBB" değerlerini
        {DynamicResource Anahtar} yapar.
- C#   : new SolidColorBrush(Color.FromRgb(0x..,0x..,0x..)) -> Th("Anahtar")
- Haritada olmayan renkleri sonda listeler (elle karar verirsin).
"""
import re
import shutil
import sys
from pathlib import Path

# ---------------------------------------------------------------- renk grupları
GROUPS = {
    'AppBg':         '081220 0A1628 091424 0B1A30 0A1226',
    'Surface':       '0C1B33 0E1E36 0F2140 0C1E36',
    'SurfaceAlt':    '102544 132742 142C4E 152B52 0E233E 13263E 0D223C 0E2442 122542 0C253C 132D4A',
    'SurfaceSunken': '0A182C',
    'SurfaceHi':     '16325C 17345E 173B6B 132F52 11294D 102E4E 172F4D',
    'InputBg':       '07101C',
    'Border':        '183359 152B49 162D4A 1E3A5F 18365D 16385A 243E5E',
    'BorderStrong':  '1C3D68 1E3E6B 1A3B66 1C3F70 1B3F6C 1C4578 20518E 2D4D3A',
    'TextPrimary':   'ECEFF4',
    'TextSecondary': '7E93AA 8FA3BF 88A0B8 8899AA 94A3B8',
    'TextMuted':     '5A718C 6B829E 607590',
    'TextSoft':      'B2C7DF',
    'OnAccent':      '04121E 0A182F',
    'Accent':        '00E676 69F0AE 4ADE80 81C784',
    'AccentSoft':    '16382B 103622 1A382A 0A2222 0A2A22',
    'Gold':          'FFD600 FFD54F',
    'GoldSoft':      '2E2408 3D3B10',
    'Orange':        'FF9800 FF9100 F39C12 E67E22 FFAB00',
    'OrangeSoft':    '381E08 3B2E15 3D2910 3A1C24',
    'Blue':          '38BDF8 3498DB 64B5F6 80D8FF 81D4FA 00B0FF 42A5F5 0284C7 B3E5FC',
    'BlueSoft':      '0C3654 13335A',
    'Danger':        'FF5252 E74C3C EF5350',
    'DangerText':    'FF8A80',
    'DangerSoft':    '260C14 2A101C 2A0E16 160810 140810 4A1218 3D141C 221020 160E18',
}
# Yazı (Foreground) olarak kullanılınca koyu yeşil/koyu altın vb. okunaklı varyant
TEXT_VARIANT = {'Accent': 'AccentText', 'Gold': 'GoldText', 'Blue': 'BlueText', 'Danger': 'DangerText'}

HEX2GROUP = {}
for g, hexes in GROUPS.items():
    for h in hexes.split():
        HEX2GROUP[h.upper()] = g

PALETTE_KEYS = (
    list(GROUPS) + list(TEXT_VARIANT.values()) +
    ['BgCard', 'BgCardAlt', 'BorderMain', 'BorderChip', 'AccentGreen', 'AccentGold']
)

# --------------------------------------------------------------- atlanacak bölgeler
# (başlangıç işareti, bitiş işareti): bu aralıktaki satırlar OLDUĞU GİBİ kalır
# (uydu görüntüsü üstündeki yazılar, uyarı bildirimi, YOLO kutusu hep koyu/parlak kalmalı)
SKIP_ZONES = [
    ('GOOGLE EARTH CANLI UYDU', 'RIGHT: 1 HAFTALIK'),
    ('FLOATING TOAST NOTIFICATION POPUP', 'END MAIN CONTENT AREA'),
    ('YOLO Detection Overlay', 'Shutter Flash'),
]

PROPS = r'(?:Background|Foreground|BorderBrush|Fill|Stroke)'
ATTR_RE = re.compile(
    r'\b(Background|Foreground|BorderBrush|Fill|Stroke|RowBackground|AlternatingRowBackground|'
    r'HorizontalGridLinesBrush|VerticalGridLinesBrush|Value)="#([0-9A-Fa-f]{6})"'
)
GRAD_RE = re.compile(r'(<GradientStop Color=)"#(00E676|00B0FF|00897B|FFD600|0C1B33)"')
GRAD_MAP = {'00E676': 'GradA', '00B0FF': 'GradB', '00897B': 'GradC', 'FFD600': 'GradGold', '0C1B33': 'SurfaceColor'}
WINRES_RE = re.compile(
    r'^[ \t]*<SolidColorBrush x:Key="(?:BgCard|BgCardAlt|BorderMain|BorderChip|TextPrimary|TextSecondary|'
    r'AccentGreen|AccentGold)" Color="#[0-9A-Fa-f]{6}"\s*/>[ \t]*\r?\n', re.M)
STATIC_RE = re.compile(r'\{StaticResource (' + '|'.join(PALETTE_KEYS) + r')\}')

unmapped = {}


def key_for(hex_, is_text):
    g = HEX2GROUP.get(hex_.upper())
    if g is None:
        return None
    return TEXT_VARIANT.get(g, g) if is_text else g


# =============================================================== XAML
def convert_xaml(text, fname):
    lines = text.splitlines(keepends=True)
    out = []
    zone_end = None
    zone_start_no = 0
    for no, line in enumerate(lines, 1):
        if zone_end is None:
            for start, end in SKIP_ZONES:
                if start in line:
                    zone_end, zone_start_no = end, no
                    break
            if zone_end is not None:
                out.append(line)
                continue
        else:
            out.append(line)
            if zone_end in line and no != zone_start_no:
                zone_end = None
            continue

        def repl(m):
            attr, hex_ = m.group(1), m.group(2)
            if attr == 'Value':
                prev = re.findall(r'Property="(\w+)"', line[:m.start()])
                if not prev or prev[-1] not in ('Background', 'Foreground', 'BorderBrush', 'Fill', 'Stroke'):
                    return m.group(0)
                is_text = prev[-1] == 'Foreground'
            else:
                is_text = attr == 'Foreground'
            k = key_for(hex_, is_text)
            if k is None:
                unmapped.setdefault(f'#{hex_.upper()}', []).append(f'{fname}:{no}')
                return m.group(0)
            return f'{attr}="{{DynamicResource {k}}}"'

        line = ATTR_RE.sub(repl, line)
        line = GRAD_RE.sub(lambda m: f'{m.group(1)}"{{DynamicResource {GRAD_MAP[m.group(2)]}}}"', line)
        line = STATIC_RE.sub(lambda m: '{DynamicResource ' + m.group(1) + '}', line)
        line = line.replace('Text="➤" Foreground="White"', 'Text="➤" Foreground="{DynamicResource OnAccent}"')
        # açık temada ağır görünmesin diye gölgeleri hafiflet
        line = line.replace('Opacity="0.45" ShadowDepth="3"', 'Opacity="0.14" ShadowDepth="3"')
        line = line.replace('BlurRadius="12" ShadowDepth="4" Opacity="0.5"', 'BlurRadius="12" ShadowDepth="4" Opacity="0.22"')
        out.append(line)
    res = ''.join(out)
    res = WINRES_RE.sub('', res)
    return res


# =============================================================== C#
HEXB = r'0x([0-9A-Fa-f]{2})\s*,\s*0x([0-9A-Fa-f]{2})\s*,\s*0x([0-9A-Fa-f]{2})'
DIRECT_RE = re.compile(r'new SolidColorBrush\(\s*Color\.FromRgb\(\s*' + HEXB + r'\s*\)\s*\)')
TERN_RE = re.compile(
    r'new SolidColorBrush\(\s*(\w+)\s*\?\s*Color\.FromRgb\(\s*' + HEXB + r'\s*\)\s*:\s*Color\.FromRgb\(\s*' + HEXB + r'\s*\)\s*\)')
ASSIGN_RE = re.compile(r'(Foreground|Background|BorderBrush|Fill|Stroke)\s*=')


def is_text_ctx(text, pos):
    window = text[max(0, pos - 220):pos]
    found = ASSIGN_RE.findall(window)
    return bool(found) and found[-1] == 'Foreground'


def line_of(text, pos):
    return text.count('\n', 0, pos) + 1


NEW_APPLY = '''private void ApplyTheme(bool isDark)
        {
            ThemeManager.Apply(isDark);
            UpdateThemeToggleText(isDark);
        }

        private void UpdateThemeToggleText(bool isDark)
        {
            ThemeToggleButton.ApplyTemplate();
            if (ThemeToggleButton.Template?.FindName("ThemeToggleText", ThemeToggleButton) is TextBlock toggleText)
            {
                toggleText.Text = isDark ? "☀ Açık Mod" : "☾ Koyu Mod";
            }
        }'''


def replace_method(text, signature, new_body):
    i = text.find(signature)
    if i < 0:
        return text, False
    j = text.find('{', i)
    depth = 0
    k = j
    while k < len(text):
        if text[k] == '{':
            depth += 1
        elif text[k] == '}':
            depth -= 1
            if depth == 0:
                break
        k += 1
    return text[:i] + new_body + text[k + 1:], True


def convert_cs(text, fname):
    orig = text

    def direct(m):
        hex_ = (m.group(1) + m.group(2) + m.group(3)).upper()
        k = key_for(hex_, is_text_ctx(orig, m.start()))
        if k is None:
            unmapped.setdefault(f'#{hex_}', []).append(f'{fname}:{line_of(orig, m.start())}')
            return m.group(0)
        return f'Th("{k}")'

    def tern(m):
        cond = m.group(1)
        h1 = (m.group(2) + m.group(3) + m.group(4)).upper()
        h2 = (m.group(5) + m.group(6) + m.group(7)).upper()
        txt = is_text_ctx(orig, m.start())
        k1, k2 = key_for(h1, txt), key_for(h2, txt)
        if k1 is None or k2 is None:
            for h, k in ((h1, k1), (h2, k2)):
                if k is None:
                    unmapped.setdefault(f'#{h}', []).append(f'{fname}:{line_of(orig, m.start())}')
            return m.group(0)
        return f'({cond} ? Th("{k1}") : Th("{k2}"))'

    text = TERN_RE.sub(tern, text)
    # TERN sonrası konumlar kaydığı için DIRECT'i yeni metin üzerinde yeniden hesapla
    orig = text
    text = DIRECT_RE.sub(direct, text)

    # Th() yardımcı metodu
    if 'private static SolidColorBrush Th(' not in text:
        text = re.sub(
            r'(public partial class MainWindow\s*:\s*Window\s*\{)',
            r'\1\n        private static SolidColorBrush Th(string key) => ThemeManager.Brush(key);\n',
            text, count=1)

    # ApplyTheme metodunu değiştir
    if 'ThemeManager.Apply(isDark)' not in text:
        text, ok = replace_method(text, 'private void ApplyTheme(bool isDark)', NEW_APPLY)
        if not ok:
            print(f'  ! {fname}: ApplyTheme metodu bulunamadı, tema_manager çağrısını elle ekleyin.')

    # yapıcıda temayı InitializeComponent'ten ÖNCE kur
    if 'ThemeManager.Init()' not in text:
        text = text.replace('InitializeComponent();', 'ThemeManager.Init();\n            InitializeComponent();', 1)
    text = re.sub(r'^[ \t]*ApplyTheme\(true\);[ \t]*\r?$',
                  '            _isDarkTheme = ThemeManager.IsDark;\n            UpdateThemeToggleText(_isDarkTheme);',
                  text, flags=re.M)

    left = [line_of(text, m.start()) for m in re.finditer(r'Color\.FromRgb\(', text)]
    return text, left


# =============================================================== main
def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return
    for arg in sys.argv[1:]:
        p = Path(arg)
        if not p.exists():
            print(f'! Bulunamadı: {arg}')
            continue
        text = p.read_text(encoding='utf-8-sig')
        shutil.copy(p, str(p) + '.bak')
        if p.suffix.lower() == '.xaml':
            new = convert_xaml(text, p.name)
            p.write_text(new, encoding='utf-8')
            print(f'✓ {p.name} dönüştürüldü')
        elif p.suffix.lower() == '.cs':
            new, left = convert_cs(text, p.name)
            p.write_text(new, encoding='utf-8')
            print(f'✓ {p.name} dönüştürüldü')
            if left:
                print(f'  Kalan Color.FromRgb satırları (gradyan vb., bilerek bırakıldı): {left}')
        else:
            print(f'! Desteklenmeyen uzantı: {arg}')

    if unmapped:
        print('\nHaritada OLMAYAN renkler (elle anahtar seçin):')
        for h, where in sorted(unmapped.items()):
            print(f'  {h}  ->  {", ".join(where[:6])}{" ..." if len(where) > 6 else ""}')
    else:
        print('\nTüm renkler eşleşti.')


if __name__ == '__main__':
    main()
