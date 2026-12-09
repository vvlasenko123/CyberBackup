# Покрытие прикладного слоя (CB-7)

Требование ТиППИ: не менее 60% прикладного слоя, тесты запускаются автоматически в CI.
Здесь — согласованный показатель, как его снимать и замеры. HTML-отчёт и Cobertura в git не хранятся
(`backend/docs/coverage/{raw,report,backend,.tools}/` в `.gitignore`), в CI они публикуются артефактом `backend-coverage`
(`report/` — Application с порогом, `backend/` — все сборки бэкенда без порога, DOS-39; оба из одного прогона).

## Показатель

**Покрытие строк сборки `Application`**, объединённое по уникальным строкам из обоих тестовых проектов solution
(`Tests` — модульные и хост-тесты на фейках, `Api.Tests` — TestHost с настоящим `StartUp.Configure` и PostgreSQL-тесты).
Покрытие ветвей снимается тем же прогоном и показывается рядом, но порогом не является.

- Сбор: `coverlet.collector` (data collector `XPlat Code Coverage`) в двух тестовых проектах; в продуктовые сборки пакет не попадает.
  Настройки — `backend/Apps/CyberBackup/coverage.runsettings`.
- Объединение: ReportGenerator (`dotnet-reportgenerator-globaltool` 5.5.12, ставится в `--tool-path` на время прогона)
  складывает отчёты обоих проектов по строке файла: строка покрыта, если её выполнил хотя бы один проект, и считается один раз.
  Сумма «по проектам» дала бы 87% и была бы завышена: сами по себе `Tests` покрывают 43.8%, `Api.Tests` — 43.5%.
- Сводка по пространствам имён: `backend/scripts/CoverageSummary.cs` (file-based app .NET 10) из объединённого Cobertura,
  проценты округляются вниз до десятых, как в ReportGenerator.
- PostgreSQL: прогон делается с `CYBERBACKUP_TEST_POSTGRES`, иначе `[PostgresFact]`-тесты пропускаются и их строки не учитываются.
  Консольные проверки `backend/Tests/*Checks` в показатель не входят: это отдельные исполняемые проверки на PostgreSQL,
  они запускаются в CI отдельными шагами.

### Что считается и что исключено

| Включено | Исключено | Почему |
|---|---|---|
| `[Application]*` — сервисы, use case managers, валидаторы (`DTO/User/Validate`), формулы, шаблоны писем, исключения, `ApplicationStartUp` | Сборки `Api`, `Domain`, `Infrastructure`, `Libs/*` | Требование касается прикладного слоя; остальные слои меряются тестами, но в показатель не входят |
| Методы и вычисляемые свойства внутри DTO и опций | Автосвойства (`SkipAutoProps`) | `{ get; set; }` не содержит поведения; считать их — значит мерить, сколько DTO создали контроллеры и репозитории |
| — | Код с `[CompilerGenerated]`, `[GeneratedCode]`, `[ExcludeFromCodeCoverage]`, `[Obsolete]`, файлы из `obj/` | Сгенерированный компилятором код записей (`Equals`, `GetHashCode`, `ToString`, `<Clone>$`) и генераторов |

Исключения не завышают результат: без них на исходном замере получается 66.0% строк (2029 из 3074) и 60.3% ветвей,
с ними — 65.9% (1574 из 2388) и 59.2%. Исключено 686 строк, из них почти все — автосвойства DTO (`DTO/Laboratories` — 319 строк).
Пространство `Application.DTO.*` целиком не исключается, потому что в нём лежит проверка прав на роли `UserRolePermissionValidator`.

## Как снять

Локально (dotnet только в контейнере), из корня репозитория:

```bash
docker network create cov-net
docker run -d --rm --name cov-pg --network cov-net -e POSTGRES_PASSWORD=postgres -e POSTGRES_DB=cyberbackup_tests postgres:16-alpine
docker run --rm --network cov-net -v "$PWD":/src -v cyberbackup-nuget:/root/.nuget/packages -w /src \
  -e "CYBERBACKUP_TEST_POSTGRES=Host=cov-pg;Port=5432;Database=cyberbackup_tests;Username=postgres;Password=postgres" \
  mcr.microsoft.com/dotnet/sdk:10.0 bash backend/scripts/coverage.sh
docker stop cov-pg && docker network rm cov-net
```

Результат: `backend/docs/coverage/report/index.html` (полный HTML), `summary.html`, `Cobertura.xml`, `SummaryGithub.md`,
`namespaces.md` (таблица ниже). `COVERAGE_MIN_LINES=60` делает прогон красным, если покрытие строк ниже порога (так работает CI).

## Замеры

### Исходный — `neo/plan` @ `158e054`, 30.11.2026

Tests 330 и Api.Tests 271 зелёные, PostgreSQL-тесты включены. **Строки 65.9% (1574/2388), ветви 59.2% (587/990)**, методы 70.3%.

| Пространство имён | Строки | % строк | Ветви | % ветвей |
|---|---:|---:|---:|---:|
| `Application` | 0/40 | 0.0% | 0/0 | — |
| `Application.Abstractions.Services` | 2/2 | 100.0% | 0/0 | — |
| `Application.Abstractions.Services.Analytics` | 19/19 | 100.0% | 14/14 | 100.0% |
| `Application.Abstractions.Services.Auth` | 136/148 | 91.8% | 52/78 | 66.6% |
| `Application.Abstractions.Services.Avatars` | 279/304 | 91.7% | 174/198 | 87.8% |
| `Application.Abstractions.Services.Calendar` | 58/148 | 39.1% | 7/36 | 19.4% |
| `Application.Abstractions.Services.Groups` | 0/26 | 0.0% | 0/6 | 0.0% |
| `Application.Abstractions.Services.Laboratories` | 475/838 | 56.6% | 180/310 | 58.0% |
| `Application.Abstractions.Services.Mail` | 165/176 | 93.7% | 36/70 | 51.4% |
| `Application.Abstractions.Services.Posts` | 9/23 | 39.1% | 4/10 | 40.0% |
| `Application.Abstractions.Services.Questions` | 27/174 | 15.5% | 10/104 | 9.6% |
| `Application.Abstractions.Services.User` | 85/98 | 86.7% | 9/12 | 75.0% |
| `Application.Abstractions.Services.UserProfiles` | 66/68 | 97.0% | 40/42 | 95.2% |
| `Application.Abstractions.UseCases.Auth` | 32/32 | 100.0% | 15/16 | 93.7% |
| `Application.Abstractions.UseCases.Auth.PasswordRecovery` | 76/79 | 96.2% | 17/22 | 77.2% |
| `Application.Abstractions.UseCases.Auth.Register` | 30/30 | 100.0% | 2/2 | 100.0% |
| `Application.Abstractions.UseCases.Calendar` | 0/20 | 0.0% | 0/4 | 0.0% |
| `Application.Abstractions.UseCases.User` | 49/78 | 62.8% | 12/20 | 60.0% |
| `Application.DTO.Analytics` | 2/2 | 100.0% | 0/0 | — |
| `Application.DTO.Laboratories` | 4/4 | 100.0% | 2/2 | 100.0% |
| `Application.DTO.User.Validate` | 5/24 | 20.8% | 5/36 | 13.8% |
| `Application.Features.Auth.Login` | 55/55 | 100.0% | 8/8 | 100.0% |
| **Application, всего** | **1574/2388** | **65.9%** | **587/990** | **59.2%** |

Наибольшие пробелы: `LaboratoryService` — 355 непокрытых строк (43.2%), `QuestionService` — 147 (15.0%),
`CalendarEventService` — 89 (0%), `ApplicationStartUp` — 40 (0%), `GroupService` — 25 (0%),
`UserRolePermissionValidator` — 19 (20.8%), `PostService` — 14, `GetCalendarEventsUseCaseManager` — 14,
`UpdateUserUseCaseManager` — 13, `DeleteUserUseCaseManager` — 12.

Порог 60% по строкам исходно выполнен, но с малым запасом и неравномерно: права ролей, группы, проверка и выставление
оценок, вопросы и календарь почти не покрыты. Повторные прогоны расходятся на 1–2 строки (`PasswordRecoveryUseCaseManager`,
ветви зависят от времени в тестах лимитов) — это шум, а не регрессия.

### Повторный — `neo/w-quality` на `neo/plan` @ `89ffd82`, 30.11.2026

За ночь в `neo/plan` влились CB-16/24 (отчёты, вложения), CB-21 (копирование и архив), CB-17 (форум) со своими тестами,
поэтому сравнение «до/после» снято на одной и той же вершине `89ffd82`: «до» — только инструменты подсчёта, «после» — плюс тесты CB-7.
Tests 417 и Api.Tests 511 зелёные, пропущенных нет (PostgreSQL включён).

| Замер | Строки | Ветви |
|---|---:|---:|
| `158e054`, исходный (выше) | 65.9% (1574/2388) | 59.2% (587/990) |
| `89ffd82` без тестов CB-7 | 81.0% (2310/2851) | 74.5% (946/1269) |
| `89ffd82` + тесты CB-7 | **94.2% (2688/2851)** | **87.3% (1109/1269)** |

Что изменили тесты CB-7 (пространства имён, где показатель сдвинулся):

| Пространство имён | Строки до → после | Ветви до → после |
|---|---:|---:|
| `Application` | 0.0% → 100.0% | — → — |
| `Application.Abstractions.Services.Auth` | 91.8% → 94.5% | 66.6% → 75.6% |
| `Application.Abstractions.Services.Calendar` | 39.1% → 97.9% | 19.4% → 91.6% |
| `Application.Abstractions.Services.Groups` | 0.0% → 80.7% | 0.0% → 83.3% |
| `Application.Abstractions.Services.Laboratories` | 81.9% → 95.7% | 78.4% → 93.3% |
| `Application.Abstractions.Services.Mail` | 93.7% → 96.0% | 51.4% → 71.4% |
| `Application.Abstractions.Services.User` | 86.7% → 88.7% | 75.0% → 75.0% |
| `Application.Abstractions.UseCases.Calendar` | 0.0% → 100.0% | 0.0% → 100.0% |
| `Application.Abstractions.UseCases.User` | 62.8% → 94.8% | 60.0% → 90.0% |
| `Application.DTO.User.Validate` | 20.8% → 100.0% | 13.8% → 100.0% |
| **Application, всего** | **81.0% → 94.2%** (2310 → 2688 из 2851) | **74.5% → 87.3%** (946 → 1109 из 1269) |

Полная таблица после изменений:

| Пространство имён | Строки | % строк | Ветви | % ветвей |
|---|---:|---:|---:|---:|
| `Application` | 42/42 | 100.0% | 0/0 | — |
| `Application.Abstractions.Services` | 2/2 | 100.0% | 0/0 | — |
| `Application.Abstractions.Services.Analytics` | 19/19 | 100.0% | 14/14 | 100.0% |
| `Application.Abstractions.Services.Auth` | 140/148 | 94.5% | 59/78 | 75.6% |
| `Application.Abstractions.Services.Avatars` | 279/304 | 91.7% | 174/198 | 87.8% |
| `Application.Abstractions.Services.Calendar` | 145/148 | 97.9% | 33/36 | 91.6% |
| `Application.Abstractions.Services.Files` | 59/60 | 98.3% | 54/65 | 83.0% |
| `Application.Abstractions.Services.Forum` | 119/122 | 97.5% | 64/72 | 88.8% |
| `Application.Abstractions.Services.Groups` | 21/26 | 80.7% | 5/6 | 83.3% |
| `Application.Abstractions.Services.Laboratories` | 1073/1121 | 95.7% | 437/468 | 93.3% |
| `Application.Abstractions.Services.Mail` | 169/176 | 96.0% | 50/70 | 71.4% |
| `Application.Abstractions.Services.Posts` | 18/24 | 75.0% | 6/12 | 50.0% |
| `Application.Abstractions.Services.Questions` | 129/165 | 78.1% | 59/82 | 71.9% |
| `Application.Abstractions.Services.User` | 87/98 | 88.7% | 9/12 | 75.0% |
| `Application.Abstractions.Services.UserProfiles` | 66/68 | 97.0% | 40/42 | 95.2% |
| `Application.Abstractions.UseCases.Auth` | 32/32 | 100.0% | 15/16 | 93.7% |
| `Application.Abstractions.UseCases.Auth.PasswordRecovery` | 76/79 | 96.2% | 17/22 | 77.2% |
| `Application.Abstractions.UseCases.Auth.Register` | 30/30 | 100.0% | 2/2 | 100.0% |
| `Application.Abstractions.UseCases.Calendar` | 20/20 | 100.0% | 4/4 | 100.0% |
| `Application.Abstractions.UseCases.User` | 74/78 | 94.8% | 18/20 | 90.0% |
| `Application.DTO.Analytics` | 2/2 | 100.0% | 0/0 | — |
| `Application.DTO.Forum` | 3/4 | 75.0% | 3/4 | 75.0% |
| `Application.DTO.Laboratories` | 4/4 | 100.0% | 2/2 | 100.0% |
| `Application.DTO.User.Validate` | 24/24 | 100.0% | 36/36 | 100.0% |
| `Application.Features.Auth.Login` | 55/55 | 100.0% | 8/8 | 100.0% |
| **Application, всего** | **2688/2851** | **94.2%** | **1109/1269** | **87.3%** |

Классы с наибольшим числом непокрытых строк:

| Класс | Непокрыто строк | % строк | % ветвей |
|---|---:|---:|---:|
| `Abstractions.Services.Laboratories.LaboratoryService` | 37 | 94.2% | 95.4% |
| `Abstractions.Services.Questions.QuestionService` | 36 | 78.0% | 71.9% |
| `Abstractions.Services.Avatars.AvatarImageProcessor` | 22 | 88.7% | 86.5% |
| `Abstractions.Services.Auth.EmailConfirmationService` | 6 | 71.4% | — |
| `Abstractions.Services.Posts.PostService` | 6 | 75.0% | 50.0% |
| `Abstractions.Services.Groups.GroupService` | 5 | 80.0% | 83.3% |
| `Abstractions.Services.Mail.EmailOutboxProcessor` | 4 | 92.9% | 68.7% |
| `Abstractions.Services.User.GetUserService` | 4 | 33.3% | — |
| `Abstractions.Services.User.UpdateUserService` | 4 | 92.3% | 80.0% |
| `Abstractions.Services.Avatars.UserAvatarService` | 3 | 97.1% | 92.8% |
| `Abstractions.Services.Forum.ForumService` | 3 | 97.1% | 86.6% |
| `Abstractions.Services.Laboratories.LaboratoryFlagHashService` | 3 | 83.3% | 50.0% |

Что осталось непокрытым: `QuestionService` — 36 строк (78.0%: список, создание и закрытие вопроса; сервис меняют
CB-24 и линия производительности, тесты к нему пишутся там), остаток `LaboratoryService` — 37 строк (экспорт ведомости в xlsx — 22, он в зоне линии производительности;
проброс прогресса, рейтинга и списка блоков — 7), `AvatarImageProcessor` — 22 строки (ветви редких форматов), `PostService` — 6.

### Добавленные тесты CB-7

| Файл | Что проверяет |
|---|---|
| `Tests/UserRolePermissionTests.cs` | Матрица прав ролей на создание, изменение и удаление пользователей; суперадмина нельзя тронуть через API; use cases не сохраняют при отказе, запрет удаления себя |
| `Tests/Api.Tests/LaboratoryReportServiceTests.cs` | Сдача отчёта: скрытая работа, срок, пустой, большой и чужой тип файла — отказ до хранилища, поток закрывается; уведомление преподавателей. Проверка: статус, баллы, комментарий до записи, область преподавателя и админа, уведомление студента; доступ студента к своему отчёту и файлам |
| `Tests/Api.Tests/GradebookServiceTests.cs` | Посещаемость в границах, допуск к зачёту с уведомлением, область ведомости по роли |
| `Tests/Api.Tests/LaboratoryAuthoringServiceTests.cs` | 16 правил проверки работы до записи, флаг хранится только хэшем, чужая группа — 403, публикация создаёт новость и уведомления, переход с персонального флага на общий, подсказки только своих работ |
| `Tests/Api.Tests/CalendarAndGroupServiceTests.cs` | Получатели уведомлений о событии по роли автора, сбой уведомления не отменяет событие, видимость и удаление по роли, проверка дат; имя группы и проброс состава |
| `Tests/Api.Tests/RoleAccessMatrixTests.cs` | Настоящий конвейер и JWT: 25 пар «роль — маршрут» получают 403 `access.forbidden`, аноним — 401, разрешённые роли доходят до правил Application |
| `Tests/Api.Tests/CompositionRootTests.cs` | Настоящий `StartUp.ConfigureServices`: каждый сервис и фоновая служба Application создаются, время жизни зависимостей корректно |
| `Tests/Api.Tests/Support/LaboratoryServiceHarness.cs` | Настоящий `LaboratoryService` поверх Moq-хранилищ для тестов выше |

Найдено и закрыто (`EXTRA-SEC`): `POST /public/calendar/event` был доступен студенту (только `[Authorize]` на классе) —
теперь только преподаватель и администраторы, как на экране и у удаления.

## CI (CB-8)

`.github/workflows/ci.yml`, job `Backend`: `Build` (без изменений, после него встаёт шаг интеграционных тестов PR #19) →
`Tests with Application coverage` (`backend/scripts/coverage.sh --no-build` с PostgreSQL-сервисом, порог 60% строк) →
сводка в `$GITHUB_STEP_SUMMARY` и артефакт `application-coverage` (HTML, Cobertura, markdown) → `Backend console checks`
(цикл по всем `backend/Tests/*`, каждая проверка в своей схеме, шаг красный при любом ненулевом коде).
Job `Frontend`: `npm test -- --coverage` с порогами по текущему замеру, округлённому вниз (строки 92, операторы 89, ветви 83,
функции 83; факт на `cbb5d4c` — 92.0/89.2/83.6/83.9, на `158e054` было 90.6/88.1/82.6/82.9), сводка и артефакт `frontend-coverage`. Синтаксис проверен `actionlint` 1.7.7.

## Сценарные тесты Playwright (TST-4)

`frontend/e2e/*.e2e.ts`, запуск `npm run test:e2e` (из `frontend/`; браузер — `npx playwright install chromium`).
Поднимается Vite dev-сервер, API подменяется в браузере (`e2e/support/api.ts`, незамоканный запрос попадает в `unexpected`
и валит тест), стенд и бэкенд не нужны. Сценарии: вход студента до главной (десктоп и Pixel 7), неверный пароль,
сдача отчёта с новой версией в истории, комментарий на доработку, принятие отчёта преподавателем с баллами.
В обязательный CI не входят: workflow `.github/workflows/e2e.yml` — вручную или на PR с меткой `e2e`.
Дальше: прогон против `docker compose -f deploy/docker-compose.dev.yml` с сидом студента и преподавателя
(настоящий вход и MinIO), профили Firefox и WebKit, профиль и форум с телефона.
