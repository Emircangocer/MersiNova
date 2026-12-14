import json
import os
import re
from datetime import datetime, date
import urllib.request
import urllib.error
from urllib.parse import urlparse
from bs4 import BeautifulSoup
import google.generativeai as genai

JSON_PATH = os.path.join("04_Assets_ve_Scriptler", "destekler_2026.json")
TARIM_DUYURU_URL = "https://www.tarimorman.gov.tr/Duyurular"
DEFAULT_OFFICIAL_URL = "https://www.tarimorman.gov.tr/Konular/Tarimsal-Destekler"
DEFAULT_EDEVLET_URL = "https://www.turkiye.gov.tr/tarim-ve-orman-bakanligi"
DEFAULT_BASE_RATE_2026 = 310.0

KNOWN_BROKEN_URLS = {
    "https://www.turkiye.gov.tr/tarim-ve-orman-bakanligi-ciftci-kayit-sistemi"
}

GEMINI_API_KEY = os.environ.get("GEMINI_API_KEY", "")


def load_existing_supports():
    if not os.path.exists(JSON_PATH):
        return []
    with open(JSON_PATH, "r", encoding="utf-8") as f:
        return json.load(f)


def is_valid_http_url(raw_url: str) -> bool:
    if not raw_url or not isinstance(raw_url, str):
        return False
    trimmed = raw_url.strip()
    if not trimmed or any(ch.isspace() for ch in trimmed):
        return False
    if trimmed.rstrip("/").lower() in KNOWN_BROKEN_URLS:
        return False
    parsed = urlparse(trimmed)
    return parsed.scheme in ("http", "https") and "." in (parsed.netloc or "")


def probe_url_reachable(url: str) -> bool:
    headers = {"User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) MersiNovaBot/2026"}
    for method in ("HEAD", "GET"):
        req = urllib.request.Request(url, headers=headers, method=method)
        try:
            with urllib.request.urlopen(req, timeout=8) as resp:
                return 200 <= resp.status < 400
        except urllib.error.HTTPError as e:
            if e.code in (404, 410):
                return False
            if method == "HEAD" and e.code in (403, 405):
                continue
            return e.code < 500
        except Exception:
            return True
    return True


def sanitize_official_url(raw_url: str, verify_live: bool = False) -> str:
    if not is_valid_http_url(raw_url):
        if isinstance(raw_url, str) and "turkiye.gov.tr" in raw_url.lower():
            return DEFAULT_EDEVLET_URL
        return DEFAULT_OFFICIAL_URL

    cleaned = raw_url.strip()
    if verify_live and not probe_url_reachable(cleaned):
        if "turkiye.gov.tr" in cleaned.lower():
            return DEFAULT_EDEVLET_URL
        return DEFAULT_OFFICIAL_URL
    return cleaned


def normalize_support_item(item: dict, verify_live_url: bool = False) -> dict:
    baz = float(item.get("BazDestekTutari") or DEFAULT_BASE_RATE_2026)
    katsayi = float(item.get("Katsayi") or 1.0)
    birim = float(item.get("BirimDestekTutari") or round(baz * katsayi, 2))
    if birim <= 0:
        birim = round(baz * katsayi, 2)

    uygun_iller = item.get("UygunIller")
    if not isinstance(uygun_iller, list) or not uygun_iller:
        uygun_iller = ["Tümü"]

    uygun_urunler = item.get("UygunUrunler")
    if not isinstance(uygun_urunler, list) or not uygun_urunler:
        uygun_urunler = ["Tümü"]

    katsayi_aciklama = (item.get("KatsayiAciklama") or "").strip()
    if not katsayi_aciklama:
        katsayi_aciklama = f"{katsayi:g}× Destek Katsayısı ({baz:.0f} ₺/Da baz)"

    return {
        "Id": int(item.get("Id") or 0),
        "DestekAdi": str(item.get("DestekAdi") or "").strip(),
        "Kategori": str(item.get("Kategori") or "Bitkisel Üretim Desteği").strip(),
        "Bolge": str(item.get("Bolge") or "Türkiye Geneli").strip(),
        "UygunIller": [str(x).strip() for x in uygun_iller if str(x).strip()],
        "UygunUrunler": [str(x).strip() for x in uygun_urunler if str(x).strip()],
        "Aciklama": str(item.get("Aciklama") or "").strip(),
        "BazDestekTutari": baz,
        "Katsayi": katsayi,
        "KatsayiAciklama": katsayi_aciklama,
        "BirimDestekTutari": birim,
        "BaslangicTarihi": str(item.get("BaslangicTarihi") or "").strip(),
        "BitisTarihi": str(item.get("BitisTarihi") or "").strip(),
        "BasvuruYeri": str(item.get("BasvuruYeri") or "e-Devlet (ÇKS) / İlçe Tarım ve Orman Müdürlüğü").strip(),
        "ResmiLink": sanitize_official_url(item.get("ResmiLink", ""), verify_live=verify_live_url),
        "MinAlanDekar": float(item.get("MinAlanDekar") or 0),
    }


def remove_expired_supports(supports):
    today = date.today()
    active = []
    for item in supports:
        try:
            end_dt = datetime.strptime(item["BitisTarihi"], "%Y-%m-%d").date()
            start_str = item.get("BaslangicTarihi", "")
            if start_str:
                start_dt = datetime.strptime(start_str, "%Y-%m-%d").date()
                if end_dt < start_dt:
                    continue
            if end_dt >= today and item.get("DestekAdi"):
                active.append(normalize_support_item(item, verify_live_url=False))
        except Exception:
            continue
    return active


def fetch_ministry_announcements():
    """Tarım ve Orman Bakanlığı duyurular sayfasından destekleme ile ilgili başlık ve bağlantıları çeker."""
    headers = {"User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) MersiNovaBot/2026"}
    req = urllib.request.Request(TARIM_DUYURU_URL, headers=headers)
    try:
        with urllib.request.urlopen(req, timeout=20) as resp:
            html = resp.read().decode("utf-8", errors="ignore")
    except Exception as e:
        print(f"Bakanlık sayfasına erişilemedi: {e}")
        return []

    soup = BeautifulSoup(html, "html.parser")
    keywords = [
        "destek", "destekleme", "hibe", "temel destek", "planlı üretim",
        "çks", "sertifikalı", "iyi tarım", "organik", "biyolojik", "fındık", "çay", "hububat"
    ]
    found = []

    for a in soup.find_all("a", href=True):
        title = a.get_text(strip=True)
        if len(title) > 15 and any(k in title.lower() for k in keywords):
            href = a["href"]
            if not href.startswith("http"):
                href = "https://www.tarimorman.gov.tr" + (href if href.startswith("/") else "/" + href)
            found.append({"title": title, "url": href})

    unique = {x["title"]: x for x in found}.values()
    return list(unique)[:12]


def extract_new_supports_with_gemini(announcements, existing_titles):
    if not GEMINI_API_KEY or not announcements:
        return []

    genai.configure(api_key=GEMINI_API_KEY)
    model = genai.GenerativeModel("gemini-2.5-flash")

    prompt = f"""
    Bugünün tarihi: {date.today().strftime('%Y-%m-%d')}.
    2026 Bitkisel Üretim Destekleme Modeli baz katsayısı: {DEFAULT_BASE_RATE_2026:.0f} TL/Da.

    Aşağıda Tarım ve Orman Bakanlığı'nın güncel duyuru başlıkları ve bağlantıları yer almaktadır:
    {json.dumps(announcements, ensure_ascii=False)}

    Mevcut kayıtlı destekler: {json.dumps(existing_titles, ensure_ascii=False)}

    Görev:
    1. Yalnızca çiftçilere yönelik tarımsal destekleme / hibe başvurusu içeren, başvuru süresi henüz dolmamış ve mevcut kayıtlı desteklerde OLMAYAN yeni duyuruları seç.
    2. ResmiLink alanı mutlaka doğrulanmış gerçek bir `tarimorman.gov.tr` veya `turkiye.gov.tr` adresi olmalı; emin değilsen `{DEFAULT_OFFICIAL_URL}` yaz.
    3. Her yeni destek için aşağıdaki JSON şemasına birebir uyan bir dizi döndür (başka hiçbir açıklama yazma, sadece saf JSON dizisi döndür; yeni destek yoksa [] döndür):
    [
      {{
        "DestekAdi": "Duyurudaki desteğin net adı",
        "Kategori": "Temel Destek / Planlı Üretim / Üretimi Geliştirme / Bölgesel Destek",
        "Bolge": "Türkiye Geneli veya ilgili bölge adı (örn: Akdeniz & Ege, Karadeniz, İç Anadolu)",
        "UygunIller": ["Tümü"] veya ilgili il adları listesi (örn: ["Mersin", "Adana", "Antalya"]),
        "UygunUrunler": ["Tümü"] veya ilgili ürünler (örn: ["Narenciye", "Limon", "Portakal"]),
        "BaslangicTarihi": "YYYY-MM-DD",
        "BitisTarihi": "YYYY-MM-DD",
        "BazDestekTutari": 310.0,
        "Katsayi": 1.0,
        "KatsayiAciklama": "1,0× Temel Katsayı (310 ₺/Da baz)",
        "BirimDestekTutari": 310.0,
        "BasvuruYeri": "e-Devlet (ÇKS) / İlçe Tarım ve Orman Müdürlüğü",
        "ResmiLink": "{DEFAULT_OFFICIAL_URL}",
        "MinAlanDekar": 0,
        "Aciklama": "Kısa ve net başvuru özeti"
      }}
    ]
    """

    try:
        response = model.generate_content(prompt)
        raw = response.text.strip()
        raw = re.sub(r"^```json\s*|\s*```$", "", raw, flags=re.MULTILINE).strip()
        new_items = json.loads(raw)
        return new_items if isinstance(new_items, list) else []
    except Exception as e:
        print(f"Gemini ayrıştırma hatası: {e}")
        return []


def main():
    existing = load_existing_supports()
    # 1. Süresi biten destekleri otomatik temizle ve mevcut şemayı normalize et
    cleaned = remove_expired_supports(existing)
    removed_count = len(existing) - len(cleaned)
    print(f"Süresi dolduğu için silinen destek sayısı: {removed_count}")

    # 2. Bakanlık duyurularını tara ve yeni destekleri ekle
    announcements = fetch_ministry_announcements()
    existing_titles = [x["DestekAdi"] for x in cleaned]
    new_supports = extract_new_supports_with_gemini(announcements, existing_titles)

    next_id = max([x.get("Id", 0) for x in cleaned], default=0) + 1
    added_count = 0
    today = date.today()

    for raw_item in new_supports:
        if not isinstance(raw_item, dict):
            continue
        title = (raw_item.get("DestekAdi") or "").strip()
        if not title or title in existing_titles:
            continue
        try:
            end_dt = datetime.strptime(raw_item.get("BitisTarihi", ""), "%Y-%m-%d").date()
            if end_dt < today:
                continue
        except Exception:
            continue

        normalized = normalize_support_item(raw_item, verify_live_url=True)
        normalized["Id"] = next_id
        next_id += 1
        cleaned.append(normalized)
        existing_titles.append(title)
        added_count += 1

    print(f"Yeni eklenen destek sayısı: {added_count}")

    # 3. Güncel listeyi dosyaya kaydet
    os.makedirs(os.path.dirname(JSON_PATH), exist_ok=True)
    with open(JSON_PATH, "w", encoding="utf-8") as f:
        json.dump(cleaned, f, ensure_ascii=False, indent=2)


if __name__ == "__main__":
    main()
