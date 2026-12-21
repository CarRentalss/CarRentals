#!/usr/bin/env bash
# Włącza API prowadzącego (MiNI.RentApp) w Brokerze na Azure. Uruchom w Azure Cloud Shell:
#   bash enable-lecturer.sh <adres API> <adres serwera tokenów> <scope>
#   bash enable-lecturer.sh --disable
# Adresy i scope są w mailu od prowadzącego i w jego Swaggerze (sekcja Authorize).
# Skrypt pyta o Name i Secret (Secret bez podglądu), sprawdza logowanie i dopiero wtedy zapisuje App Settings.
# Name i Secret nie trafiają do repo ani do historii poleceń.
set -euo pipefail

RG="${RG:-rg-carrentals}"
APP="${APP:-app-carrentals-broker}"
P="Providers__Lecturer__"

if [ "${1:-}" = "--disable" ]; then
  az webapp config appsettings set -g "$RG" -n "$APP" -o none --settings "${P}Enabled=false"
  echo "API prowadzącego wyłączone."
  exit 0
fi

API="${1:?Podaj adres API, np. https://adres-api}"
TOKEN_URL="${2:?Podaj adres serwera tokenów (connect/token)}"
SCOPE="${3:?Podaj scope}"

read -rp "Name: " TEAM_NAME
read -rsp "Secret: " TEAM_SECRET
echo

TOKEN=$(curl -sS "$TOKEN_URL" \
  --data-urlencode grant_type=client_credentials \
  --data-urlencode "client_id=$TEAM_NAME" \
  --data-urlencode "client_secret=$TEAM_SECRET" \
  --data-urlencode "scope=$SCOPE" | jq -r '.access_token // empty')
if [ -z "$TOKEN" ]; then
  echo "Serwer tokenów nie przyjął Name i Secret. Nic nie zmieniono."
  exit 1
fi

CARS=$(curl -fsS "${API%/}/vehicles" -H "Authorization: Bearer $TOKEN" | jq -r '.vehicles | length')
echo "Logowanie działa, API ma $CARS aut."

az webapp config appsettings set -g "$RG" -n "$APP" -o none --settings \
  "${P}Type=Lecturer" "${P}Code=lecturer" "${P}Enabled=true" \
  "${P}DisplayName=Wypożyczalnia prowadzącego" "${P}BaseUrl=$API" \
  "${P}Auth__Type=OAuth2" "${P}Auth__TokenUrl=$TOKEN_URL" "${P}Auth__Scope=$SCOPE" \
  "${P}Auth__ClientId=$TEAM_NAME" "${P}Auth__ClientSecret=$TEAM_SECRET"
az webapp restart -g "$RG" -n "$APP" -o none
echo "Gotowe. Broker pyta teraz także API prowadzącego."
