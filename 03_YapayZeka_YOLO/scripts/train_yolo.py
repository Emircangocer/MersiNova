"""
MersiNova - YOLO Egitim ve ONNX Export Scripti (RTX 5060 GPU Destekli)
Kullanim:
    python train_yolo.py --task olgunluk
    python train_yolo.py --task hastalik --epochs 100 --model yolo11s.pt
"""
import argparse
import shutil
from pathlib import Path
import torch
import yaml
from ultralytics import YOLO

ROOT = Path(__file__).resolve().parent.parent


def find_and_fix_data_yaml(task_dir: Path) -> Path:
    matches = list(task_dir.rglob("data.yaml"))
    if not matches:
        raise FileNotFoundError(
            f"{task_dir} icinde data.yaml bulunamadi. "
            "Roboflow ZIP dosyasini bu klasore cikardiginizdan emin olun."
        )
    yaml_path = matches[0]
    base = yaml_path.parent
    data = yaml.safe_load(yaml_path.read_text(encoding="utf-8"))

    # Roboflow'un goreli "../train/images" yollarini mutlak/duzgun hale getir
    fixed = dict(data)
    fixed["path"] = str(base.resolve())
    for split in ("train", "val", "test"):
        if split in fixed and fixed[split]:
            clean = str(fixed[split]).replace("../", "").replace("..\\", "").lstrip("./\\")
            if (base / clean).exists():
                fixed[split] = clean

    fixed_yaml = base / "data_fixed.yaml"
    fixed_yaml.write_text(yaml.safe_dump(fixed, sort_keys=False, allow_unicode=True), encoding="utf-8")
    return fixed_yaml


def main():
    parser = argparse.ArgumentParser(description="MersiNova YOLO Egitim & ONNX Export")
    parser.add_argument("--task", choices=["olgunluk", "hastalik", "birlesik"], required=True, help="Egitilecek model turu")
    parser.add_argument("--model", default="yolo11s.pt", help="Baslangic modeli (yolo11n.pt, yolo11s.pt, yolov8s.pt)")
    parser.add_argument("--epochs", type=int, default=80, help="Epoch sayisi")
    parser.add_argument("--imgsz", type=int, default=640, help="Giris goruntu boyutu")
    parser.add_argument("--batch", type=int, default=16, help="Batch boyutu (8GB VRAM icin 16 idealdir)")
    parser.add_argument("--patience", type=int, default=20, help="Erken durdurma sabri")
    args = parser.parse_args()

    device = 0 if torch.cuda.is_available() else "cpu"
    gpu_name = torch.cuda.get_device_name(0) if torch.cuda.is_available() else "CPU"
    print(f"\n[MersiNova YOLO] Cihaz: {gpu_name} (device={device})")

    task_dir = ROOT / "datasets" / args.task
    data_yaml = find_and_fix_data_yaml(task_dir)
    print(f"[MersiNova YOLO] Veri seti: {data_yaml}")

    runs_dir = ROOT / "runs"
    run_name = f"limon_{args.task}"

    model = YOLO(args.model)
    results = model.train(
        data=str(data_yaml),
        epochs=args.epochs,
        imgsz=args.imgsz,
        batch=args.batch,
        patience=args.patience,
        device=device,
        workers=4,
        project=str(runs_dir),
        name=run_name,
        exist_ok=True,
        verbose=True,
    )

    best_pt = Path(results.save_dir) / "weights" / "best.pt"
    if not best_pt.exists():
        raise FileNotFoundError(f"Egitim tamamlandi ancak {best_pt} bulunamadi.")

    print(f"\n[MersiNova YOLO] ONNX'e donusturuluyor: {best_pt}")
    best_model = YOLO(str(best_pt))
    onnx_exported = Path(best_model.export(format="onnx", imgsz=args.imgsz, opset=17, simplify=True))

    models_dir = ROOT / "models"
    models_dir.mkdir(parents=True, exist_ok=True)
    target_onnx = models_dir / f"limon_{args.task}.onnx"
    shutil.copy2(onnx_exported, target_onnx)

    print(f"\n[BASARILI] C# entegrasyonu icin hazir model: {target_onnx}")


if __name__ == "__main__":
    main()
