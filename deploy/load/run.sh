#!/usr/bin/env bash
# CB-12: запуск сценария k6 одной командой в контейнере grafana/k6 (локально ничего ставить не нужно).
#   deploy/load/run.sh seed                 # тестовые аккаунты и работы через API (повторный запуск безопасен)
#   deploy/load/run.sh read-labs            # чтение списка работ студентами
#   deploy/load/run.sh read-gradebook       # ведомость преподавателя
#   deploy/load/run.sh full-profile         # полный профиль студентов и преподавателей
# Параметры — переменные окружения: BASE_URL, LOAD_RATE, LOAD_DURATION, LOAD_PEAK_STUDENTS, LOAD_STUDENTS ...
# (см. deploy/load/REPORT.md). Сеть Docker стенда — LOAD_NETWORK (по умолчанию deploy_default).
# Итоги пишутся в deploy/load/results/<сценарий>.json (каталог в .gitignore).
set -euo pipefail

scenario="${1:?usage: run.sh <seed|read-labs|read-gradebook|full-profile> [k6 args]}"
shift
cd "$(dirname "$0")"
[ -f "$scenario.js" ] || { echo "Нет сценария $scenario.js" >&2; exit 2; }
mkdir -p results

env_args=()
while IFS='=' read -r name _; do
  env_args+=(-e "$name")
done < <(env | grep -E '^(BASE_URL|LOAD_[A-Z_]+|SUPERADMIN_EMAIL|SUPERADMIN_PASSWORD)=' || true)

exec docker run --rm -i \
  --network "${LOAD_NETWORK:-deploy_default}" \
  --user "$(id -u):$(id -g)" \
  -v "$PWD":/scripts -w /scripts \
  ${env_args[@]+"${env_args[@]}"} \
  "${K6_IMAGE:-grafana/k6:1.8.2}" run --summary-export "results/$scenario.json" "$@" "$scenario.js"
