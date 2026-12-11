"""
MersiNova - Roboflow Veri Seti Kontrol Araci
Kullanim:
    python check_dataset.py --task olgunluk
    python check_dataset.py --task hastalik
"""
import argparse
from collections import Counter
from pathlib import Path
import yaml

ROOT = Path(__file__).resolve().parent.parent


def find_data_yaml(task_dir: Path) -> Path | None:
    direct = task_dir / "data.yaml"
    if direct.exists():
        return direct
    matches = list(task_dir.rglob("data.yaml"))
    return matches[0] if matches else None


def count_split(base_dir: Path, split_rel: str):
    if not split_rel:
        return 0, 0, Counter(), 0
    # Roboflow bazen "../train/images" yazar; hem goreli hem duz kontrol et
    candidates = [
        (base_dir / split_rel).resolve(),
        (base_dir / split_rel.lstrip("./\\")).resolve(),
        (base_dir / split_rel.replace("../", "").replace("..\\", "")).resolve(),
    ]
    img_dir = next((p for p in candidates if p.exists()), None)
    if img_dir is None:
        return 0, 0, Counter(), 0

    exts = {".jpg", ".jpeg", ".png", ".bmp", ".webp"}
    images = [p for p in img_dir.iterdir() if p.suffix.lower() in exts]
    lbl_dir = img_dir.parent / "labels"

    class_counts = Counter()
    empty_labels = 0
    labeled = 0
    for img in images:
        lbl = lbl_dir / f"{img.stem}.txt"
        if lbl.exists():
            lines = [ln.strip() for ln in lbl.read_text(encoding="utf-8").splitlines() if ln.strip()]
            if not lines:
                empty_labels += 1
            else:
                labeled += 1
                for ln in lines:
                    cls_id = int(ln.split()[0])
                    class_counts[cls_id] += 1
        else:
            empty_labels += 1

    return len(images), labeled, class_counts, empty_labels


def main():
    parser = argparse.ArgumentParser(description="MersiNova YOLO veri seti kontrolu")
    parser.add_argument("--task", choices=["olgunluk", "hastalik", "birlesik"], required=True)
    args = parser.parse_args()

    task_dir = ROOT / "datasets" / args.task
    yaml_path = find_data_yaml(task_dir)
    if not yaml_path:
        print(f"[HATA] {task_dir} icinde data.yaml bulunamadi.")
        print("Roboflow'dan YOLOv8/YOLO11 formatinda indirdiginiz ZIP icerigini bu klasore cikarin.")
        return

    data = yaml.safe_load(yaml_path.read_text(encoding="utf-8"))
    names = data.get("names", {})
    if isinstance(names, list):
        names = {i: n for i, n in enumerate(names)}

    print(f"\n=== MersiNova Veri Seti Raporu ({args.task.upper()}) ===")
    print(f"data.yaml : {yaml_path}")
    print(f"Siniflar  : {len(names)} -> {names}\n")

    total_counts = Counter()
    for split in ["train", "val", "test"]:
        rel = data.get(split)
        if not rel:
            continue
        n_img, n_lbl, c_counts, n_empty = count_split(yaml_path.parent, str(rel))
        total_counts.update(c_counts)
        print(f"[{split.upper():5}] Fotograf: {n_img:4} | Etiketli: {n_lbl:4} | Arka plan/Bos: {n_empty:3}")

    print("\n--- Sinif Bazli Etiket (Kutu) Dagilimi ---")
    for cls_id, name in names.items():
        cnt = total_counts.get(int(cls_id), 0)
        flag = "  <-- UYARI: Az ornek (<100)" if cnt < 100 else ""
        print(f"  [{cls_id}] {name:25}: {cnt:5} kutu{flag}")
    print()


if __name__ == "__main__":
    main()
