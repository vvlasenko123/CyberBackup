# Развёртывание

Сверено с `deploy/docker-compose.dev.yml`, `deploy/docker-compose.prod.yml`, `deploy/.env.dev.example`, `deploy/.env.prod.example` и `.github/workflows/*.yml` на `neo/plan` @ `1763adb`; переменные dev-выкладки, наблюдаемость и раздел «Известные риски» — на `neo/w-harden` 04.12.2026. Секретов в документе нет: значения по умолчанию для dev указаны словами «dev-значение», настоящие задаются только в env-файле на сервере или в окружении GitHub.

## Окружения

| Окружение | Compose | Как запускается | `ASPNETCORE_ENVIRONMENT` | Адреса |
|---|---|---|---|---|
| Локальная машина | `docker-compose.dev.yml` (+ необязательный `.env.dev.local`) | вручную, [onboarding.md](onboarding.md) | Development | фронт :5173, API :5000 |
| Общий dev-стенд | `docker-compose.dev.yml` + `deploy/.env.dev.local`, проект `cyberbackup-dev` | `deploy-dev.yml` после каждого обновления `main` или вручную | Development (открыт Swagger) | `http://<DEV_HOST>:5173` и `:15000`; сам адрес — переменная `DEV_HOST` окружения GitHub `dev`, спросите у владельца стенда |
| Production / учебный стенд | `docker-compose.prod.yml` + `deploy/.env.production.local` (+ `docker-compose.existing-volumes.yml` для старых томов) | вручную на сервере | Production | фронт (nginx) :80, API `127.0.0.1:5000` |
| Наблюдаемость | `docker-compose.dev.yml` или `docker-compose.prod.yml` + `docker-compose.observability.yml` | вручную | как у основного файла | Grafana :3000, Prometheus :9090, Tempo :3200, Loki :3100 (только loopback) |

Отличия Production: обязательные секреты (`:?` в compose — без них compose не стартует), cookie всегда `Secure`, Swagger выключен, служебные маршруты миграций всегда 404, фронт собирается в статику и отдаётся nginx с CSP, PostgreSQL не публикуется наружу, API и MinIO — только на `127.0.0.1`.

**MinIO** собирается из исходников фиксированного релиза через `deploy/minio/Dockerfile`: upstream перешёл на распространение исходников, готовый образ `minio/minio:latest` не используется. Первая сборка дольше, дальше работает кеш Docker; на dev-стенде образ собирается на раннере GitHub (см. ниже).

**Тестовый доступ к стенду.** Учётные записи выдаёт администратор стенда через «Пользователи» (или импорт RTF); пароль временный, при первом входе его нужно сменить. Доступ к серверу, окружению GitHub `dev` и секретам — у владельца стенда; запрос — через Матвея (требования и приёмка). Публичных гостевых учётных записей нет.

## Переменные окружения

Колонки: **Prod** — обязательна ли в `docker-compose.prod.yml` («да» — compose без неё не стартует, «при почте» — нужна при `SMTP_ENABLED=true`); **По умолчанию** — значение в compose, если переменная не задана; **В приложении** — опция ASP.NET Core, в которую её передаёт compose.

### База, файлы, сеть

| Переменная | В приложении | Prod | По умолчанию | Назначение |
|---|---|---|---|---|
| `POSTGRES_USER`, `POSTGRES_PASSWORD`, `POSTGRES_DB` | `PostgresOptions__ConnectionString` | да | dev: `postgres`, dev-значение, `cyber-backup-api` | учётная запись и база PostgreSQL |
| `POSTGRES_MAX_CONNECTIONS` | `max_connections` PostgreSQL | нет | `100` | предел соединений сервера: экземпляры API × пул + ~10 запаса |
| `POSTGRES_MAX_POOL_SIZE`, `POSTGRES_POOL_TIMEOUT_SECONDS` | `Maximum Pool Size`, `Timeout` строки подключения | нет | `40`, `15` | пул соединений одного экземпляра API и ожидание свободного соединения (CB-13, `backend/docs/OPTIMIZATION.md`) |
| `POSTGRES_MAX_AUTO_PREPARE` | `Max Auto Prepare` | нет | `20` | подготовленные запросы на соединение; `0` за PgBouncer в режиме transaction старше 1.21 |
| `POSTGRES_AUTO_MIGRATION` | `PostgresOptions__AutoMigration` | нет | `true` (в dev всегда `true`) | применять миграции при старте API |
| — | `PostgresOptions__MigrationEndpointsEnabled` | нет | не задана = `false` | служебные маршруты `/internal/migrations/*`; в Production игнорируется |
| `MINIO_ROOT_USER`, `MINIO_ROOT_PASSWORD` | `MinioOptions__AccessKey`, `__SecretKey` | да | dev-значения | доступ к MinIO |
| `MINIO_BUCKET_NAME` | `MinioOptions__BucketName` | нет | `cyberbackup` | бакет для отчётов, вложений, аватаров |
| `MINIO_USE_SSL` | `MinioOptions__UseSsl` | нет | `false` | TLS до MinIO (в compose MinIO в той же сети) |
| `BACKEND_PORT`, `FRONTEND_PORT` | — | нет | `127.0.0.1:5000`, `80` | опубликованные порты prod |
| `MINIO_API_PORT`, `MINIO_CONSOLE_PORT` | — | нет | `127.0.0.1:9000`, `127.0.0.1:9001` | порты MinIO prod |
| `CYBER_CORS_ORIGIN` | `CyberCorsOptions__Origins__0` | да | dev: `DEV_FRONTEND_ORIGIN` | адрес фронта в браузере (CORS) |
| `VITE_API_BASE_URL` | build-arg фронта | да | dev: `DEV_API_BASE_URL` | адрес API для фронта; может совпадать с адресом фронта — nginx проксирует `/public/` и `/notification-hub` |
| `TRUSTED_PROXY_NETWORK`, `TRUSTED_PROXY_ADDRESS` | `TrustedProxyOptions__KnownNetworks__0`, `__KnownProxies__0` (dev и prod) | нет | пусто = loopback и `172.16.0.0/12` | от кого принимать `X-Forwarded-For`/`-Proto`. `0.0.0.0/0` отклоняется при старте. Задайте явно, если внешний прокси в другой сети или порт API открыт наружу |
| — | `TrustedProxyOptions__Enabled`, `__ForwardLimit` | нет | `true`, `2` | принимать заголовки прокси вообще; сколько прокси подряд (внешний TLS + nginx = 2). В compose не проброшены |
| `POSTGRES_VOLUME_NAME`, `MINIO_VOLUME_NAME` | — | с `existing-volumes.yml` | — | имена существующих томов при переносе старой установки |

### Аутентификация и сессии

| Переменная | В приложении | Prod | По умолчанию | Назначение |
|---|---|---|---|---|
| `JWT_SIGNING_KEY` | `JwtOptions__SigningKey` | да | dev-значение | ключ подписи HS256, не короче 32 байт |
| `JWT_ISSUER`, `JWT_AUDIENCE` | `JwtOptions__Issuer`, `__Audience` | нет | prod: `cyberbackup`, `cyberbackup-api`; dev: фиксированные `solution`, `auth-api` | издатель и получатель токена |
| `JWT_ACCESS_TOKEN_LIFETIME_MINUTES` | `JwtOptions__AccessTokenLifetimeMinutes` | нет | `15` | срок access-токена |
| `REFRESH_TOKEN_LIFETIME_DAYS`, `REFRESH_TOKEN_BYTES` | `RefreshTokenOptions__LifetimeDays`, `__TokenBytes` | нет | `7`, `64` | срок и длина refresh-токена |
| `AUTH_TOKEN_CLIENT_ID`, `AUTH_TOKEN_SCOPE` | `AuthTokenOptions__ClientId`, `__Scopes__0` | нет | `web-client`, `identity` | поля токена |
| `PASSWORD_HASH_PEPPER` | `PasswordHashOptions__Pepper` | да | dev-значение | pepper паролей, Base64 от ≥ 32 случайных байт. **После запуска не менять** — все пароли перестанут подходить |
| `PASSWORD_HASH_WORK_FACTOR` | `PasswordHashOptions__WorkFactor` | нет | `12` | сложность bcrypt, не меньше 10 |
| `AUTH_COOKIE_SECURE` | `AuthCookieOptions__Secure` | нет (только dev) | `true`; dev-стенд через `deploy-dev.yml` — `false` | `false` допустим только в Development — для dev-стенда по http (D-10): браузер не сохраняет `Secure`-cookie на http, и сессия не продлевается. **Когда у стенда появится HTTPS, верните `true`** (переменная `AUTH_COOKIE_SECURE` окружения GitHub `dev`) |
| `AUTH_COOKIE_SAMESITE` | `AuthCookieOptions__SameSite` | нет | `None`; dev-стенд — `Lax` | `None` — API на другом адресе; `Lax`/`Strict` — API открыт через адрес фронта; `None` требует `Secure=true` |
| `SUPERADMIN_EMAIL`, `SUPERADMIN_PASSWORD` | `SuperAdminOptions__Email`, `__Password` | да | dev-значения | суперадминистратор, создаётся при первом старте; потом пароль меняется в интерфейсе |
| `SUPERADMIN_FULL_NAME` | `SuperAdminOptions__FullName` | нет | `Super Administrator` (prod), `Суперадминистратор` (dev) | имя суперадминистратора |

### Персональные флаги

| Переменная | В приложении | Prod | По умолчанию | Назначение |
|---|---|---|---|---|
| `PERSONAL_FLAG_STAND_KEY_SECRET` | `PersonalFlagOptions__StandKeySecret` | нет | prod: пусто; dev: не задана — dev-значение, задана пустой — пусто | ключ HMAC для ключей стендов, Base64 ≥ 32 байт (`openssl rand -base64 32`) |
| `PERSONAL_FLAG_SECRET_ENCRYPTION_KEY` | `PersonalFlagOptions__SecretEncryptionKey` | нет | prod: пусто; dev: не задана — dev-значение, задана пустой — пусто | AES-256-GCM для секретов работ, Base64 ровно 32 байта |

Оба пусты — персональный режим выключен (создать такую работу нельзя, 409). В dev-compose подстановка `${…-dev-значение}`: dev-значение берётся, только если переменной нет вовсе, а пустое значение выключает режим — так dev-стенд без секретов GitHub работает без персональных флагов, а не с общеизвестными ключами. Задан только один — API не стартует. **После того как преподаватели выдали персональные флаги, ключи не меняются**: смена первого меняет все ключи стендов, смена второго делает секреты работ нечитаемыми. Подробно — `backend/docs/PERSONAL_FLAGS.md`.

### Почта

| Переменная | В приложении | Prod | По умолчанию | Назначение |
|---|---|---|---|---|
| `SMTP_ENABLED` | `SmtpOptions__Enabled` | нет | `false` | включить отправку |
| `SMTP_HOST`, `SMTP_PORT`, `SMTP_SECURITY` | `SmtpOptions__Host`, `__Port`, `__Security` | при почте | `smtp.gmail.com`, `587`, `StartTls` | SMTP-сервер (`None` для Mailpit) |
| `SMTP_USERNAME`, `SMTP_PASSWORD` | `SmtpOptions__Username`, `__Password` | при почте | пусто | учётная запись; для Gmail — пароль приложения |
| `SMTP_FROM_ADDRESS`, `SMTP_FROM_NAME` | `SmtpOptions__FromAddress`, `__FromName` | при почте | пусто, `CyberBackup` | отправитель |
| `SMTP_TIMEOUT_SECONDS` | `SmtpOptions__TimeoutSeconds` | нет | `30` | таймаут SMTP |
| `PUBLIC_APP_URL` | `AccountEmailOptions__PublicAppUrl` | при почте | prod: `CYBER_CORS_ORIGIN`; dev: `DEV_FRONTEND_ORIGIN` | публичный HTTPS-адрес фронта для ссылок в письмах. В Production с почтой API не стартует, если адрес локальный или не HTTPS |
| `EMAIL_OUTBOX_KEY` | `EmailOutboxOptions__BodyEncryptionKey` | при почте | prod: пусто; dev: не задана — dev-значение, задана пустой — тела не шифруются | AES-256-GCM для тел писем в очереди, Base64 32 байт. В Production с почтой без ключа API не стартует; после смены ключа письма, ещё стоящие в очереди, не отправятся |

### Только dev-compose

| Переменная | По умолчанию | Назначение |
|---|---|---|
| `BUILD_CONFIGURATION` | `Debug` (prod — `Release`) | конфигурация сборки API |
| `DEV_BIND_IP` | `127.0.0.1` | адрес публикации API и фронта (`0.0.0.0` — доступ с других машин) |
| `DEV_INTERNAL_BIND_IP` | `127.0.0.1` | адрес публикации PostgreSQL и MinIO, независимо от `DEV_BIND_IP` |
| `DEV_BACKEND_PORT`, `DEV_FRONTEND_PORT`, `DEV_POSTGRES_PORT`, `DEV_MINIO_API_PORT`, `DEV_MINIO_CONSOLE_PORT` | `5000`, `5173`, `5432`, `9000`, `9001` | порты |
| `DEV_API_BASE_URL`, `DEV_FRONTEND_ORIGIN` | `http://localhost:<порт>` | адреса API и фронта в браузере; для доступа с другого компьютера задаются оба |
| `COMPOSE_PROFILES`, `DEV_MAILPIT_SMTP_PORT`, `DEV_MAILPIT_UI_PORT` | профиль не включён; `1025`, `8025` | Mailpit для локальной почты (`COMPOSE_PROFILES=mail`) |
| `MINIO_IMAGE`, `MAILPIT_IMAGE` | `cyberbackup-minio:local`, `axllent/mailpit:v1.24` | образы; `MINIO_IMAGE` подставляет `deploy-dev.yml` |

### Наблюдаемость

| Переменная | В приложении | Prod | По умолчанию | Назначение |
|---|---|---|---|---|
| `OBSERVABILITY_ENABLED` | `ObservabilityOptions__Enabled` | нет | `false` | экспорт трасс, метрик и журналов в OTLP. Оверлей `docker-compose.observability.yml` включает его сам |
| `OBSERVABILITY_OTLP_ENDPOINT` | `ObservabilityOptions__OtlpEndpoint` | нет | `http://otel-collector:4317` | адрес коллектора; без оверлея — адрес внешнего коллектора |
| `OBS_TRACE_SAMPLE_RATIO` | `ObservabilityOptions__TraceSampleRatio` | нет | `1.0` | доля записываемых трасс (0..1) |
| `GRAFANA_ADMIN_PASSWORD`, `GRAFANA_ANONYMOUS_VIEWER`, `OBS_*_PORT` | только оверлей | нет | `admin`, `false`, стандартные порты на `127.0.0.1` | Grafana и порты контура. **На стенде пароль Grafana обязательно задать** |

Остальные `ObservabilityOptions__*` (`ServiceName`=`cyberbackup-api`, `Environment`, `ExportLogs`=`true`, `MetricExportIntervalSeconds`=`15`, `HealthPublishIntervalSeconds`=`15`) в compose не проброшены. Оверлей применим и к prod-compose:

```bash
docker compose -p cyberbackup-prod --env-file deploy/.env.production.local \
  -f deploy/docker-compose.prod.yml -f deploy/docker-compose.observability.yml up --build -d --wait
```

В prod блок `frontend` оверлея ничего не меняет: фронт собран в статику, а `VITE_APP_VERSION` и `VITE_TELEMETRY_*` — аргументы сборки; телеметрия браузера работает со значениями по умолчанию из кода. Проверка `docker compose ... config` для обеих пар файлов — в задании `Compose config` (`ci.yml`). Подробно — `backend/docs/OBSERVABILITY.md`.

### Опции без переменных в compose

Эти секции читаются приложением, но в compose не проброшены. Чтобы изменить, добавьте строку в `environment` сервиса `backend` через свой override-файл (`-f deploy/docker-compose.prod.yml -f deploy/docker-compose.override.local.yml`, файл не коммитится) или в compose через PR:

| Секция | Параметры и значения по умолчанию |
|---|---|
| `FlagAttemptOptions` | `MaxFailedAttempts=10`, `Window=00:15:00` |
| `GradebookExportOptions` | `MaxConcurrentExports=2`, `MaxRows=20000`, `RetryAfterSeconds=10` |
| `EmailOutboxOptions` | `BatchSize=20`, `MaxAttempts=6`, `BaseRetryDelaySeconds=30`, `MaxRetryDelaySeconds=1800`, `LeaseSeconds=120`, `PollIntervalSeconds=5` |
| `AccountEmailOptions` | `PasswordResetLifetimeMinutes=30`, `EmailConfirmationLifetimeHours=48`, `PasswordResetRequestsPerAddressPerHour=3`, `PasswordResetRequestsPerIpPerHour=20`, `LinkChecksPerIpPerHour=60`, `ConfirmationResendsPerUserPerHour=3` |
| `AuthHousekeepingOptions` | `IntervalMinutes=60`, `BatchSize=1000`, `MaxBatchesPerRun=50`, `ExpiredTokenRetentionHours=24`, `EmailRetentionDays=30` |

## Production: первый запуск

```bash
cp deploy/.env.prod.example deploy/.env.production.local
# заполнить: пароли (openssl rand -base64 32), адреса HTTPS, JWT_SIGNING_KEY, PASSWORD_HASH_PEPPER,
# при почте — SMTP_*, PUBLIC_APP_URL, EMAIL_OUTBOX_KEY; при персональных флагах — оба PERSONAL_FLAG_*
chmod 600 deploy/.env.production.local
docker compose -p cyberbackup-prod --env-file deploy/.env.production.local -f deploy/docker-compose.prod.yml up --build -d --wait
```

Для публичной установки нужен внешний HTTPS-прокси перед фронтом с проксированием WebSocket для `/notification-hub`. Если API открыт через адрес фронта (nginx проксирует `/public/`), можно задать `VITE_API_BASE_URL` = адрес фронта и `AUTH_COOKIE_SAMESITE=Lax`. Если установка уже работала на внешних томах — добавьте `-f deploy/docker-compose.existing-volumes.yml` и `POSTGRES_VOLUME_NAME`/`MINIO_VOLUME_NAME` во **все** команды.

## Почта через Gmail

Отправка выключена, пока не задан SMTP. Для Gmail включите двухэтапную аутентификацию и создайте [пароль приложения](https://support.google.com/mail/answer/185833?hl=ru); используйте его без пробелов. Для dev-стенда в GitHub → Settings → Environments → `dev`: Variables `SMTP_ENABLED=true`, `SMTP_USERNAME` (полный адрес Gmail), при необходимости `SMTP_FROM_ADDRESS`; Secret `SMTP_PASSWORD`. Остальное по умолчанию: `smtp.gmail.com:587`, `StartTls`, отправитель `CyberBackup`. Для prod — те же поля в env-файле плюс `PUBLIC_APP_URL` и `EMAIL_OUTBOX_KEY`. Пароль в репозиторий не добавляется.

Проверка после выкладки — тестовое письмо от суперадминистратора:

```http
POST /public/api/v1/admin/mail/test
Authorization: Bearer <accessToken суперадминистратора>
Content-Type: application/json

{"to":"test-recipient@example.com"}
```

200 `accepted` значит, что SMTP-сервер принял письмо (доставку во «Входящие» проверьте у получателя, в том числе «Спам»); 503 — почта выключена, 502 — ошибка SMTP. Автоматически при выкладке письма не отправляются.

## Dev-выкладка через GitHub Actions

```mermaid
flowchart LR
    M[push в main<br/>или запуск вручную] --> CI[ci.yml:<br/>Backend, Frontend, Compose]
    CI --> E[env-файл из окружения<br/>GitHub dev]
    E --> MI[MinIO: собрать на раннере,<br/>если такого образа нет на сервере]
    MI --> SSH[SSH: git checkout SHA,<br/>build backend frontend,<br/>up --no-build -d --wait]
    SSH --> SM[смоук снаружи:<br/>/health/ready и фронт]
```

`.github/workflows/deploy-dev.yml`:

- Запуск — push в `main` и `workflow_dispatch`, одновременно идёт одна выкладка (`concurrency: deploy-dev`). Сначала вызывается `ci.yml`; красный CI выкладку не начинает.
- Env-файл собирается из окружения GitHub `dev` и копируется на сервер как `deploy/.env.dev.local` (права 600). Обязательные значения проверяются до подключения к серверу; незаданные **необязательные** настройки не ломают выкладку: вместо них действуют безопасные значения, а в журнал запуска пишется предупреждение `::warning::` с именем переменной (значения не выводятся). Неверный формат заданного ключа (не Base64 нужной длины, только один из двух ключей флагов, `SameSite=None` без `Secure`) останавливает выкладку до обновления стенда — иначе API не стартовал бы.
- Что завести в окружении GitHub `dev` (Settings → Environments → `dev`), см. таблицу ниже.

- На сервере: `git checkout --force --detach <SHA>`, `docker compose -p cyberbackup-dev ... build backend frontend`, `up --no-build -d --wait --wait-timeout 600`, очистка старых образов.
- Смоук: `curl http://<DEV_HOST>:<порт API>/health/ready` и главная фронта, 12 попыток по 5 с. При сбое workflow выводит последние 100 строк журналов.
- `rebuild-dev-frontend.yml` — ручная переустановка зависимостей и пересборка фронта на сервере. `e2e.yml` — Playwright с подменённым API, вручную или по метке `e2e` на PR.

### Что завести в GitHub (окружение `dev`)

| Имя | Тип | Обязательно | Если не задано | Как получить |
|---|---|---|---|---|
| `DEV_HOST`, `DEV_SSH_USER` | Variable | да | выкладка останавливается | у владельца стенда |
| `DEV_SSH_PORT`, `DEV_APP_DIR`, `DEV_BACKEND_PORT`, `DEV_FRONTEND_PORT` | Variable | нет | `22`, `CyberBackup`, `15000`, `5173` | у владельца стенда |
| `DEV_SSH_PRIVATE_KEY`, `DEV_SSH_KNOWN_HOSTS` | Secret | да | выкладка останавливается | ключ деплоя и `ssh-keyscan` сервера |
| `POSTGRES_PASSWORD`, `MINIO_ROOT_USER`, `MINIO_ROOT_PASSWORD`, `JWT_SIGNING_KEY`, `PASSWORD_HASH_PEPPER`, `SUPERADMIN_PASSWORD` | Secret | да | выкладка останавливается | `openssl rand -base64 32`; pepper и пароль БД после первого запуска не менять |
| `SUPERADMIN_EMAIL` | Variable | да | выкладка останавливается | адрес суперадминистратора |
| `SUPERADMIN_FULL_NAME`, `POSTGRES_USER`, `POSTGRES_DB`, `MINIO_BUCKET_NAME` | Variable | нет | `Суперадминистратор`, `postgres`, `cyber-backup-api`, `cyberbackup` | — |
| `PERSONAL_FLAG_STAND_KEY_SECRET`, `PERSONAL_FLAG_SECRET_ENCRYPTION_KEY` | Secret | нет, но нужны для персональных флагов | персональные флаги выключены (предупреждение); работы со статическим флагом работают | по `openssl rand -base64 32` на каждый; задать оба сразу; после выдачи флагов не менять |
| `EMAIL_OUTBOX_KEY` | Secret | нет, но нужен до включения почты | тела писем в очереди не шифруются (предупреждение) | `openssl rand -base64 32` |
| `SMTP_ENABLED`, `SMTP_USERNAME`, `SMTP_FROM_ADDRESS`, `SMTP_HOST`, `SMTP_PORT`, `SMTP_SECURITY`, `SMTP_FROM_NAME`, `SMTP_TIMEOUT_SECONDS` | Variable | нет | почта выключена; `smtp.gmail.com:587`, `StartTls` | см. «Почта через Gmail» |
| `SMTP_PASSWORD` | Secret | при `SMTP_ENABLED=true` | — | пароль приложения Gmail |
| `PUBLIC_APP_URL` | Variable | нет | ссылки в письмах ведут на `http://<DEV_HOST>:<порт фронта>` (предупреждение при включённой почте) | публичный адрес фронта; с HTTPS — `https://…` |
| `AUTH_COOKIE_SECURE`, `AUTH_COOKIE_SAMESITE` | Variable | нет | `false`, `Lax` (стенд по http, D-10) | **после перевода стенда на HTTPS задать `true` и `None`** (или `Lax`, если API открыт через адрес фронта) |
| `TRUSTED_PROXY_NETWORK`, `TRUSTED_PROXY_ADDRESS` | Variable | нет | доверие loopback и сетям Docker | если перед стендом встанет внешний прокси в другой сети |
| `OBSERVABILITY_ENABLED`, `OBSERVABILITY_OTLP_ENDPOINT`, `OBS_TRACE_SAMPLE_RATIO` | Variable | нет | телеметрия выключена | только при внешнем коллекторе: оверлей наблюдаемости `deploy-dev.yml` не запускает |
| `POSTGRES_MAX_CONNECTIONS`, `POSTGRES_MAX_POOL_SIZE`, `POSTGRES_POOL_TIMEOUT_SECONDS`, `POSTGRES_MAX_AUTO_PREPARE` | Variable | нет | `100`, `40`, `15`, `20` | менять по расчёту из `backend/docs/OPTIMIZATION.md` |

Что меняется на уже работающем стенде после первой выкладки с этим workflow: до неё стенд работал с общеизвестными dev-ключами персональных флагов и очереди писем из compose. Без секретов персональные флаги выключатся — работы, созданные в персональном режиме, перестанут принимать флаги, пока ключи не заданы; с новыми ключами у таких работ нужно перевыпустить секрет (`/flag-secret/regenerate`), а студентам выдать новые ключи стендов. Cookie станут `Secure=false` + `SameSite=Lax`, и продление сессии на http заработает (D-10).

## Порядок обновления

1. Убедиться, что CI на выкладываемом SHA зелёный, и записать текущий развёрнутый SHA (`git -C <каталог> rev-parse HEAD` на сервере).
2. Снять резервную копию PostgreSQL и MinIO ([database.md](database.md#резервное-копирование)).
3. Проверить, не появились ли новые переменные: `git diff <старый>..<новый> -- deploy/`. Новые обязательные — добавить в env-файл до запуска.
4. Обновить и поднять:

   ```bash
   git fetch && git checkout --detach <sha>
   docker compose -p cyberbackup-prod --env-file deploy/.env.production.local -f deploy/docker-compose.prod.yml up --build -d --wait
   ```

   На dev то же самое делает `deploy-dev.yml`.
5. Пройти проверки ниже. Записать в журнал SHA, время и результат.

## Проверки после выкладки

| Что | Как | Ожидаемо |
|---|---|---|
| Сервисы | `docker compose ... ps` | все `healthy` |
| Готовность API | `curl -fsS http://127.0.0.1:5000/health/ready` | 200, PostgreSQL и MinIO — Healthy |
| Миграции | `docker compose ... logs backend \| grep -E "миграц"` | «Применение миграций завершено», без ошибок |
| Ошибки при старте | `docker compose ... logs --since 10m backend \| grep -iE "error\|fail"` | пусто |
| Вход и сессия | войти под тестовым студентом, подождать > 15 мин или обновить страницу | сессия продлевается без выхода |
| Ключевой сценарий | студент: открыть работу, сдать флаг, загрузить PDF; преподаватель: открыть отчёт во встроенном просмотре, принять | без ошибок, PDF открывается |
| Почта (если включена) | `POST /public/api/v1/admin/mail/test` от суперадминистратора | 200 `accepted`, письмо пришло |
| Уведомления | преподаватель видит колокольчик после сдачи отчёта | событие пришло без перезагрузки |

## Откат

1. Вернуть прошлый SHA и поднять тем же `up --build -d --wait`. Миграции только добавляют, поэтому прошлый код обычно работает с новой схемой.
2. Если прошлый код несовместим со схемой или данные испорчены — восстановить копию, снятую на шаге 2 обновления ([database.md](database.md#восстановление)).
3. На dev-стенде откат — revert в `main` (новая выкладка пройдёт автоматически) или ручной запуск `deploy-dev.yml` на ветке с нужным состоянием — по согласованию с владельцем стенда.
4. Записать причину и SHA в журнал, завести дефект.

## Известные риски

### AutoMapper 13.0.1 (NU1903)

Проверено на `neo/w-harden` 04.12.2026: `dotnet list package --vulnerable --include-transitive` показывает для `AutoMapper` 13.0.1 (прямая зависимость `backend/Libs/Infrastructure/Infrastructure.AutoMapper`, транзитивно — Api, Application, Infrastructure, тесты) три уязвимости уровня High:

| Advisory | Суть | Исправлено в |
|---|---|---|
| GHSA-rvv3-g6hj-g44x (CVE-2026-32933) | неограниченная рекурсия при отображении глубоко вложенного графа объектов, `StackOverflowException` роняет процесс | 15.1.1, 16.1.1 |
| GHSA-gpwp-5797-mjff | `MaxDepth` не действует для полиморфных и части runtime-отображений | 15.1.4, 16.3.0 |
| GHSA-6vhm-j9h7-f9gh | `MaxDepth` не действует при рекурсии через параметры конструктора (позиционные `record`) | 15.1.4, 16.3.0 |

**Насколько это касается проекта.** Все три — отказ в обслуживании через рекурсивные (самоссылающиеся) типы. В проекте 8 плоских отображений (`Api/Mappings/AuthMapper.cs`, `CalendarEventMapper.cs`, `UserMapper.cs`: запросы входа и регистрации, пользователя, календаря → DTO; `UserModel` и `CalendarEventModel` → ответы); ни один тип не ссылается на себя, вложенность — не больше одного уровня (value objects `Email`, `FullName`, `PhoneNumber`). Тела запросов до отображения разбирает `System.Text.Json` с ограничением глубины 64. Путь атаки из advisories в текущем коде не воспроизводится; риск — если кто-то добавит отображение рекурсивного типа.

**Варианты** (решение — за Матвеем и владельцем репозитория; сейчас ничего не обновлено):

1. **Оставить 13.0.1** и не добавлять отображения рекурсивных типов (правило в ревью). Предупреждение NU1903 остаётся в сборке. Ничего не стоит, риск низкий.
2. **Убрать AutoMapper**: заменить 8 профилей ручными методами `ToDto()`/`ToResponse()` рядом с моделями запросов (5 контроллеров: `AuthController`, `CalendarController`, `UserController`, `UserPasswordController`, `UserProfileController`) и удалить `Infrastructure.AutoMapper`. Оценка — 2–4 часа с тестами контроллеров; минус одна зависимость и предупреждение, отображение проверяется компилятором. Рекомендуемый вариант при следующей работе с этими контроллерами.
3. **Обновить до 15.1.4+ / 16.3.0+** — с версии 15 AutoMapper распространяется по коммерческой лицензии (нужен ключ лицензии; бесплатный community-вариант — по условиям правообладателя, с регистрацией). По решению команды на платную версию не переходим; вариант не рассматривается без отдельного согласования.
4. Заглушить предупреждение (`<NuGetAuditSuppress>` по трём advisories) — только вместе с вариантом 1 и записью причины; скрывает и будущие сведения об этих advisories, поэтому не сделано.

