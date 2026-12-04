# NEO Lab Manager (CyberBackup)

Веб-платформа для лабораторных работ по информационной безопасности. Студент получает работу своей группы, открывает подсказки, сдаёт флаг (общий или персональный) и отчёт в PDF/DOCX, задаёт вопросы преподавателю и обсуждает задачи на форуме — в том числе с телефона. Преподаватель создаёт работы, проверяет отчёты во встроенном просмотрщике, ведёт ведомость, смотрит аналитику группы и переносит работы в новый учебный период. Администратор управляет пользователями (в том числе импортом списков) и группами.

Стек: .NET 10 (ASP.NET Core, Dapper, SignalR) · React 19 + Vite · PostgreSQL 16 · MinIO · Docker Compose · GitHub Actions.

## Быстрый старт

Нужны Docker (Engine 25+, Compose 2.20.2+) и Node.js 20. Локальный .NET не нужен — бэкенд собирается в контейнере.

```bash
git clone <адрес репозитория> CyberBackup && cd CyberBackup
docker compose -f deploy/docker-compose.dev.yml up --build -d --wait     # PostgreSQL, MinIO, API, фронт
open http://localhost:5173                                                # вход: суперадминистратор из SUPERADMIN_* в docker-compose.dev.yml
(cd frontend && npm ci --no-audit --no-fund && npm test)                  # тесты фронта
docker run --rm -v "$PWD":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet test backend/Apps/CyberBackup/CyberBackup.sln -c Release
```

API — http://localhost:5000 (Swagger — `/swagger`), MinIO — http://127.0.0.1:9001. Остановка — `docker compose -f deploy/docker-compose.dev.yml down`. На macOS порт 5000 может быть занят AirPlay: задайте `DEV_BACKEND_PORT=5080`. Почта локально (Mailpit), свои порты и доступ с другого компьютера — через `--env-file deploy/.env.dev.local` по образцу `deploy/.env.dev.example`.

## Документация

| Где | Что |
|---|---|
| [`docs/dev/`](docs/dev/README.md) | Документация команды: подключение новичка, архитектура, API, база и резервные копии, развёртывание и переменные окружения, эксплуатация, тесты, правила PR, руководство пользователя, заключение по Proxmox |
| [`AGENTS.md`](AGENTS.md) | Навигатор по коду: карта каталогов, правила слоёв, таблица «маршрут → сервис → репозиторий → страница → тест», команды, ловушки |
| [`backend/docs/`](backend/docs/) | Каталог ошибок API (`API_ERRORS.md`), выдача файлов (`FILE_PREVIEW.md`), персональные флаги (`PERSONAL_FLAGS.md`), покрытие (`coverage/README.md`) |

Начните с [`docs/dev/onboarding.md`](docs/dev/onboarding.md). Production-развёртывание, все переменные окружения, dev-выкладка и откат — [`docs/dev/deploy.md`](docs/dev/deploy.md). Какие секреты и переменные завести в окружении GitHub `dev` и что будет, если их нет, — [таблица в deploy.md](docs/dev/deploy.md#что-завести-в-github-окружение-dev); обновление сервера с резервной копией и откатом — [`docs/dev/database.md`](docs/dev/database.md#обновление-сервера-проверено-04122026).

## Как участвовать

Работа идёт в ветках задач с PR; коммит начинается с ID задачи (`CB-15: wire profile page to /user/me API`). Перед PR — зелёные `dotnet test` и `npm test`, `npm run test:typecheck`, `npm run build`, `npx eslint .` без новых ошибок. Подробно — [`docs/dev/contributing.md`](docs/dev/contributing.md).
