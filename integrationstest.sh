#!/usr/bin/env bash
# Integrations- und Systemtests MS2 -> MS1 mit einem Befehl (ms2#14, ms2#9, team#46):
#   ./integrationstest.sh
# Startet MS1 mit DB, die DB von MS2 und MS2 (docker-compose.integration.yml), fuehrt die Integrationstests
# und danach die Postman-Collection mit Newman aus und raeumt auf. Weitere Argumente gehen an "dotnet test",
# z. B. --filter Name~Unbekannt. Umgebung danach stehen lassen: INTEGRATION_BEHALTEN=1 ./integrationstest.sh
set -uo pipefail
cd "$(dirname "$0")"

export MS1_PFAD="${MS1_PFAD:-../ms1}"
if [ ! -f "$MS1_PFAD/Dockerfile" ]; then
  echo "ms1 nicht gefunden unter '$MS1_PFAD', klone main ..."
  git clone -q --depth 1 https://github.com/m324-ap23a-team3/ms1.git "$MS1_PFAD" || exit 2
fi

projekt=ms2-integration
compose=(docker compose -f docker-compose.integration.yml -p "$projekt")
ergebnisse="${TESTERGEBNISSE:-$PWD/TestResults}"
mkdir -p "$ergebnisse"

aufraeumen() {
  if [ "${INTEGRATION_BEHALTEN:-0}" = "1" ]; then
    echo "Umgebung bleibt stehen. Stoppen: ${compose[*]} down -v"
  else
    "${compose[@]}" down -v --remove-orphans >/dev/null 2>&1
  fi
}
trap aufraeumen EXIT

echo "Starte MS1, MS2 und beide DBs ..."
"${compose[@]}" up -d --build --wait || { "${compose[@]}" logs --tail 50; exit 1; }
# MS1 und MS2 wenden die Migrationen vor dem Start an. Erst wenn /health antwortet, sind sie bereit.
for port in "${MS1_INTEGRATION_PORT:-18081}" "${MS2_INTEGRATION_PORT:-18082}"; do
  for _ in $(seq 60); do curl -fs "http://localhost:$port/health" >/dev/null && break; sleep 1; done
done

echo "Integrationstests MS2 -> MS1 ..."
dotnet test tests/Ms2.Api.IntegrationTests "$@"
integration=$?

echo "Postman-Collection mit Newman (Systemtest MS2 -> MS1) ..."
pfad() { (cd "$1" && { pwd -W 2>/dev/null || pwd; }); }
MSYS_NO_PATHCONV=1 docker run --rm --network "${projekt}_default" \
  -v "$(pfad tests/postman):/etc/newman" -v "$(pfad "$ergebnisse"):/ergebnisse" \
  postman/newman:6.1.3-alpine run ms2.postman_collection.json -e integration.postman_environment.json \
  -r cli,junit --reporter-junit-export /ergebnisse/newman-ms2.xml
newman=$?

[ "$integration" -eq 0 ] && [ "$newman" -eq 0 ]
