# Наблюдаемость (CB-11): журналы, метрики, трассы и оповещения

Локальный контур: API → OpenTelemetry Collector → Prometheus (метрики и оповещения), Tempo (трассы), Loki (журналы) → Grafana.
Код — `backend/Apps/CyberBackup/Api/Observability/`, бизнес-метрики — `Application/Observability/CyberMetrics.cs`,
контур — `deploy/docker-compose.observability.yml` и `deploy/observability/`.

## Включение

OpenTelemetry по умолчанию **выключен**: окружение без коллектора не тратит ресурсы и не пишет ошибки соединения.
Настройки — секция `ObservabilityOptions` (переменные окружения `ObservabilityOptions__*`):

| Параметр | По умолчанию | Что делает |
|---|---|---|
| `Enabled` | `false` | Включить трассы, метрики и журналы в OTLP |
| `OtlpEndpoint` | `http://localhost:4317` | Адрес коллектора (OTLP/gRPC) |
| `ServiceName` | `cyberbackup-api` | `service.name` во всех сигналах |
| `Environment` | имя окружения ASP.NET Core | `deployment.environment.name` |
| `TraceSampleRatio` | `1.0` | Доля новых трасс (0..1); решение входящего `traceparent` сохраняется |
| `ExportLogs` | `true` | Журналы Serilog в OTLP (вывод в stdout остаётся) |
| `MetricExportIntervalSeconds` | `15` | Период выгрузки метрик |
| `HealthPublishIntervalSeconds` | `15` | Период проверок готовности для метрики `cyber.health.status` |

При `Enabled=false` работает только приём телеметрии фронтенда (в журнал) и `traceId` в журнале и ответах об ошибках.

## Как поднять локально

Из корня репозитория (на macOS порт 5000 часто занят AirPlay — задайте `DEV_BACKEND_PORT=5080`):

```bash
docker compose -f deploy/docker-compose.dev.yml -f deploy/docker-compose.observability.yml up --build -d --wait
```

Второй файл дополняет `backend` переменными `ObservabilityOptions__Enabled=true` и адресом коллектора, а `frontend` —
`VITE_APP_VERSION` и выборкой Web Vitals 100 %. Все порты — только на `127.0.0.1`:

| Сервис | Адрес | Зачем |
|---|---|---|
| Grafana 12.4.16 | http://127.0.0.1:3000 (`admin` / `GRAFANA_ADMIN_PASSWORD`, по умолчанию `admin`) | Панель «CyberBackup — обзор», Explore, оповещения |
| Prometheus 3.15.1 | http://127.0.0.1:9090 | Метрики, правила, `/alerts` |
| Tempo 2.9.5 | http://127.0.0.1:3200 | Трассы (`/api/traces/<traceId>`) |
| Loki 3.6.23 | http://127.0.0.1:3100 | Журналы |
| Collector 0.165.0 | 127.0.0.1:4317 (gRPC), 4318 (HTTP) | Для API, запущенного вне Docker |

Хранение: Prometheus и Loki — 7 дней, Tempo — 72 часа (ТиППИ: ограничить объём и срок журналов). Grafana без
анонимного доступа и саморегистрации; для показа на своей машине можно включить просмотр без входа:
`GRAFANA_ANONYMOUS_VIEWER=true` (роль Viewer). На стенде пароль администратора задаётся `GRAFANA_ADMIN_PASSWORD`,
порты остаются на loopback и открываются через SSH-туннель.

## Что собирается

- **Трассы**: входящие запросы ASP.NET Core (кроме `/health/*`), исходящие HttpClient (MinIO), команды Npgsql.
  Корневые клиентские спаны фоновых задач (опрос очереди писем, проверки готовности) не записываются (`BackgroundNoiseSampler`).
- **Метрики платформы**: `http_server_request_duration_seconds` (маршрут, метод, код), Kestrel, rate limiter, исключения,
  HttpClient, .NET runtime (`dotnet_*`: CPU, память, GC, пул потоков), Npgsql: `db_client_operation_duration_seconds`,
  `db_client_connection_count{state=idle|used}`, `db_client_connection_max`.
- **Состояние зависимостей**: `cyber_health_status_ratio{check="postgres"|"minio"}` (1 — здорова, 0 — нет) и
  `cyber_health_check_duration_seconds` — результат тех же проверок, что `/health/ready`.
- **Пробы снаружи**: коллектор (`http_check`) раз в 10 с запрашивает `backend:8080/health/live`, `/health/ready` и
  `minio:9000/minio/health/live` → `httpcheck_status{http_url, http_status_class}`. Эти ряды есть и тогда, когда API лежит.
- **Бизнес-метрики** (`Meter "CyberBackup"`): `cyber_flag_submissions_total{result=correct|incorrect|foreign|rate_limited}`,
  `cyber_report_uploads_total{result=accepted|rejected}`, `cyber_email_sends_total{result=sent|retry|failed|expired}`,
  `cyber_email_outbox_queued` (pending + processing, замер раз в 30 с), фронтенд — `cyber_client_errors_total{source}`,
  `cyber_client_web_vitals_{lcp,inp}_milliseconds`, `cyber_client_web_vitals_cls` (гистограммы с меткой `rating`).
- **Журналы**: Serilog → stdout (с `traceId`) и, при `ExportLogs=true`, OTLP → Loki с `trace_id`/`span_id`.

### Что не попадает в сигналы (ТиППИ: без ПДн и токенов)

- Спаны: `TelemetryPrivacyProcessor` убирает `client.address`, `user_agent.original`, `url.query`, заголовки,
  значения параметров SQL; у `url.full` (MinIO) отрезается query (подписи). Инструментирование ASP.NET Core и HttpClient
  само заменяет значения query на `Redacted`. Исключения в события спанов не пишутся (`RecordException=false`);
  Npgsql без `Include Error Detail` не кладёт значения строк в текст ошибки — **не включайте этот параметр** в строке подключения.
  SQL в `db.query.text` — текст с `@параметрами`, без значений. В имени пула и `db.npgsql.data_source` пароль Npgsql не показывает.
- Метки метрик — только значения из закрытых списков (маршрут-шаблон, код ответа, результат): без идентификаторов и адресов.
- Журналы: токены в query и Bearer заменяет `TokenRedactingEnricher`/`TokenRedactingTextFormatter` (stdout) и
  `TokenRedactingSink` (текст исключения для OTLP; в Loki `exception_type` = `RedactedException`, исходный тип —
  в начале `exception_message`, например `Npgsql.PostgresException: 53300: …`). Адреса в письмах маскирует `EmailMasking`.
- Телеметрия фронтенда: без пользователя и IP; текст очищает `TelemetryRedaction` (почта → `[email]`, JWT, Bearer,
  query string у ссылок, управляющие символы — против подделки строк журнала).

## Телеметрия фронтенда

`frontend/src/features/telemetry/clientTelemetry.ts` (подключён в `main.tsx`, без зависимостей):
`window.onerror`/`unhandledrejection` (не больше 10 ошибок за загрузку, повторы склеиваются) и Web Vitals через
`PerformanceObserver` (LCP, CLS по окнам сессии, INP — 98-й процентиль взаимодействий). События уходят пачкой
через `navigator.sendBeacon` (text/plain — без предварительного запроса CORS) при уходе со страницы, ошибки — ещё и
через 5 с. В Safari и Firefox нет части типов записей — такие замеры просто не отправляются.

| Переменная Vite | По умолчанию | |
|---|---|---|
| `VITE_APP_VERSION` | `dev` | Версия сборки в событиях |
| `VITE_TELEMETRY_VITALS_SAMPLE_RATE` | `0.2` | Доля сессий с Web Vitals |
| `VITE_TELEMETRY_ERROR_SAMPLE_RATE` | `1` | Доля сессий с ошибками |

`POST /public/api/v1/client-telemetry` — **анонимный**: ошибки экрана входа и восстановления пароля важны, а
пользователь там ещё не вошёл. Защита: лимит 120 пачек в минуту на IP (`ClientTelemetryRateLimit`), тело ≤ 16 КБ,
≤ 20 событий, строгая схема (400 `request.invalid`), заголовок `Origin` должен быть из `CyberCorsOptions__Origins`
(403 `access.forbidden`), оценка Web Vitals считается на сервере. Ответ 202 без тела.
Ошибки пишутся в журнал категории `Api.ClientTelemetry` с уровнем Warning.

## Как по traceId найти журнал, трассу и метрику

`traceId` из ответа об ошибке (`{ "code", "message", "traceId" }`, «Код обращения» в `ErrorBanner`) — это W3C trace id
той же трассы, что уходит в Tempo, и тот же `trace_id`, что у записей журнала (проверяет
`Api.Tests/ClientTelemetryApiTests.Error_trace_id_is_the_trace_id_of_the_exported_server_span_without_private_attributes`).

1. **Журнал.** stdout: `docker compose … logs backend | grep <traceId>` — строки заканчиваются `(traceId …)`.
   Grafana → Explore → Loki: `{service_name="cyberbackup-api"} | trace_id="<traceId>"`. У записи есть ссылка «Открыть трассу».
2. **Трасса.** Grafana → Explore → Tempo → TraceQL / Trace ID: `<traceId>` (или `curl 127.0.0.1:3200/api/traces/<traceId>`).
   В трассе — серверный спан с `http.route` и кодом ответа и дочерние спаны SQL (`db.query.text`). Из спана есть переход
   к журналам (Loki) и к p95 этого маршрута (Prometheus).
3. **Метрика.** По `http.route` спана: `histogram_quantile(0.95, sum by (le) (rate(http_server_request_duration_seconds_bucket{http_route="<маршрут>"}[5m])))`
   или панель «p95 по маршрутам» на дашборде.

Проверено в браузере 30.11.2026: ошибка JS на `/login` пришла пачкой `text/plain` (202), в журнале — `Ошибка фронтенда (error) на /login, сборка dev-local: Error: CB-11 smoke [email]`; CLS — в `cyber_client_web_vitals_cls`. LCP не приходит, если страница загружалась в скрытой вкладке (так ведёт себя Chrome).

Пример (проверено локально 30.11.2026): `GET /public/api/v1/laboratories/<чужой id>` → 404 с `traceId`; в Loki
8 записей с этим `trace_id`, в Tempo — спаны `GET public/api/v1/laboratories/{laboratoryId:guid}` и `postgresql`.

## Дашборд «CyberBackup — обзор»

`deploy/observability/grafana/dashboards/cyberbackup.json` (папка CyberBackup, домашняя страница Grafana):
доступность API и готовность, PostgreSQL и MinIO, число активных оповещений, очередь писем; RPS по маршрутам,
p50/p95/p99, доля 4xx/5xx, p95 по маршрутам; длительность SQL, SQL/с, пул соединений; сдачи флагов, отчёты, письма;
ошибки JS и Web Vitals p75; CPU, память, пул потоков, GC, исключения, отказы rate limiter; журнал предупреждений и ошибок.

## Оповещения

Правила — `deploy/observability/alert-rules.yml` (Prometheus; видны в http://127.0.0.1:9090/alerts и в Grafana →
Alerting → Alert rules как правила источника Prometheus). Пороги — черновик для учебного стенда:

| Правило | Условие | Ждёт |
|---|---|---|
| `CyberApiDown` | `/health/live` не отвечает 2xx | 30 с |
| `CyberApiNotReady` | `/health/ready` не 2xx (PostgreSQL или MinIO) | 1 мин |
| `CyberDependencyUnhealthy` | `cyber_health_status_ratio < 1` по `check` | 1 мин |
| `CyberMinioDown` | `minio/health/live` не 2xx | 1 мин |
| `CyberHigh5xxRate` | доля 5xx > 5 % за 5 мин | 5 мин |
| `CyberHighLatencyP95` | p95 всех маршрутов (кроме health) > 1 с | 5 мин |

Доставки (почта, Telegram) в локальном контуре нет: для стенда подключите Alertmanager или контактную точку Grafana —
это решение владельца инфраструктуры (CB-1, CB-14). Проверка правил: `docker run --rm --entrypoint promtool -v "$PWD/deploy/observability":/w prom/prometheus:v3.15.1 check rules /w/alert-rules.yml`.

### Проверка оповещения контролируемым сбоем

```bash
docker compose -f deploy/docker-compose.dev.yml -f deploy/docker-compose.observability.yml stop backend
# через ~75 с: CyberApiDown = firing (проверено 30.11.2026: 76 с)
curl -s 127.0.0.1:9090/api/v1/alerts | python3 -m json.tool | grep -E 'alertname|state'
docker compose -f deploy/docker-compose.dev.yml -f deploy/docker-compose.observability.yml start backend
# через ~30 с после готовности API оповещение снимается
```

Так же проверяется `CyberMinioDown` и `CyberApiNotReady` (`stop minio`). Результат проверки 30.11.2026 — в
`deploy/load/REPORT.md` (раздел «Проверка оповещения»).

## Нагрузочные сценарии

k6 — `deploy/load/` (CB-12), отчёт и команды повтора — `deploy/load/REPORT.md`. Во время прогона смотрите дашборд:
RPS, p95, пул соединений и CPU показывают, где упирается система.
