# MersiNova YOLO Eğitim ve Entegrasyon Klasörü

## Klasör Yapısı
- `datasets/olgunluk/` → Roboflow'dan indirilen **limon olgunluğu** ZIP içeriğini buraya çıkarın.
- `datasets/hastalik/` → Roboflow'dan indirilen **hastalıklar** ZIP içeriğini buraya çıkarın.
- `models/` → Eğitim bitince otomatik oluşturulan `limon_olgunluk.onnx` ve `limon_hastalik.onnx` buraya kaydedilir (MersiNova WPF buradan okur).
- `scripts/` → Veri kontrol ve eğitim scriptleri.
- `runs/` → Eğitim grafikleri (`results.png`, `confusion_matrix.png`) ve `.pt` ağırlıkları.

## Hızlı Kullanım (PowerShell)
1. Sanal ortamı aktifleştirin:
   ```powershell
   .\03_YapayZeka_YOLO\.venv_yolo\Scripts\Activate.ps1
   ```
2. Veri setini kontrol edin:
   ```powershell
   python 03_YapayZeka_YOLO\scripts\check_dataset.py --task olgunluk
   python 03_YapayZeka_YOLO\scripts\check_dataset.py --task hastalik
   ```
3. Modelleri eğitin (eğitim bitince `.onnx` otomatik olarak `models/` içine kopyalanır):
   ```powershell
   python 03_YapayZeka_YOLO\scripts\train_yolo.py --task olgunluk
   python 03_YapayZeka_YOLO\scripts\train_yolo.py --task hastalik
   ```
