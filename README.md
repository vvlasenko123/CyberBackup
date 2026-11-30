# CyberBackup

## API файлов

[Просмотр файлов в браузере с проверкой доступа](backend/docs/FILE_PREVIEW.md): маршруты, параметр `inline`, ответы и тесты.

## Сборка окружения

Проект поддерживает два режима сборки:

* `Debug` — для разработки
* `Release` — для production

### Настройка

Для запуска нужен Docker Compose v2.20.2+ с Docker Engine 25+. Compose выбирает режим по файлу окружения. `BUILD_CONFIGURATION` можно переопределить через `--env-file`.

## 🚀 Запуск проекта

### 📦 Development

Запуск всех сервисов с hot reload для frontend:

```bash
docker compose -f deploy/docker-compose.dev.yml up --build -d --wait
```

После запуска:

* Frontend: http://localhost:5173
* CyberBackup API: http://localhost:5000
* Postgres: localhost:5432

`npm ci` выполняется при сборке frontend. После изменения `package-lock.json` повторите `up --build`. Порты и адреса можно задать через `--env-file deploy/.env.dev.local` по примеру `deploy/.env.dev.example`.

MinIO собирается из исходников фиксированного релиза `RELEASE.2025-10-15T17-29-55Z` через `deploy/minio/Dockerfile`: upstream перешёл на [распространение исходников](https://github.com/minio/minio#source-only-distribution), готовый образ `minio/minio:latest` больше не используется. Первая сборка скачивает Go-зависимости и занимает больше времени; последующие используют Docker cache.

---

### 🏭 Production

Скопируйте `deploy/.env.prod.example` в `deploy/.env.production.local`, задайте адреса и замените заглушки в секретах. Для обновления сохраните действующие секреты и имя Compose-проекта, чтобы использовать существующие тома PostgreSQL и MinIO. Если стенд уже запущен под `cyberbackup-prod`, добавляйте `-p cyberbackup-prod` во все команды. Перед обновлением проверьте восстановление из резервной копии.

Если установка использует внешние тома, укажите их фактические имена в `POSTGRES_VOLUME_NAME` и `MINIO_VOLUME_NAME` и добавляйте `-f deploy/docker-compose.existing-volumes.yml` после основного файла во всех командах.

```bash
docker compose --env-file deploy/.env.production.local -f deploy/docker-compose.prod.yml up --build -d --wait
```

После запуска:

* Frontend (nginx): http://localhost
* CyberBackup API: http://localhost:5000

Для публичной установки настройте HTTPS и проксирование WebSocket для `/notification-hub`. Задайте адрес frontend в `CYBER_CORS_ORIGIN`, адрес API в `VITE_API_BASE_URL`. Для одновременного запуска dev и prod укажите разные имена через `-p` и непересекающиеся порты через env-файлы.

---

### 🛑 Остановка

```bash
docker compose -f deploy/docker-compose.dev.yml down
```

или для production:

```bash
docker compose --env-file deploy/.env.production.local -f deploy/docker-compose.prod.yml down
```

---

### 🔄 Пересборка

Если нужно пересобрать контейнеры:

```bash
docker compose -f deploy/docker-compose.dev.yml up --build --force-recreate
```

---

### 📌 Примечание

* В development используется `node` контейнер с hot reload
* В production frontend собирается и отдается через `nginx`
* База данных инициализируется автоматически

### Dev-сервер и CI/CD

`.github/workflows/ci.yml` проверяет сборку, тесты frontend, журналирование и конфигурацию Compose. `.github/workflows/deploy-dev.yml` после обновления `main` или ручного запуска прогоняет CI, готовит env-файл на сервере и запускает Compose по SSH с именем `cyberbackup-dev`. Порты API и frontend по умолчанию `15000` и `5173`. PostgreSQL и MinIO доступны только с самого сервера.

В dev-деплое MinIO собирается на GitHub runner с кешем GitHub Actions и передаётся на сервер по SSH в сжатом виде. Тег образа зависит от Dockerfile и архитектуры сервера (`amd64`/`arm64`). Если такой образ уже есть на сервере, сборка и передача пропускаются. Сервер собирает только backend и frontend; локальный `up --build` по-прежнему собирает MinIO самостоятельно.

| Тип | Настройки окружения GitHub `dev` |
| --- | --- |
| Variables | `DEV_HOST`, `DEV_SSH_USER`, `SUPERADMIN_EMAIL` |
| Variables (необязательные) | `DEV_SSH_PORT`, `DEV_APP_DIR`, `DEV_BACKEND_PORT`, `DEV_FRONTEND_PORT`, `SUPERADMIN_FULL_NAME`, `POSTGRES_USER`, `POSTGRES_DB`, `MINIO_BUCKET_NAME` |
| Secrets | `DEV_SSH_PRIVATE_KEY`, `DEV_SSH_KNOWN_HOSTS`, `POSTGRES_PASSWORD`, `MINIO_ROOT_USER`, `MINIO_ROOT_PASSWORD`, `JWT_SIGNING_KEY`, `PASSWORD_HASH_PEPPER`, `SUPERADMIN_PASSWORD` |

Приватный SSH-ключ должен соответствовать ключу в `authorized_keys` на сервере. В `DEV_SSH_KNOWN_HOSTS` укажите проверенный ключ сервера. Используйте независимые пароли, JWT-ключ не короче 32 байт и pepper из 32 случайных байт в Base64. Значения не должны содержать одинарных кавычек и переводов строк.

Состояние на сервере:

```bash
cd ~/CyberBackup
docker compose -p cyberbackup-dev --env-file deploy/.env.dev.local -f deploy/docker-compose.dev.yml ps
docker compose -p cyberbackup-dev --env-file deploy/.env.dev.local -f deploy/docker-compose.dev.yml logs -f backend
```


## Почта через Gmail

Отправка выключена, пока не настроен SMTP. Для Gmail включите [двухэтапную аутентификацию и создайте пароль приложения](https://support.google.com/mail/answer/185833?hl=ru) с именем `CyberBackup`. Используйте выданный пароль приложения без пробелов.

В GitHub → Settings → Environments → `dev` добавьте:

| Тип | Имя | Значение |
| --- | --- | --- |
| Variable | `SMTP_ENABLED` | `true` |
| Variable | `SMTP_USERNAME` | полный адрес Gmail отправителя |
| Variable | `SMTP_FROM_ADDRESS` | тот же адрес Gmail (по умолчанию берётся из `SMTP_USERNAME`) |
| Secret | `SMTP_PASSWORD` | пароль приложения Google |

По умолчанию используются `SMTP_HOST=smtp.gmail.com`, `SMTP_PORT=587`, `SMTP_SECURITY=StartTls`, `SMTP_FROM_NAME=CyberBackup`, `SMTP_TIMEOUT_SECONDS=30`. Эти значения также можно задать как Variables. Workflow записывает настройки в env-файл стенда; Compose передаёт их в `SmtpOptions__*`. Для локального и production-запуска заполните SMTP-поля в env-файле по примеру `deploy/.env.dev.example` или `deploy/.env.prod.example`. Сам пароль в репозиторий не добавляйте.

После нового деплоя выполните под суперадминистратором:

```http
POST /public/api/v1/admin/mail/test
Authorization: Bearer <accessToken суперадминистратора>
Content-Type: application/json

{"to":"test-recipient@example.com"}
```

Endpoint отправляет фиксированное тестовое письмо и возвращает `messageId` со статусом `accepted`, когда SMTP-сервер принял письмо. Проверьте входящие и папку «Спам» у получателя: принятие SMTP-сервером ещё не подтверждает доставку во входящие. При выключенной почте возвращается `503`, при ошибке SMTP — `502`. Письма автоматически при деплое не отправляются.

---

### 📌 Примечание

* В development используется `node` контейнер с hot reload
* В production frontend собирается и отдается через `nginx`
* База данных инициализируется автоматически

### Интеграционные тесты backend

Из корня репозитория запустите:

```sh
docker compose -f deploy/docker-compose.test.yml up --build --abort-on-container-exit --exit-code-from tests
```

Команда поднимает отдельные PostgreSQL и MinIO, дожидается их готовности и возвращает код завершения тестов. Данные хранятся во временных файловых системах, порты на хосте не публикуются. Тест запускает штатные миграции PostgreSQL и проверяет запись и чтение файла отчёта через MinIO.

После прогона удалите тестовые контейнеры и сеть:

```sh
docker compose -f deploy/docker-compose.test.yml down
```
