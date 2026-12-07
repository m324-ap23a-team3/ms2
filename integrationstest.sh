#!/usr/bin/env bash
# Integrationstests MS2 -> MS1 (ms2#14) mit einem Befehl:
#   ./integrationstest.sh
# Startet MS1 mit DB und die DB von MS2 (docker-compose.integration.yml), fuehrt die Tests aus
# und raeumt danach auf. Weitere Argumente gehen an "dotnet test", z. B. --filter Name~Unbekannt.
# Umgebung danach stehen lassen: INTEGRATION_BEHALTEN=1 ./integrationstest.sh
set -uo pipefail
cd "$(dirname "$0")"

export MS1_PFAD="${MS1_PFAD:-../ms1}"
if [ ! -f "$MS1_PFAD/Dockerfile" ]; then
  echo "ms1 nicht gefunden unter '$MS1_PFAD'. ms1 neben ms2 klonen oder MS1_PFAD setzen." >&2
  exit 2
fi

compose=(docker compose -f docker-compose.integration.yml -p ms2-integration)

aufraeumen() {
  if [ "${INTEGRATION_BEHALTEN:-0}" = "1" ]; then
    echo "Umgebung bleibt stehen. Stoppen: ${compose[*]} down -v"
  else
    "${compose[@]}" down -v --remove-orphans >/dev/null 2>&1
  fi
}
trap aufraeumen EXIT

echo "Starte MS1, DB von MS1 und DB von MS2 ..."
"${compose[@]}" up -d --build --wait || { "${compose[@]}" logs --tail 50; exit 1; }

dotnet test tests/Ms2.Api.IntegrationTests "$@"
