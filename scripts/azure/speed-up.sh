#!/usr/bin/env bash
# Przyspiesza stronę po stronie Azure. Uruchom w Azure Cloud Shell: bash speed-up.sh
# 1. Always On dla Brokera i Car Rental API: aplikacje nie zasypiają, więc pierwsze wejście nie czeka na start.
# 2. HTTP/2: przeglądarka pobiera wiele plików naraz jednym połączeniem.
# 3. Zdjęcia aut: z 1280 px do 960 px (na stronie mają najwyżej 640 px) i cache w przeglądarce na 30 dni.
# Można puścić drugi raz: zdjęcia, które są już małe, zostają bez zmian. Oryginały zostają w katalogu z KOPIA.
set -euo pipefail

RG="${RG:-rg-carrentals}"
STORAGE="${STORAGE:-stcarrentalsjkm}"
KOPIA="${KOPIA:-$HOME/zdjecia-oryginaly}"
CACHE="public, max-age=2592000"

for APP in app-carrentals-broker app-carrentals-api; do
  az webapp config set -g "$RG" -n "$APP" --always-on true --http20-enabled true -o none
  echo "$APP: Always On i HTTP/2 włączone."
done

export AZURE_STORAGE_CONNECTION_STRING
AZURE_STORAGE_CONNECTION_STRING=$(az storage account show-connection-string -g "$RG" -n "$STORAGE" --query connectionString -o tsv)

python3 -c 'import PIL' 2>/dev/null || python3 -m pip install --user --quiet pillow

WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
mkdir -p "$KOPIA" "$WORK/in" "$WORK/out"
az storage blob download-batch -d "$WORK/in" -s cars --pattern '*.jpg' -o none
# -n: kopii z pierwszego uruchomienia nie nadpisujemy
cp -n "$WORK"/in/*.jpg "$KOPIA"/ || true

python3 - "$WORK/in" "$WORK/out" <<'PY'
import pathlib, sys
from PIL import Image, ImageOps

source, target = map(pathlib.Path, sys.argv[1:])
for path in sorted(source.glob("*.jpg")):
    with Image.open(path) as opened:
        if opened.width <= 960:
            (target / path.name).write_bytes(path.read_bytes())
            print(f"{path.name}: już małe")
            continue
        image = ImageOps.exif_transpose(opened).convert("RGB")
        image.thumbnail((960, 960), Image.Resampling.LANCZOS)
        image.save(target / path.name, quality=80, optimize=True, progressive=True, icc_profile=opened.info.get("icc_profile"))
    print(f"{path.name}: {path.stat().st_size // 1024} KB -> {(target / path.name).stat().st_size // 1024} KB")
PY

az storage blob upload-batch -d cars -s "$WORK/out" --pattern '*.jpg' --content-type image/jpeg \
  --content-cache-control "$CACHE" --overwrite -o none
echo "Zdjęcia wgrane. Oryginały: $KOPIA"
