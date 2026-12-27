#!/usr/bin/env python3
"""Packs every app in store/apps into store/packages and writes store/catalog.txt.

Run it after changing an app: python3 tools/make-store.py
Raise "version" in the app's app.txt too, or sanCore will not offer the update.
"""
import hashlib
import zipfile
from pathlib import Path

STORE = Path(__file__).resolve().parent.parent / "store"
FIXED_DATE = (2025, 1, 1, 0, 0, 0)  # the same app always gives the same file


def pack(folder: Path, target: Path) -> None:
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as package:
        for file in sorted(folder.iterdir()):
            entry = zipfile.ZipInfo(file.name, FIXED_DATE)
            entry.compress_type = zipfile.ZIP_DEFLATED
            package.writestr(entry, file.read_bytes())


def main() -> None:
    packages = STORE / "packages"
    packages.mkdir(exist_ok=True)
    for old in packages.glob("*.sanapp"):
        old.unlink()

    entries = []
    for folder in sorted((STORE / "apps").iterdir()):
        target = packages / f"{folder.name}.sanapp"
        pack(folder, target)
        digest = hashlib.sha256(target.read_bytes()).hexdigest()
        info = (folder / "app.txt").read_text(encoding="utf-8").strip()
        entries.append(f"{info}\nfile: {target.name}\nsha256: {digest}\n")

    (STORE / "catalog.txt").write_text("---\n".join(entries), encoding="utf-8")
    print(f"{len(entries)} apps")


if __name__ == "__main__":
    main()
