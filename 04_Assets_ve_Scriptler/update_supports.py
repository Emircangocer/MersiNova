import json
import os
import re
from datetime import datetime, date
import urllib.request
import xml.etree.ElementTree as ET
from bs4 import BeautifulSoup
import google.generativeai as genai

JSON_PATH = os.path.join("04_Assets_ve_Scriptler", "destekler_2026.json")
TARIM_DUYURU_URL = "https://www.tarimorman.gov.tr/Duyurular"
GEMINI_API_KEY = os.environ.get("GEMINI_API_KEY", "")


def load_existing_supports():
    if not os.path.exists(JSON_PATH):
        return []
    with open(JSON_PATH, "r", encoding="utf-8") as f:
        return json.load(f)


def remove_expired_supports(supports):
    today = date.today()
    active = []
    for item in supports:
        try:
            end_dt = datetime.strptime(item["BitisTarihi"], "%Y-%m-%d").date()
            if end_dt >= today:
                active.append(item)
        except Exception:
            continue
    return active


def fetch_ministry_announcements():
    """Tarım ve Orman Bakanlığı duyurular sayfasından destekleme ile ilgili başlık ve bağlantıları çeker."""
    headers = {"User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) MersiNovaBot/1.0"}
    req = urllib.request.Request(TARIM_DUYURU_URL, headers=headers)
    try:
        with urllib.request.urlopen(req, timeout=20) as resp:
            html = resp.read().decode("utf-8", errors="ignore")
    except Exception as e:
        print(f"Bakanlık sayfasına erişilemedi: {e}")
        return []

    soup = BeautifulSoup(html, "html.parser")
    keywords = ["destek", "destekleme", "hibe", "mazot", "gübre", "çks", "sertifikalı", "iyi tarım", "biyolojik"]
    found = []

    for a in soup.find_all("a", href=True):
        title = a.get_text(strip=True)
        if len(title) > 15 and any(k in title.lower() for k in keywords):
            href = a["href"]
            if not href.startswith("http"):
                href = "https://www.tarimorman.gov.tr" + (href if href.startswith("/") else "/" + href)
            found.append({"title": title, "url": href})

    # Tekrar edenleri temizle
    unique = {x["title"]: x for x in found}.values()
    return list(unique)[:10]


def extract_new_supports_with_gemini(announcements, existing_titles):
    if not GEMINI_API_KEY or not announcements:
        return []

    genai.configure(api_key=GEMINI_API_KEY)
    model = genai.GenerativeModel("gemini-2.5-flash")

    prompt = f"""
    Bugünün tarihi: {date.today().strftime('%Y-%m-%d')}.
    Aşağıda Tarım ve Orman Bakanlığı'nın güncel duyuru başlıkları yer almaktadır:
    {json.dumps(announcements, ensure_ascii=False)}

    Mevcut kayıtlı destekler: {json.dumps(existing_titles, ensure_ascii=False)}

    Görev:
    1. Yalnızca çiftçilere yönelik tarımsal destekleme / hibe başvurusu içeren ve mevcut kayıtlı desteklerde OLMAYAN yeni duyuruları seç.
    2. Her yeni destek için aşağıdaki JSON şemasına birebir uyan bir liste döndür (başka hiçbir açıklama yazma, sadece saf JSON dizisi döndür; yeni destek yoksa [] döndür):
    [
      {{
        "DestekAdi": "Duyurudaki desteğin net adı",
        "Kategori": "Narenciye / Açık Tarla / Tüm Ürünler",
        "BaslangicTarihi": "YYYY-MM-DD",
        "BitisTarihi": "YYYY-MM-DD",
        "BirimDestekTutari": 0.0,
        "BasvuruYeri": "e-Devlet / İlçe Tarım ve Orman Müdürlüğü",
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
    # 1. Süresi biten destekleri otomatik temizle
    cleaned = remove_expired_supports(existing)
    removed_count = len(existing) - len(cleaned)
    print(f"Süresi dolduğu için silinen destek sayısı: {removed_count}")

    # 2. Bakanlık duyurularını tara ve yeni destekleri ekle
    announcements = fetch_ministry_announcements()
    existing_titles = [x["DestekAdi"] for x in cleaned]
    new_supports = extract_new_supports_with_gemini(announcements, existing_titles)

    next_id = max([x.get("Id", 0) for x in cleaned], default=0) + 1
    added_count = 0
    for item in new_supports:
        if item.get("DestekAdi") and item["DestekAdi"] not in existing_titles:
            item["Id"] = next_id
            next_id += 1
            cleaned.append(item)
            added_count += 1

    print(f"Yeni eklenen destek sayısı: {added_count}")

    # 3. Güncel listeyi dosyaya kaydet
    os.makedirs(os.path.dirname(JSON_PATH), exist_ok=True)
    with open(JSON_PATH, "w", encoding="utf-8") as f:
        json.dump(cleaned, f, ensure_ascii=False, indent=2)


if __name__ == "__main__":
    main()