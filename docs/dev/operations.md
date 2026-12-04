# Эксплуатация и диагностика

Для дежурного и владельца стенда: где смотреть, как найти причину по `traceId`, что делать при типовых сбоях. Сверено с `neo/plan` @ `1763adb`; разделы с пометкой **[после интеграции]** опираются на `backend/docs/OBSERVABILITY.md` и `deploy/load/REPORT.md` из ветки `neo/w-observability`.

Ниже `C` — команда compose вашего окружения:

```bash
C="docker compose -p cyberbackup-dev --env-file deploy/.env.dev.local -f deploy/docker-compose.dev.yml"            # dev-стенд
# C="docker compose -p cyberbackup-prod --env-file deploy/.env.production.local -f deploy/docker-compose.prod.yml" # prod
```

## Порядок диагностики

1. **Что лежит?** `$C ps` — какой сервис не `healthy`. `curl -fsS http://127.0.0.1:<порт API>/health/ready` — отвечают ли PostgreSQL и MinIO; `/health/live` — жив ли процесс API.
2. **Что пишет?** `$C logs --since 15m backend` (и `postgres`, `minio`, `frontend`).
3. **Конкретная ошибка у пользователя?** Попросите «Код обращения» с экрана ошибки — это `traceId`. Найдите его в журнале (ниже).
4. **Тренд или нагрузка?** Дашборд Grafana и оповещения **[после интеграции]**.
5. Записать: время, SHA, `traceId`, симптом, причина, действие — в журнал работ и, если это дефект, в `backend/docs/DEFECTS.md` **[после интеграции]**.

## Журналы

- API пишет Serilog в stdout контейнера; Docker хранит до 3 файлов по 10 МБ на сервис (`logging: driver: local` в compose), старые записи вытесняются.
- Формат строки — `[ЧЧ:ММ:СС УРВ] сообщение` (`TokenRedactingTextFormatter`), уровни `INF`, `WRN`, `ERR`, `FTL`. Ошибки API пишутся в категорию `Api.Errors` с `traceId` в тексте (`… на GET /public/api/v1/…, traceId <id>`): 5xx — уровнем Error с исключением, 4xx — Information с кодом, методом и путём без строки запроса.
- В журнале нет токенов и паролей: токены в query и `Authorization` заменяются (`TokenRedactingEnricher`, `TokenRedactingTextFormatter`; проверка — `backend/Tests/Infrastructure.Logging.Checks`), адреса в письмах маскируются (`EmailMasking`). nginx фронта не журналирует `/notification-hub`, потому что там токен в строке запроса.

```bash
$C logs --since 1h backend | grep '<traceId>'                    # одна ошибка целиком
$C logs --since 1h backend | grep -E ' (ERR|FTL)\]'               # все ошибки за час
$C logs -f backend                                                # смотреть вживую
```

### Как читать `traceId`

`traceId` есть в каждом ответе об ошибке (`{ "code", "message", "traceId" }`) и на экране — «Код обращения» в `ErrorBanner`. Это W3C trace id: тот же идентификатор у записи журнала и, при включённой наблюдаемости, у трассы в Tempo. Пользователь видит только `message`; детали исключения (SQL, стек) — только в журнале.

## Мониторинг

**[после интеграции]** Раздел опирается на `backend/docs/OBSERVABILITY.md` из ветки `neo/w-observability`.

Локальный контур поднимается одной командой (на macOS при занятом порте 5000 добавьте `DEV_BACKEND_PORT=5080`):

```bash
docker compose -f deploy/docker-compose.dev.yml -f deploy/docker-compose.observability.yml up --build -d --wait
```

| Сервис | Адрес (только loopback) | Зачем |
|---|---|---|
| Grafana | http://127.0.0.1:3000 (`admin` / `GRAFANA_ADMIN_PASSWORD`) | дашборд «CyberBackup — обзор», Explore, оповещения |
| Prometheus | http://127.0.0.1:9090 | метрики, правила, `/alerts` |
| Tempo | http://127.0.0.1:3200 | трассы |
| Loki | http://127.0.0.1:3100 | журналы |

![Дашборд Grafana «CyberBackup — обзор» на локальном стенде](img/cb11-grafana.jpg)

От `traceId` к причине:

1. **Журнал** — Grafana → Explore → Loki: `{service_name="cyberbackup-api"} | trace_id="<traceId>"`.
2. **Трасса** — Explore → Tempo → Trace ID: серверный спан с маршрутом и кодом ответа, дочерние спаны SQL (текст с `@параметрами`, без значений) и MinIO.
3. **Метрика** — p95 маршрута: панель «p95 по маршрутам» или `histogram_quantile(0.95, sum by (le) (rate(http_server_request_duration_seconds_bucket{http_route="<маршрут>"}[5m])))`.

Оповещения (`deploy/observability/alert-rules.yml`, пороги — черновик для учебного стенда): `CyberApiDown` (30 с), `CyberApiNotReady`, `CyberDependencyUnhealthy`, `CyberMinioDown` (1 мин), `CyberHigh5xxRate` (> 5 % за 5 мин), `CyberHighLatencyP95` (> 1 с, 5 мин). Доставки (почта, Telegram) в локальном контуре нет — это решение владельца инфраструктуры (CB-1, CB-14). На стенде порты контура остаются на loopback и открываются через SSH-туннель; пароль Grafana по умолчанию обязательно меняется.

Полезные метрики: `cyber_health_status_ratio{check}` (PostgreSQL, MinIO), `db_client_connection_count{state}` (пул), `cyber_email_outbox_queued` (очередь писем), `cyber_flag_submissions_total{result}`, `cyber_report_uploads_total{result}`, `cyber_email_sends_total{result}`, `cyber_client_errors_total` (ошибки JS у пользователей). Полный список — `backend/docs/OBSERVABILITY.md`.

## Типовые сбои

| Симптом | Где смотреть | Вероятная причина | Что делать |
|---|---|---|---|
| API не стартует, контейнер перезапускается | `$C logs backend` в начале | Ошибка валидации опций: нет обязательного секрета, ключ не того размера, почта включена без `EMAIL_OUTBOX_KEY` или с не-HTTPS `PUBLIC_APP_URL`, доверие прокси `0.0.0.0/0` | Исправить переменную по [deploy.md](deploy.md#переменные-окружения), `up -d` |
| API не становится `healthy`, в журнале ошибка миграции | `$C logs backend \| grep -i миграц` | Миграция упала (права, конфликт данных) | Не перезапускать по кругу; снять копию, разобрать SQL, исправить код миграции или данные. Откат — [database.md](database.md#откат) |
| `/health/ready` — 503, PostgreSQL Unhealthy | `$C ps postgres`, `$C logs postgres` | База не запущена, кончилось место, исчерпаны соединения (`max_connections = 100`, пул Npgsql до 40 на экземпляр, CB-13) | `df -h`; перезапуск `postgres`; при исчерпании соединений — см. «Нагрузка» |
| `/health/ready` — 503, MinIO Unhealthy | `$C logs minio` | MinIO не поднялся, кончилось место, неверные ключи `MINIO_ROOT_*` | Проверить том и ключи; ключи API и MinIO берутся из одних переменных |
| Просмотр отчёта: «Не удалось открыть документ», в журнале 500 и `PartialContentException` | `traceId` в журнале | D-01: MinIO отвечает 206 на `HEAD` с `Range` | Исправление `471fdde` в `neo/w-smoke` — проверить, что оно есть в развёрнутом SHA **[после интеграции]** |
| Пользователей выкидывает на вход каждые 15 минут | DevTools → Application → Cookies, ответ `/public/auth/refresh` | refresh-cookie не сохранилась: http-стенд с `Secure`, или `SameSite=None` без `Secure` | Для http dev-стенда: `AUTH_COOKIE_SECURE=false` + `AUTH_COOKIE_SAMESITE=Lax`; для prod — HTTPS (D-10) |
| Все сессии пользователя внезапно закрылись | журнал `auth/refresh` | Повтор уже обменянного refresh-токена (две вкладки без Web Lock, старый браузер, кража) — сервер гасит все сессии | Войти заново; если повторяется — проверить браузер и расширения пользователя |
| Лимиты по IP срабатывают у всех сразу (регистрация, восстановление пароля) | журнал, `X-Forwarded-For` | API видит всех с адреса прокси: прокси не в `TrustedProxyOptions` | Задать `TRUSTED_PROXY_NETWORK`/`TRUSTED_PROXY_ADDRESS` |
| Письма не приходят | `$C logs backend \| grep -i outbox`, метрика `cyber_email_outbox_queued` | `SMTP_ENABLED=false`, неверный пароль приложения, письмо в «Спаме» | `POST /public/api/v1/admin/mail/test`: 503 — почта выключена, 502 — ошибка SMTP. Очередь повторяет до 6 раз с задержкой до 30 мин |
| Ссылка из письма ведёт на localhost | env-файл | `PUBLIC_APP_URL` не задан и взят адрес по умолчанию | Задать публичный HTTPS-адрес фронта и перезапустить; уже отправленные ссылки придётся запросить заново |
| Персональный флаг: 409 `laboratory.personal_flags_unavailable` | журнал | Ключи `PERSONAL_FLAG_*` не заданы или сменены | Задать ключи; если их сменили — вернуть прежние значения из хранилища секретов |
| Уведомления не приходят в реальном времени | DevTools → Network → WS `/notification-hub` | Прокси не пропускает WebSocket (нет `Upgrade`) | Настроить проксирование WebSocket; история уведомлений всё равно доступна в колокольчике |
| Выгрузка ведомости — 429 | заголовок `Retry-After` | Заняты 2 слота выгрузки на экземпляр | Повторить через 10 с; при регулярной нехватке — поднять `GradebookExportOptions__MaxConcurrentExports` |
| Ошибки CORS в браузере | консоль браузера | Фронт открыт не с адреса `CYBER_CORS_ORIGIN` | Исправить адрес в env или открыть правильный адрес |

## Нагрузочные сценарии

**[после интеграции]** k6-сценарии — `deploy/load/` (CB-12), запускаются в контейнере `grafana/k6`, ставить ничего не нужно. Сценарии отказываются работать с адресом, не похожим на локальный или тестовый, без `LOAD_ALLOW_REMOTE=yes` — не направляйте их на чужой или боевой стенд.

```bash
# стенд в Release + наблюдаемость
BUILD_CONFIGURATION=Release DEV_BACKEND_PORT=5080 \
  docker compose -f deploy/docker-compose.dev.yml -f deploy/docker-compose.observability.yml up --build -d --wait

LOAD_STUDENTS=150 LOAD_LABS=15 deploy/load/run.sh seed           # тестовые данные, повтор безопасен
LOAD_RATE=50 LOAD_DURATION=1m deploy/load/run.sh read-labs       # список работ студентом
LOAD_RATE=60 LOAD_DURATION=1m deploy/load/run.sh read-gradebook  # ведомость преподавателя
LOAD_STUDENTS=150 LOAD_PEAK_STUDENTS=60 LOAD_TEACHERS=3 LOAD_DURATION=3m deploy/load/run.sh full-profile
```

Итоги — `deploy/load/results/<сценарий>.json` (не в git), во время прогона смотрите дашборд: RPS, p95, пул соединений, CPU. Сеть compose — `LOAD_NETWORK` (по умолчанию `deploy_default`, при `-p <имя>` — `<имя>_default`). Результаты локального замера 30.11.2026 и узкие места (пул соединений упирается в `max_connections`, вход ограничен bcrypt, загрузка отчёта) — `deploy/load/REPORT.md`. Это замер на ноутбуке, не ёмкость стенда; замер на стенде — отдельная задача (CB-12/CB-14).

После прогона остановите стенд (`down`), чтобы не держать нагрузку на машине.

## Регулярные задачи

| Что | Как часто | Кто |
|---|---|---|
| Резервная копия PostgreSQL и MinIO, проверка восстановления | по расписанию владельца стенда; восстановление — раз в спринт | владелец стенда |
| Проверка свободного места (`df -h`, `docker system df`) | еженедельно | владелец стенда |
| Очистка старых образов | автоматически при выкладке (`docker image prune -f`) | `deploy-dev.yml` |
| Очистка истёкших токенов, ссылок, старых писем | автоматически раз в час | `AuthHousekeepingWorker` |
| Обновление базовых образов (`postgres:16-alpine`, `nginx`, .NET) и релиза MinIO | раз в месяц или по бюллетеням безопасности | DevOps |
