# Тестирование

Сверено с `neo/plan` @ `1763adb` и `.github/workflows/ci.yml`. Базовая линия на 30.11.2026: бэкенд — 0 ошибок сборки, Tests 182 и Api.Tests 116 зелёные; фронт — 32 файла, 195 тестов; `npx eslint .` — 18 старых ошибок и 1 предупреждение (новых не добавлять). Числа растут с каждой карточкой — сверяйте с последним прогоном CI.

## Виды тестов

| Вид | Где лежит | Чем | Что проверяет | В обязательном CI |
|---|---|---|---|---|
| Модульные и хост-тесты бэкенда | `backend/Apps/CyberBackup/Tests/` | xUnit, ручные фейки (`Tests/Support/Fakes.cs` и соседние), **без Moq** | сервисы, правила, лимиты, шаблоны писем, формула флагов, порядок миграций, конфигурация Production; хост-тесты на Kestrel (`AvatarApiHostTests`, `LoginAttemptsApiTests`) с прод-обработчиком ошибок | да (Backend) |
| API-тесты | `backend/Apps/CyberBackup/Tests/Api.Tests/` | xUnit + TestHost + Moq; `Support/AuthTestHost.cs` с настоящим `StartUp.Configure` и JWT | маршруты: 401, 403, чужой ресурс, валидация, формат ошибок, файлы, роли (`RoleAccessMatrixTests`), DI (`CompositionRootTests`) | да |
| PostgreSQL-тесты | `Api.Tests/*PostgresTests.cs` с атрибутом `[PostgresFact]` | настоящий PostgreSQL, временные схемы (`Support/PostgresTestSchemas.cs`) | SQL, атомарность, индексы и EXPLAIN, `MigrateDown` | да (с `CYBERBACKUP_TEST_POSTGRES`); без строки подключения — пропускаются |
| Консольные проверки | `backend/Tests/*Checks` (`Auth.Session.Checks`, `Laboratory.Flag.Checks`, `Teacher.Analytics.Checks`, `Forum.Checks`, `Performance.Checks`, `Infrastructure.Logging.Checks`) | исполняемые проекты на PostgreSQL, каждая в своей схеме | сессии и ротация, лимит флагов под конкуренцией, аналитика на объёме, форум, планы запросов «было/стало», редакция токенов в журнале | да, шаг «Backend console checks» |
| Покрытие прикладного слоя | `backend/scripts/coverage.sh`, метод — `backend/docs/coverage/README.md` | coverlet + ReportGenerator | строки сборки `Application`, порог 60% | да, артефакт `application-coverage` |
| Тесты фронта | рядом с кодом: `frontend/src/**/*.test.ts(x)` | Vitest + jsdom + Testing Library + MSW | экраны и состояния (загрузка, ошибка, пусто, успех), формы, сессия, разбор ошибок | да (Frontend), с порогами покрытия |
| Проверка типов тестов | `frontend/tsconfig.test.json` | `tsc --noEmit` | типы в тестах | да |
| Сценарии в браузере (моки) | `frontend/e2e/*.e2e.ts`, `frontend/playwright.config.ts` | Playwright, API подменяется в `page.route` (`e2e/support/api.ts`) | вход, сдача отчёта на ПК и телефоне | нет: `e2e.yml` вручную или по метке `e2e` |
| Сценарии на стенде | `frontend/e2e-stand/`, `frontend/playwright.stand.config.ts` **[после интеграции]** | Playwright против настоящего бэкенда | ролевые сценарии, 6 браузеров и устройств, CSP, горизонтальная прокрутка, консоль | нет: вручную на поднятом стенде |
| Нагрузка | `deploy/load/` **[после интеграции]** | k6 в Docker | p95 и ошибки под нагрузкой | нет, см. [operations.md](operations.md#нагрузочные-сценарии) |

## Как запускать

### Бэкенд (в контейнере, локальный .NET не нужен)

```bash
# из корня репозитория; том cyberbackup-nuget кеширует пакеты между запусками
docker run --rm -v "$PWD":/src -v cyberbackup-nuget:/root/.nuget/packages -w /src \
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet test backend/Apps/CyberBackup/CyberBackup.sln -c Release

# один класс или тест
docker run --rm -v "$PWD":/src -v cyberbackup-nuget:/root/.nuget/packages -w /src \
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet test backend/Apps/CyberBackup/CyberBackup.sln -c Release \
  --filter "FullyQualifiedName~FilePreviewTests"
```

Сборка не должна добавлять предупреждений (исходный счёт — 240 на полной пересборке, в основном NuGet NU19xx).

### PostgreSQL-тесты и консольные проверки, как в CI

Имена контейнера и сети уникальны, чтобы не пересечься с чужим стендом; после прогона всё удаляется.

```bash
docker network create cb-test-net
docker run -d --rm --name cb-test-pg --network cb-test-net -e POSTGRES_USER=postgres -e POSTGRES_PASSWORD=postgres \
  -e POSTGRES_DB=cyberbackup_tests postgres:16-alpine
PG="Host=cb-test-pg;Port=5432;Database=cyberbackup_tests;Username=postgres;Password=postgres"

# solution целиком, PostgreSQL-тесты больше не пропускаются
docker run --rm --network cb-test-net -v "$PWD":/src -v cyberbackup-nuget:/root/.nuget/packages -w /src \
  -e "CYBERBACKUP_TEST_POSTGRES=$PG" mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet test backend/Apps/CyberBackup/CyberBackup.sln -c Release

# все консольные проверки по очереди
docker run --rm --network cb-test-net -v "$PWD":/src -v cyberbackup-nuget:/root/.nuget/packages -w /src \
  -e "CYBERBACKUP_TEST_POSTGRES=$PG" mcr.microsoft.com/dotnet/sdk:10.0 \
  sh -c 'for p in backend/Tests/*/; do dotnet run --project "$p" -c Release || exit 1; done'

docker stop cb-test-pg && docker network rm cb-test-net
```

### Покрытие Application

```bash
# сеть и PostgreSQL — как в блоке выше
docker run --rm --network cb-test-net -v "$PWD":/src -v cyberbackup-nuget:/root/.nuget/packages -w /src \
  -e "CYBERBACKUP_TEST_POSTGRES=$PG" -e COVERAGE_MIN_LINES=60 mcr.microsoft.com/dotnet/sdk:10.0 \
  bash backend/scripts/coverage.sh
# отчёт: backend/docs/coverage/report/ (в .gitignore), сводка по пространствам имён — namespaces.md
```

### Интеграционные тесты бэкенда (PostgreSQL + MinIO в контейнерах)

Проект `backend/Apps/CyberBackup/Tests/Integration.Tests` (не входит в solution) поднимает отдельные PostgreSQL и MinIO, применяет штатные миграции и проверяет запись и частичное чтение файла отчёта. Данные во временных файловых системах, порты на хост не публикуются. Так же их запускает CI.

```bash
docker compose -f deploy/docker-compose.test.yml up --build --abort-on-container-exit --exit-code-from tests
docker compose -f deploy/docker-compose.test.yml down -v
```

### Фронтенд

```bash
cd frontend
npm ci --no-audit --no-fund          # один раз или после изменения package-lock.json
npm test                             # все тесты
npm test -- src/pages/LabsPage       # тесты одного каталога
npm run test:watch                   # в режиме наблюдения
npm run test:typecheck
npm run build                        # бюджет бандла — npm run size (scripts/check-bundle-size.mjs)
npx eslint .
npm test -- --coverage --testTimeout=15000   # как в CI; пороги: строки 92, операторы 89, ветви 83, функции 83
```

### Playwright

```bash
cd frontend
npx playwright install chromium      # один раз
npm run test:e2e                     # e2e/ — API подменён, стенд не нужен; Vite поднимается на :4173

# на настоящем стенде [после интеграции]: поднять отдельный проект compose, затем
STAND_APP_URL=http://localhost:15173 STAND_API_URL=http://localhost:15100 STAND_MAILPIT_URL=http://localhost:18025 \
  npx playwright test -c playwright.stand.config.ts --project=roles-chromium --workers=1
```

Стендовые сценарии создают свои данные (global-setup: аккаунты, группа, работы, новость) через API суперадминистратора (`STAND_SUPERADMIN_EMAIL`, `STAND_SUPERADMIN_PASSWORD`, по умолчанию — dev-значения). Запускайте их только на одноразовом локальном стенде. На ноутбуке — по одному проекту браузера за раз (`--project`, `--workers=1`).

## Как писать новый тест

### Бэкенд

- **Правило или сервис без HTTP** → `Tests/<Модуль>Tests.cs` на фейках из `Tests/Support/`. Moq в этом проекте нет — допишите фейк, если его не хватает. Образцы: `FlagAttemptLimiterTests.cs`, `LaboratoryLifecycleServiceTests.cs`, `PersonalFlagFormulaTests.cs`.
- **Новый маршрут** → `Tests/Api.Tests/<Модуль>ApiTests.cs` через `Support/AuthTestHost.cs` (настоящий конвейер `StartUp.Configure`, настоящий JWT, репозитории — Moq). Обязательный минимум: позитивный путь, 401 без токена, 403 чужой роли, 404 на чужой ресурс (IDOR), 400 на невалидные данные, границы лимитов. Образец ролей и чужих ресурсов — `FilePreviewTests.cs`; `LaboratoryService` с Moq — `Support/LaboratoryServiceHarness.cs`.
- **Новый маршрут с ролью** → строка в `Api.Tests/RoleAccessMatrixTests.cs`. **Новая регистрация в DI** — проверит `CompositionRootTests.cs`.
- **Новый SQL, атомарность, конкуренция, индекс** → `[PostgresFact]` в `Api.Tests/<Модуль>PostgresTests.cs` по образцу `LaboratoryCopyArchivePostgresTests.cs` (временная схема, миграции, EXPLAIN, `MigrateDown`) или консольная проверка в `backend/Tests/`.
- **Найденная уязвимость** — сначала падающий тест, потом исправление.

### Фронтенд

- Тест лежит рядом со страницей: `src/pages/<Name>Page/<Name>Page.test.tsx`.
- Глобальных MSW-обработчиков нет, и **любой незамоканный запрос валит тест** (`src/test/setup.ts`). Каждый тест регистрирует свои:

```tsx
// по образцу src/pages/QuestionsPage/QuestionsPage.test.tsx
import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { it, expect } from 'vitest';
import { http, HttpResponse } from 'msw';
import QuestionsPage from './QuestionsPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';

it('показывает ошибку с кодом обращения и повторяет запрос', async () => {
    setSession(); let reads = 0;
    server.use(http.get(`${API}/public/api/v1/questions/my`, () => ++reads === 1
        ? HttpResponse.json({ code: 'server.internal_error', message: 'Внутренняя ошибка сервера', traceId: 'tq' }, { status: 500 })
        : HttpResponse.json([])));
    renderPage(<QuestionsPage />);
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Код обращения: tq');
    await userEvent.setup().click(screen.getByRole('button', { name: 'Повторить' }));
    await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument());
});
```

- Проверяйте состояния экрана: скелетон загрузки, успех, «нет данных», ошибка (400 с `errors` у полей, 401, 403, 404, 429 с `Retry-After`), блокировку кнопки на время запроса. Для телефона — `src/test/helpers/viewport.ts`.
- Файл в `FormData` передавайте двумя аргументами (`append(name, file)`): с третьим аргументом тест зависает под undici + MSW.
- Общие данные — `src/test/fixtures.ts`.

### Playwright

- Моковые сценарии — `frontend/e2e/<сценарий>.e2e.ts`, подмена API — `e2e/support/api.ts`. Мобильный профиль (`mobile-chromium`) сейчас гоняет только `login.e2e.ts`.
- Стендовые — `frontend/e2e-stand/*.stand.ts`, помощники — `e2e-stand/support/stand.ts`. Скриншоты пишутся в `STAND_EVIDENCE_DIR`, в git не попадают.

## Перед PR

Бэкенд — `dotnet test` в контейнере без новых предупреждений; если трогали SQL — PostgreSQL-тесты со строкой подключения. Фронт — `npm test`, `npm run test:typecheck`, `npm run build`, `npx eslint .` без новых ошибок. Полный чек-лист — [contributing.md](contributing.md#чек-лист-pr).
