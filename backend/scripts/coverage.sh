#!/usr/bin/env bash
# Покрытие прикладного слоя (CB-7): один прогон solution (Tests + Api.Tests) с coverlet
# (XPlat Code Coverage по сборкам бэкенда), объединение по уникальным строкам в ReportGenerator,
# отчёт и markdown-сводка по пространствам имён сборки Application (с порогом) и отдельный отчёт
# по всему бэкенду в $COVERAGE_OUT/backend (DOS-39, без порога). Метод и исключения — backend/docs/coverage/README.md.
#
#   backend/scripts/coverage.sh [аргументы dotnet test, например --no-build]
#
# Переменные: CYBERBACKUP_TEST_POSTGRES — строка подключения, чтобы PostgreSQL-тесты не пропускались;
# COVERAGE_OUT — каталог результатов (по умолчанию backend/docs/coverage); COVERAGE_MIN_LINES — порог
# строк в процентах (код выхода 1, если ниже). Локально запускается в контейнере sdk:10.0, в CI — так же.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
SLN="$ROOT/backend/Apps/CyberBackup/CyberBackup.sln"
SETTINGS="$ROOT/backend/Apps/CyberBackup/coverage.runsettings"
OUT="${COVERAGE_OUT:-$ROOT/backend/docs/coverage}"
RAW="$OUT/raw"
REPORT="$OUT/report"
# DOS-39: покрытие всех сборок бэкенда из того же прогона (без порога)
BACKEND_REPORT="$OUT/backend"
TOOLS="${COVERAGE_TOOLS:-$OUT/.tools}"
REPORTGENERATOR_VERSION="5.5.12"

if [ -z "${CYBERBACKUP_TEST_POSTGRES:-}" ]; then
  echo "coverage: CYBERBACKUP_TEST_POSTGRES не задан — PostgreSQL-тесты будут пропущены и не попадут в покрытие" >&2
fi

# С data collector vstest (SDK 10) проверяет права служебного каталога сессии в /tmp и в контейнере
# падает с errno 22 и кодом выхода 1 при зелёных тестах. Файлы покрытия при этом пишутся в --results-directory.
export VSTEST_DISABLE_ARTIFACTS_DIRECTORY_VERIFICATION="${VSTEST_DISABLE_ARTIFACTS_DIRECTORY_VERIFICATION:-1}"

rm -rf "$RAW" "$REPORT" "$BACKEND_REPORT"
mkdir -p "$RAW" "$REPORT" "$BACKEND_REPORT"

set +e
dotnet test "$SLN" -c Release "$@" \
  --settings "$SETTINGS" \
  --collect "XPlat Code Coverage" \
  --results-directory "$RAW"
tests_status=$?
set -e
echo "coverage: dotnet test exit code $tests_status"

if ! find "$RAW" -name coverage.cobertura.xml | grep -q .; then
  echo "coverage: нет файлов coverage.cobertura.xml в $RAW" >&2
  [ "$tests_status" -ne 0 ] && exit "$tests_status"
  exit 1
fi

if [ ! -x "$TOOLS/reportgenerator" ]; then
  dotnet tool install dotnet-reportgenerator-globaltool --version "$REPORTGENERATOR_VERSION" --tool-path "$TOOLS" >/dev/null
fi

"$TOOLS/reportgenerator" \
  "-reports:$RAW/**/coverage.cobertura.xml" \
  "-targetdir:$REPORT" \
  "-reporttypes:Cobertura;HtmlInline;HtmlSummary;MarkdownSummaryGithub;TextSummary" \
  "-title:CyberBackup Application" \
  "-assemblyfilters:+Application" \
  "-verbosity:Warning"

"$TOOLS/reportgenerator" \
  "-reports:$RAW/**/coverage.cobertura.xml" \
  "-targetdir:$BACKEND_REPORT" \
  "-reporttypes:Cobertura;HtmlInline;TextSummary" \
  "-title:CyberBackup backend" \
  "-verbosity:Warning"

summary_args=("$REPORT/Cobertura.xml")
if [ -n "${COVERAGE_MIN_LINES:-}" ]; then
  summary_args+=(--min-lines "$COVERAGE_MIN_LINES")
fi

set +e
dotnet run "$ROOT/backend/scripts/CoverageSummary.cs" -- "${summary_args[@]}" > "$REPORT/namespaces.md"
summary_status=$?
set -e

sed -n '1,16p' "$REPORT/Summary.txt"
echo
cat "$REPORT/namespaces.md"

if [ "$tests_status" -ne 0 ]; then
  exit "$tests_status"
fi
exit "$summary_status"
