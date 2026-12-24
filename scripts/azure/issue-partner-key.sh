#!/usr/bin/env bash
# Wydaje klucz x-api-key dla brokera innej grupy. Uruchom w Azure Cloud Shell:
#   bash issue-partner-key.sh <nazwa grupy>             nowy klucz albo wymiana istniejącego
#   bash issue-partner-key.sh <nazwa grupy> --revoke    unieważnienie klucza
#   bash issue-partner-key.sh --list                    nazwy brokerów, bez kluczy
# Klucz pokazuje się raz, na końcu. Przekaż go grupie prywatnie i nie wklejaj do repo ani na kanał.
set -euo pipefail

RG="${RG:-rg-carrentals}"
APP="${APP:-app-carrentals-api}"
P="ApiKeys__Clients__"

names() {
  az webapp config appsettings list -g "$RG" -n "$APP" \
    --query "[?starts_with(name, '${P}') && ends_with(name, '__Name')].[name, value]" -o tsv
}

NAME="${1:?Podaj nazwę grupy, np. OtherGroupBroker, albo --list}"
if [ "$NAME" = "--list" ]; then
  names | sed -E "s/^${P}([0-9]+)__Name/\1/"
  exit 0
fi

if ! [[ "$NAME" =~ ^[A-Za-z0-9_-]{2,50}$ ]]; then
  echo "Nazwa: 2-50 znaków, tylko litery bez ogonków, cyfry, - i _."
  exit 1
fi
if [ "$NAME" = "OurBroker" ]; then
  echo "OurBroker to nasz Broker. Jego klucz jest też w app-carrentals-broker, więc tym skryptem go nie zmieniamy."
  exit 1
fi

LIST=$(names)
INDEX=$(awk -F'\t' -v n="$NAME" '$2 == n { print $1 }' <<<"$LIST" | sed -E "s/^${P}([0-9]+)__Name/\1/" | head -n 1)

if [ "${2:-}" = "--revoke" ] && [ -z "$INDEX" ]; then
  echo "Nie ma brokera $NAME. Nic nie zmieniono."
  exit 1
fi

if [ -z "$INDEX" ]; then
  LAST=$(cut -f1 <<<"$LIST" | sed -E "s/^${P}([0-9]+)__Name/\1/" | sort -n | tail -n 1)
  INDEX=$(( ${LAST:--1} + 1 ))
fi

# Unieważnienie to podmiana na losowy klucz, którego nikt nie zna. Wpisu nie usuwamy,
# bo lista w konfiguracji musi mieć numery po kolei, a po nazwie widać stare wynajmy tej grupy.
KEY="cr_$(openssl rand -hex 24)"
az webapp config appsettings set -g "$RG" -n "$APP" -o none --settings \
  "${P}${INDEX}__Name=$NAME" "${P}${INDEX}__Key=$KEY"

if [ "${2:-}" = "--revoke" ]; then
  echo "Klucz grupy $NAME już nie działa."
  exit 0
fi

echo "Gotowe. Zmiana ustawień restartuje API, klucz zadziała po około minucie."
echo "Grupa: $NAME"
echo "Klucz: $KEY"
