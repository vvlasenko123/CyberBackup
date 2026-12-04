# Подключение нового участника

Цель: за один вечер поднять приложение у себя, войти под каждой ролью, запустить все проверки, как в CI, и понять, где что лежит. Сверено с `neo/plan` @ `1763adb`.

## 1. Что поставить

| Что | Версия | Зачем |
|---|---|---|
| Git | любая актуальная | клонирование, ветки |
| Docker Engine + Docker Compose v2 | Engine 25+, Compose 2.20.2+ (требование `README.md`; healthcheck `start_interval` в compose) | стенд и сборка бэкенда |
| Node.js | 20 (как в CI и в `frontend/Dockerfile`, `node:20-alpine`) | тесты и сборка фронтенда |
| .NET SDK | **не нужен локально** | бэкенд собирается и тестируется в контейнере `mcr.microsoft.com/dotnet/sdk:10.0` |
| IDE | Rider, VS Code или Visual Studio | для .NET-проекта IDE сама поставит SDK, если захотите отлаживать без контейнера |

Ресурсы: стенд (PostgreSQL, MinIO, API, фронт) занимает 2–3 ГБ памяти. Первая сборка MinIO из исходников скачивает Go-зависимости и идёт дольше, потом работает кеш Docker. На ноутбуке с 16 ГБ не запускайте одновременно стенд, сборку .NET и браузеры Playwright.

## 2. Клонирование и env-файл

```bash
git clone <адрес репозитория> CyberBackup
cd CyberBackup
git switch neo/plan          # рабочая ветка команды; main — то, что развёрнуто на dev
```

Для локального запуска env-файл **не обязателен**: в `deploy/docker-compose.dev.yml` у каждого параметра есть значение по умолчанию для разработки. Если нужна почта (Mailpit), другие порты или доступ с другого компьютера, заведите свой файл:

```bash
cp deploy/.env.dev.example deploy/.env.dev.local   # файл в .gitignore (.env.*.local), не коммитится
```

В `deploy/.env.dev.local` уже включён блок Mailpit (`COMPOSE_PROFILES=mail`, `SMTP_HOST=mailpit`). Секреты в примере закомментированы и для локальной машины не нужны. Реальные пароли, ключи и адреса стенда в репозиторий не добавляйте: в документах и примерах — только заполнители вида `<пароль>`.

## 3. Запуск стенда

```bash
# без env-файла
docker compose -f deploy/docker-compose.dev.yml up --build -d --wait

# с env-файлом (Mailpit, свои порты)
docker compose --env-file deploy/.env.dev.local -f deploy/docker-compose.dev.yml up --build -d --wait
```

`--wait` ждёт healthcheck всех сервисов: PostgreSQL (`pg_isready`), MinIO (`/minio/health/ready`), API (`/health/ready` из `HEALTHCHECK` в `backend/Apps/CyberBackup/Api/Dockerfile`), фронт. При старте API сам применяет миграции (`PostgresOptions__AutoMigration=true`) и создаёт суперадминистратора.

| Сервис | Адрес по умолчанию | Переменная порта |
|---|---|---|
| Фронтенд (Vite, hot reload) | http://localhost:5173 | `DEV_FRONTEND_PORT` |
| API | http://localhost:5000, Swagger — http://localhost:5000/swagger (в Development) | `DEV_BACKEND_PORT` |
| PostgreSQL | `127.0.0.1:5432`, база `cyber-backup-api`, пользователь `postgres` | `DEV_POSTGRES_PORT` |
| MinIO API / консоль | http://127.0.0.1:9000 / http://127.0.0.1:9001 | `DEV_MINIO_API_PORT`, `DEV_MINIO_CONSOLE_PORT` |
| Mailpit (профиль `mail`) | SMTP `127.0.0.1:1025`, письма — http://127.0.0.1:8025 | `DEV_MAILPIT_SMTP_PORT`, `DEV_MAILPIT_UI_PORT` |

Проверка, что всё живо:

```bash
docker compose -f deploy/docker-compose.dev.yml ps
curl -fsS http://localhost:5000/health/ready && echo OK
```

Остановка — `docker compose -f deploy/docker-compose.dev.yml down` (данные остаются в томах `postgres_data` и `minio_data`). Полный сброс базы и файлов — `down -v`: тома удаляются безвозвратно.

## 4. Вход суперадминистратором

Суперадминистратор создаётся при первом старте API из `SuperAdminOptions__*` (`Infrastructure/Seeds/SuperAdminSeedHostedService.cs`). Если пользователь с этой почтой уже есть, сид ничего не делает, поэтому смена `SUPERADMIN_PASSWORD` после первого старта на существующую учётную запись не влияет.

Локально без env-файла действуют значения по умолчанию из `deploy/docker-compose.dev.yml`: почта `superadmin@example.com`, пароль — значение `SUPERADMIN_PASSWORD` по умолчанию в том же файле. Эти значения годятся только для своей машины; на любом общем стенде они задаются секретами.

Откройте http://localhost:5173, войдите. Суперадминистратор на фронте работает как администратор (роль `superadmin` хранится как `admin`, `frontend/src/features/auth/auth.ts`), дополнительно ему доступна тестовая отправка письма через API.

## 5. Тестовые пользователи

**Через интерфейс.** «Пользователи» → «+ Создать пользователя»: ФИО, почта, пароль (8–128 символов), роль. Затем «Группы» → «+ Создать группу» → откройте группу и добавьте студентов и преподавателей. Новый пользователь при первом входе обязан сменить пароль (`mustChangePassword: true`) и получает письмо для подтверждения адреса: с профилем `mail` оно видно в Mailpit.

**Импорт списка.** «Пользователи» → импорт RTF-списка студентов (до 2000 строк, можно сразу указать группу). Временные пароли генерируются сервером и показываются один раз — их можно распечатать или выгрузить в CSV.

**Через API** (удобно для сидов и скриптов):

```bash
API=http://localhost:5000
TOKEN=$(curl -s -X POST "$API/public/auth/login" -H 'Content-Type: application/json' \
  -d '{"email":"superadmin@example.com","password":"<пароль суперадмина>"}' \
  | python3 -c 'import sys,json; print(json.load(sys.stdin)["accessToken"])')

# роль: 0 — студент, 1 — преподаватель, 2 — администратор (числом, см. Domain/User/Enums/UserRole)
curl -s -o /dev/null -w '%{http_code}\n' -X POST "$API/public/api/v1/user/create" \
  -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -d '{"email":"teacher1@example.com","fullName":"Иванов Иван Иванович","password":"<пароль от 8 символов>","role":1}'
# 201 — создан, 409 user.email_taken — почта занята

curl -s -X POST "$API/public/api/v1/admin/groups" -H "Authorization: Bearer $TOKEN" \
  -H 'Content-Type: application/json' -d '{"name":"РИ-101"}'
# {"id":"<guid группы>"}
```

Готовый сид на десятки студентов, группу и работы есть в нагрузочных сценариях: `deploy/load/run.sh seed` **[после интеграции]**, см. [operations.md](operations.md#нагрузочные-сценарии).

## 6. Все проверки, как в CI

CI (`.github/workflows/ci.yml`) состоит из трёх заданий: Backend, Frontend, Compose config. Повторить локально:

```bash
# Backend: сборка и все тесты solution (Tests + Api.Tests) в контейнере
docker run --rm -v "$PWD":/src -v cyberbackup-nuget:/root/.nuget/packages -w /src \
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet test backend/Apps/CyberBackup/CyberBackup.sln -c Release

# Frontend
cd frontend
npm ci --no-audit --no-fund
npm test                                  # Vitest + MSW
npm run test:typecheck
npm run build
npx eslint .                              # в CI не входит; в старом коде есть известные ошибки, новых не добавлять
cd ..

# Compose config
docker compose -f deploy/docker-compose.dev.yml config --quiet
docker compose --env-file deploy/.env.prod.example -f deploy/docker-compose.prod.yml config --quiet
```

Тесты на настоящем PostgreSQL (`[PostgresFact]` в `Api.Tests`, консольные проверки `backend/Tests/*Checks`) и покрытие с порогом 60% описаны в [testing.md](testing.md). Без строки `CYBERBACKUP_TEST_POSTGRES` PostgreSQL-тесты пропускаются, а не падают.

## 7. Где что лежит

- Бэкенд: `backend/Apps/CyberBackup/{Api,Application,Domain,Infrastructure}`, общие библиотеки — `backend/Libs/`. Подробно — [architecture.md](architecture.md) и `AGENTS.md`.
- Фронтенд: `frontend/src/{pages,components,features,utils}`, маршруты — `frontend/src/App.tsx`.
- Деплой: `deploy/` (compose-файлы, примеры env, сборка MinIO), CI/CD — `.github/workflows/`.
- Документация: `docs/dev/` (этот каталог), `backend/docs/`.

## 8. Частые проблемы

| Симптом | Причина | Что сделать |
|---|---|---|
| `bind: address already in use` на 5000 (macOS) | Порт 5000 занят AirPlay Receiver | `DEV_BACKEND_PORT=5080` в env-файле или в команде; фронт возьмёт адрес API сам (`DEV_API_BASE_URL` по умолчанию строится из порта) |
| Порт 5432, 9000 или 5173 занят | Свой PostgreSQL, другой стенд | Поменяйте `DEV_*_PORT`; для второго стенда рядом задайте `-p <имя проекта>` |
| Первая сборка идёт 10+ минут | MinIO собирается из исходников (`deploy/minio/Dockerfile`) | Дождаться; повторные сборки используют кеш |
| Вход проходит, но через 15 минут выкидывает на `/login` | Не сохраняется refresh-cookie: `Secure` + `SameSite=None` по умолчанию. Safari не сохраняет `Secure`-cookie по http, на удалённом http-стенде это касается всех браузеров | Для http-стенда: `AUTH_COOKIE_SECURE=false`, `AUTH_COOKIE_SAMESITE=Lax` (разрешено только в Development, `Api/Auth/AuthCookieOptions.cs`); дефект D-10 |
| В браузере ошибка CORS | Фронт открыт не с того адреса, что в `CyberCorsOptions__Origins__0` | Для доступа с другого компьютера задайте оба: `DEV_FRONTEND_ORIGIN` и `DEV_API_BASE_URL` (см. `.env.dev.example`) |
| Письма не приходят локально | Профиль `mail` не включён или `SMTP_ENABLED=false` | Запуск с `--env-file deploy/.env.dev.local` (там `COMPOSE_PROFILES=mail`), письма — http://127.0.0.1:8025. Письма уходят из очереди фоном раз в несколько секунд |
| API не стартует, в журнале ошибка валидации опций | Неверное значение переменной: ключ не Base64 32 байта, `JwtOptions__SigningKey` короче 32 байт, `TrustedProxyOptions` с `0.0.0.0/0` | `docker compose ... logs backend`, исправить переменную по таблице в [deploy.md](deploy.md) |
| `npm test` падает с «unhandled request» | В тесте нет MSW-обработчика для запроса: глобальных моков нет специально | Добавить `server.use(http.get(...))` в тест, см. [testing.md](testing.md) |
| Тест фронта зависает на загрузке файла | `FormData.append(name, file, filename)` с тремя аргументами зависает под undici + MSW | Передавать файл двумя аргументами |
| После правки `package-lock.json` фронт в контейнере не видит пакет | Зависимости ставятся при сборке образа | `docker compose ... up --build` |

Если инструкция где-то не сработала — поправьте этот файл в своём первом PR.
