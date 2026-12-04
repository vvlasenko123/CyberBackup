# Архитектура

Сверено с кодом `neo/plan` @ `1763adb`. Пути бэкенда даны от `backend/Apps/CyberBackup/`, фронта — от `frontend/src/`. Пофайловая карта и таблица потоков по каждому модулю — в [`AGENTS.md`](../../AGENTS.md); здесь — общая картина и решения.

## Компоненты

```mermaid
flowchart LR
    B[Браузер<br/>React 19 + Vite] -- "HTTPS /public/*<br/>JWT (Bearer или cookie)" --> N[nginx фронта<br/>prod]
    N -- "/public/, /notification-hub" --> A[API<br/>ASP.NET Core .NET 10]
    B -. "WebSocket /notification-hub<br/>?access_token=" .-> A
    A -- "Dapper + Npgsql" --> P[(PostgreSQL 16)]
    A -- "Minio SDK 7, один бакет" --> M[(MinIO<br/>сборка из исходников)]
    A -- "SMTP из очереди email_outbox" --> S[SMTP<br/>Gmail / Mailpit]
    A -. "OTLP, если включено" .-> O[OTel Collector →<br/>Prometheus, Tempo, Loki, Grafana]
    ST[Учебный стенд<br/>вне системы] -. "ключ стенда студента,<br/>формула флага" .- B
```

| Компонент | Технологии | Где |
|---|---|---|
| API | .NET 10, ASP.NET Core контроллеры, Dapper + Npgsql, AutoMapper, SignalR, Minio SDK 7, ClosedXML/OpenXML, Serilog | `Api/Program.cs` → `Api/StartUp.cs` |
| Фронтенд | React 19, react-router 7, axios, motion, react-day-picker, docx-preview; свой CSS рядом с компонентом | `main.tsx` → `App.tsx` |
| База | PostgreSQL 16 (`postgres:16-alpine`), миграции — собственный контракт `IDatabaseMigration` | [database.md](database.md) |
| Файлы | MinIO, один бакет `MinioOptions__BucketName`, объекты по префиксам | `backend/Libs/Infrastructure/Infrastucture.S3` (опечатка в имени каталога — так в коде) |
| Почта | SMTP через очередь в БД, фоновая отправка | `Infrastructure/Mail/` |
| Мониторинг | OpenTelemetry (выключен по умолчанию), Serilog в stdout | `Api/Observability/` **[после интеграции]**, [operations.md](operations.md) |
| Деплой | Docker Compose: `postgres`, `minio`, `backend`, `frontend` (+ `mailpit` в профиле `mail`) | `deploy/` |

Внешних интеграций, кроме SMTP, нет. Учебные стенды живут вне системы: NEO Lab хранит ссылку на окружение работы и выдаёт студенту ключ стенда для персонального флага. Интеграция с Proxmox — только исследование, см. [proxmox-integration.md](proxmox-integration.md).

## Слои бэкенда

```mermaid
flowchart TB
    subgraph Api
      C[Controllers<br/>PublicController → префикс /public]
      E[Errors: единый формат ошибок]
      AU[Auth: cookie-фильтр, JWT]
      H[Health, NotificationHub]
    end
    subgraph Application
      SV[Services: Laboratory, Group, Post, Question,<br/>Forum, Profile, Avatar, Analytics, Lifecycle]
      UC[UseCases: пользователи, вход, refresh,<br/>регистрация, восстановление пароля, календарь]
      DTO[DTO, контракты репозиториев модулей]
    end
    subgraph Domain
      D[UserModel и value objects, роли,<br/>enum'ы, IUserRepository и др.]
    end
    subgraph Infrastructure
      R[Repositories: Dapper SQL]
      MG[Migrations]
      ML[Mail, Auth: JWT, bcrypt, refresh]
      W[Фоновые задачи: EmailOutboxWorker,<br/>AuthHousekeepingWorker, сид суперадмина]
    end
    Api --> Application --> Domain
    Infrastructure --> Application
    Infrastructure --> Domain
```

- **Api** — контроллеры, модели запросов и ответов, обработка ошибок, cookie, health, хаб. Контроллер наследует `PublicController`, и соглашение добавляет префикс `public`: `[Route("api/v1/user/me")]` → `/public/api/v1/user/me`. `InternalController` даёт префикс `internal` и в Production всегда 404.
- **Application** — бизнес-логика. Два стиля, как исторически сложилось: пользователи, вход, refresh, регистрация, восстановление пароля и календарь идут через `*UseCaseManager`; лабораторные, отчёты, ведомость, группы, новости, вопросы, форум, профиль, аватар, аналитика — через сервисы. Новый код пишите так же, как соседний модуль.
- **Domain** — модели и интерфейсы части репозиториев (`Domain/Repositories/`). Интерфейсы репозиториев модулей лежат в `Application/Abstractions/Services/<Модуль>/Contracts/`.
- **Infrastructure** — SQL (Dapper через `IAsyncDbConnection`, только параметры `@Имя`), MinIO-хранилища, миграции, SMTP, JWT, bcrypt, фоновые задачи.
- **Libs** — общие библиотеки: хостинг, журналы, опции, исключения, база, S3, Swagger, CORS (`Security.Host`), роли (`Security.Auth`) и анализатор `CyberBackup.Analyzer` (CYBER001/002 запрещают настраивать CORS в обход `Security.Host`).
- **DI** — только через `*StartUp.cs`: `Application/ApplicationStartUp.cs`, `Infrastructure/InfrastructureStartUp.cs`, `Api/StartUp.cs`. Опции привязываются к секции с именем класса: `SmtpOptions` → переменные `SmtpOptions__Host` и т. д.

Конвейер запроса (`Api/StartUp.cs`, `Configure`): ForwardedHeaders → обработчик исключений → Routing → CORS → тела для голых статусов → Swagger (только Development) → Authentication → Authorization → RateLimiter → контроллеры, `/health/*`, `/notification-hub`.

## Модули и данные

| Модуль | Сервис | Основные таблицы | Страницы фронта |
|---|---|---|---|
| Вход и сессии | `LoginUseCaseManager`, `RefreshSessionUseCaseManager`, `PasswordAttemptLimiter` | `users`, `refresh_tokens`, `login_attempts` | `LoginPage`, `ChangePasswordPage` |
| Восстановление пароля, подтверждение адреса | `PasswordRecoveryUseCaseManager`, `EmailConfirmationUseCaseManager`, `RequestRateLimiter` | `user_action_tokens`, `email_outbox`, `rate_limit_counters` | `pages/PasswordRecovery/*` |
| Пользователи (админ) | `Create/Update/Delete/GetUserUseCaseManager`, `BulkImportStudentsUseCaseManager` | `users` | `UsersPage` |
| Профиль, аватар | `UserProfileService`, `UserAvatarService` | `users` (+ объект в MinIO) | `ProfilePage` |
| Группы | `GroupService` | `groups`, `user_groups`, `teacher_groups` | `GroupsPage`, `GroupDetailPage` |
| Лабораторные, подсказки, флаги | `LaboratoryService`, `PersonalFlagService`, `FlagAttemptLimiter` | `laboratory_works`, `laboratory_hints`, `laboratory_groups`, `laboratory_progress`, `student_laboratory_hints`, `laboratory_flag_attempts` | `LabsPage`, `LabDetailPage`, `LabCreatePage`, `LabEditPage` |
| Копирование и архив | `LaboratoryLifecycleService` | `laboratory_works` (`archived_at_utc`, `source_laboratory_id`), `laboratory_copy_operations` | `TeacherLabsPanel`, `features/labLifecycle` |
| Отчёты | `LaboratoryService` | `laboratory_reports`, `laboratory_report_versions` (+ объекты в MinIO) | `LabReportPage`, `TeacherReportDetailPage` |
| Ведомость | `LaboratoryService`, `GradebookExportService` | `student_gradebook_records` | `StatementPage` |
| Аналитика группы | `GroupAnalyticsService` | чтение по отчётам, попыткам, ведомости | `AnalyticsPage` |
| Новости | `PostService` | `posts` | `DashboardPage` |
| Вопросы преподавателю | `QuestionService` | `questions`, `question_replies`, `question_attachments`, `question_message_requests` | `QuestionsPage`, `QuestionCreatePage`, `QuestionDetailPage` |
| Форум | `ForumService` | `forum_topics`, `forum_replies` | `ForumPage`, `ForumTopicPage`, `ForumCreatePage` |
| Календарь и уведомления | `CalendarEventService`, `CalendarNotificationHostedService`, `SignalRNotificationPushService` | `calendar_events`, `notifications` | `CalendarPage`, колокольчик в шапке |

### Пример потока: сдача и проверка отчёта

```mermaid
sequenceDiagram
    actor S as Студент
    participant F as LabReportPage
    participant API as LaboratoriesController
    participant LS as LaboratoryService
    participant MI as MinIO
    participant DB as PostgreSQL
    actor T as Преподаватель
    S->>F: выбирает PDF/DOCX ≤ 10 МБ
    F->>API: POST /public/api/v1/laboratories/{id}/reports (multipart)
    API->>LS: UploadReportAsync
    LS->>DB: доступ к работе, состояние отчёта (можно ли сдавать)
    LS->>LS: тип по сигнатуре (FileSignatures), безопасное имя
    LS->>MI: PutObject laboratory-reports/...
    LS->>DB: новая версия + статус Submitted
    alt запись в БД не удалась
        LS->>MI: удалить объект (компенсация)
    end
    LS-->>T: уведомление (SignalR + notifications)
    T->>API: GET /public/api/v1/teacher/reports/{id}/versions/{v}/file?inline=true
    T->>API: POST /public/api/v1/teacher/reports/{id}/review
```

Остальные потоки устроены так же: контроллер → сервис (права и правила) → репозиторий (SQL с проверкой владения) → таблица; страница фронта вызывает маршрут через `utils/axiosInstance.ts`.

## Роли и проверка прав

| Роль | Число в `UserRole` | Строка в JWT (`role`) | Что может |
|---|---|---|---|
| Студент | 0 | `student` | свои работы, флаги, отчёты, ведомость, вопросы, форум, профиль |
| Преподаватель | 1 | `teacher` | свои работы и работы своих групп, проверка отчётов, ведомость, аналитика своих групп, ответы на вопросы, модерация форума, новости, календарь |
| Администратор | 2 | `admin` | пользователи, импорт, группы, всё преподавательское по API (обход владения `@IsAdmin`), аналитика любых групп |
| Суперадминистратор | 3 | `superadmin` | всё, что администратор, плюс управление администраторами, тестовое письмо, служебные маршруты миграций (если включены) |

Права проверяются на двух уровнях:

1. **Роль** — `[Authorize(Roles = ...)]` на контроллере или методе (`Libs/Security/Security.Auth/Admin/Constants/AuthRoleNames.cs`). Нет роли — 403 `access.forbidden`, нет токена — 401 `auth.required`. Матрица ролей по маршрутам закреплена тестом `Tests/Api.Tests/RoleAccessMatrixTests.cs`.
2. **Владение** — в SQL репозитория. Студент видит работу, только если она открыта его группе (`CanAccessLaboratoryAsync`), и только свои отчёты. Преподаватель — свои работы (`laboratory_works.created_by_teacher_id`) и группы из `teacher_groups`. Администратор обходит проверку параметром `@IsAdmin`. Чужой ресурс отвечает **404** (`laboratory.not_found`, `group.not_found`), чтобы не раскрывать его существование. Выбор чужой группы при создании работы — 403 `laboratory.groups_forbidden`.

На фронте `ProtectedRoute allowedRoles` скрывает экраны (`App.tsx`), но решение всегда за бэкендом. Суперадминистратор на фронте хранится как `admin`. На телефоне `DeviceGate` пускает только на экраны из `utils/mobileReady.ts`: студенту доступен полный путь «список работ → работа → сдача отчёта», преподавателю и администратору экраны работ показываются как «только для компьютера».

## Сессии и ротация токенов

```mermaid
sequenceDiagram
    participant B as Браузер
    participant API as AuthController
    participant DB as refresh_tokens
    B->>API: POST /public/auth/login {email, password}
    API->>DB: новый refresh (SHA-256 хэш, 7 дней), sid
    API-->>B: {accessToken, expiresAt, mustChangePassword} + cookie access_token, refresh_token (HttpOnly)
    Note over B: access-токен живёт 15 мин
    B->>API: POST /public/auth/refresh (cookie, под Web Lock — одна вкладка)
    API->>DB: одним SQL: отозвать предъявленный, выдать новый в той же сессии
    API-->>B: новый accessToken + новые cookie
    B->>API: повтор уже обменянного refresh
    API->>DB: отозвать все токены пользователя
    API-->>B: 401 auth.session_expired → /login?next=…&reason=session_expired
```

- Access-токен: JWT HS256, 15 минут (`JwtOptions`), читается из `Authorization: Bearer`, иначе из cookie `access_token`, для хаба — из `?access_token=`.
- Refresh-токен: одноразовый, хранится только SHA-256 хэшем (`RefreshTokenRepository.RotateAsync`). Повтор старого токена считается кражей и гасит все сессии пользователя.
- Массовый отзыв: смена пароля (кроме текущей сессии), блокировка или сброс пароля администратором, удаление пользователя, сброс пароля по ссылке. Выход гасит текущую сессию.
- Cookie: `HttpOnly`; `Secure` и `SameSite` — из `AuthCookieOptions` (по умолчанию `Secure` + `None`). Ослабить до `Secure=false` + `Lax` можно только в Development.
- Защита от перебора: `PasswordAttemptLimiter` + таблица `login_attempts`, ответ 401 с `remainingAttempts`, после серии — 429 `auth.rate_limited` с `Retry-After`.
- Фронт (`features/auth/session.ts`, `utils/axiosInstance.ts`): перед запросом продлевает истёкшую сессию, на 401 повторяет запрос один раз, при `mustChangePassword` уводит на `/change-password`.

## Файлы и MinIO

- Один бакет, хранилища с префиксами: `LaboratoryReportFileStorage` (`laboratory-reports/`), `QuestionAttachmentStorage`, `UserAvatarStorage`.
- Тип файла определяется по содержимому (`Application/Abstractions/Services/Files/FileSignatures.cs`: PDF, DOCX, JPEG, PNG, GIF), MIME берётся из таблицы, не от клиента. Отображаемое имя очищается (`SafeFileName`: без пути, управляющих и bidi-символов, ≤ 255).
- Лимиты: тело запроса по умолчанию 1 МБ (Kestrel); отчёт ≤ 10 МБ (запрос 11 МБ), вложения вопросов до 5 файлов по 10 МБ (запрос 53 МБ), аватар ≤ 1 МБ (запрос 2 МБ), JPEG/PNG/WebP, 64–4096 px.
- Выдача — потоком через `this.ProtectedFile(...)` (`Api/Extensions/FileResponseExtensions.cs`): `X-Content-Type-Options: nosniff`, inline только для PDF и картинок, `ETag` по ID версии и `private, no-cache`. Контракт — [`backend/docs/FILE_PREVIEW.md`](../../backend/docs/FILE_PREVIEW.md).
- Сначала проверяется состояние (можно ли сдавать), потом пишется объект; при сбое записи в БД объект удаляется.
- Известная особенность: MinIO `RELEASE.2025-10-15` отвечает 206 на `HEAD` с `Range`, из-за чего просмотр файла падал с 500 (D-01). Исправление — в ветке `neo/w-smoke` (`471fdde`), до слияния просмотр PDF на настоящем MinIO нужно проверять отдельно **[после интеграции]**.

## Уведомления (SignalR)

- Хаб `NotificationHub` на `/notification-hub` (без префикса `/public`), `[Authorize]`, пользователь определяется по `sub` (`JwtSubUserIdProvider`). Сервер шлёт событие `NotificationReceived`.
- История и отметка «прочитано» — `GET /public/api/v1/notifications`, `POST .../read-all`, таблица `notifications`.
- Источники (сервисы, которые пишут в `notifications` и шлют push): `LaboratoryService` (отчёты, сдача чужого флага), `LaboratoryLifecycleService`, `QuestionService`, `ForumService`, `CalendarEventService` и напоминания `CalendarNotificationHostedService`. Рассылка группе идёт одной пачкой.
- Фронт (`features/notifications/useNotifications.ts`) подключается сырым WebSocket с рукопожатием SignalR, без клиентской библиотеки. Уведомление приходит, только пока открыта вкладка; в nginx журнал для хаба отключён, потому что токен передаётся в строке запроса.

## Почта и очередь писем (outbox)

```mermaid
flowchart LR
    U[Сценарий: регистрация, создание пользователя,<br/>смена адреса, восстановление пароля] -- "в той же транзакции" --> Q[(email_outbox<br/>тело зашифровано AES-256-GCM)]
    Q --> W[EmailOutboxWorker<br/>опрос каждые 5 с]
    W -- "пачка FOR UPDATE SKIP LOCKED,<br/>аренда 120 с" --> P[EmailOutboxProcessor]
    P --> SMTP[SmtpEmailSender]
    P -- "ошибка: повтор с экспоненциальной<br/>задержкой 30 с … 30 мин, до 6 попыток" --> Q
    P -- "успех: тело стирается" --> Q
```

- Письма не отправляются в запросе пользователя: запрос только ставит письмо в очередь. Отправляет фоновая задача, несколько экземпляров API не мешают друг другу (`SKIP LOCKED` и аренда).
- Тело письма с одноразовой ссылкой хранится зашифрованным (`EmailOutboxOptions__BodyEncryptionKey`, переменная `EMAIL_OUTBOX_KEY`) и стирается после отправки. В журнал попадает маскированный адрес (`EmailMasking`).
- Ссылки строятся из `AccountEmailOptions__PublicAppUrl`, никогда из заголовка `Host`; токен — во фрагменте `#token=`, в БД — только SHA-256. Сброс пароля живёт 30 минут, подтверждение адреса — 48 часов.
- Лимиты в `rate_limit_counters` (общие для всех экземпляров): 3 запроса восстановления в час на адрес и 20 на IP, 60 проверок ссылок в час на IP, 3 повторных письма подтверждения в час.
- `AuthHousekeepingWorker` раз в час пачками чистит истёкшие refresh-токены, ссылки, отправленные письма старше 30 дней и счётчики.
- В Production с `SMTP_ENABLED=true` API не стартует без ключа очереди и с локальным или не-HTTPS `PublicAppUrl` (`AccountEmailProductionValidator`, `EmailOutboxProductionValidator`).

## Персональные флаги

- У работы режим `flagMode`: 0 — общий флаг (сервер хранит SHA-256), 1 — персональный.
- Персональный флаг: `stand_key = HMAC(server_key, "<labId>:<studentId>")`, флаг = шаблон (`NEO{%s}`) с первыми 16 hex-символами `HMAC(lab_secret, stand_key)`. Студент видит свой ключ стенда на странице работы, стенд считает флаг по той же формуле.
- Секрет работы хранится зашифрованным AES-256-GCM, его видят автор работы и администратор. Ключи сервера — `PersonalFlagOptions__StandKeySecret` и `PersonalFlagOptions__SecretEncryptionKey`. Если оба пусты, режим выключен. После выдачи флагов ключи не меняют.
- Сдача флага одногруппника отклоняется как неверная, у отчёта появляется отметка «Сдан чужой флаг», автор получает уведомление.
- Полное описание, эталон на Python и тестовые векторы — [`backend/docs/PERSONAL_FLAGS.md`](../../backend/docs/PERSONAL_FLAGS.md).

## Лимиты и защита

| Что | Лимит | Где задаётся |
|---|---|---|
| Неверные флаги | 10 за 15 минут на работу и студента, дальше 429 `laboratory_flag.attempts_exceeded` + `Retry-After` | `FlagAttemptOptions` (`MaxFailedAttempts`, `Window`) |
| Пароль при входе и смене | блокировка после серии ошибок, 429 `auth.rate_limited` | `PasswordAttemptLimiter`, `login_attempts` |
| Саморегистрация | 10 запросов за 10 минут на IP | `RateLimitingExtensions.cs` (`auth-register`) |
| Форум | 5 тем за 10 минут, 20 ответов за 5 минут на пользователя | `RateLimitingExtensions.cs` (`forum-topic`, `forum-reply`) |
| Восстановление пароля и ссылки | см. «Почта» выше | `AccountEmailOptions` |
| Выгрузка ведомости xlsx | 2 одновременно на экземпляр, до 20 000 строк | `GradebookExportOptions` |
| Списки | страница по умолчанию 20, не больше 100 строк | `Application/DTO/PageQuery.cs` |
| Повтор операций | `Idempotency-Key` у сообщений в вопросах и копирования работ (24 ч) | `question_message_requests`, `laboratory_copy_operations` |
| Адрес клиента за прокси | `X-Forwarded-For` принимается только от доверенных сетей (по умолчанию loopback и `172.16.0.0/12`), доверие `0.0.0.0/0` отклоняется при старте | `TrustedProxyOptions` |

## Ошибки

Любая ошибка API возвращает `{ "code", "message", "traceId" }`; у ошибок валидации ещё `errors`, у лимитов — `remainingAttempts`, `retryAfterSeconds`, `unlockAtUtc` и заголовок `Retry-After`. Неизвестное исключение — 500 `server.internal_error` без деталей, детали — в журнале с тем же `traceId`. Фронт разбирает ошибки в `utils/apiError.ts` и показывает `components/ErrorBanner` с «Кодом обращения». Каталог кодов — [`backend/docs/API_ERRORS.md`](../../backend/docs/API_ERRORS.md).

## Мониторинг

- Всегда: Serilog в stdout с `traceId`, редакция токенов в журнале, `/health/live` (процесс жив), `/health/ready` и `/health` (PostgreSQL и MinIO).
- После слияния `neo/w-observability` **[после интеграции]**: OpenTelemetry за `ObservabilityOptions__Enabled` (по умолчанию выключено) — трассы, метрики, журналы в OTLP; локальный контур Collector + Prometheus + Tempo + Loki + Grafana (`deploy/docker-compose.observability.yml`), бизнес-метрики (`cyber_flag_submissions_total`, `cyber_report_uploads_total`, `cyber_email_sends_total`, `cyber_email_outbox_queued`), телеметрия фронта (ошибки JS и Web Vitals). Подробно — [operations.md](operations.md) и `backend/docs/OBSERVABILITY.md`.

## Фронтенд

- Маршруты — `App.tsx`; почти все экраны, кроме входа, смены пароля, главной и списка работ, грузятся лениво через `React.lazy` со скелетоном на время загрузки.
- HTTP — `utils/axiosInstance.ts`: база `VITE_API_BASE_URL`, пути пишутся полностью с `/public/...`, таймаут 30 с, загрузки файлов — 180 с. Вход и refresh — через `fetch` с `credentials: 'include'`.
- Состояние сессии — `localStorage` (токен, срок, `user_id`, `user_role`, `must_change_password`).
- Общие компоненты — `components/` (`Dialog`, `Skeleton`, `ErrorBanner`, `ConnectionToast`, `ReportPreview`, `MultiUserPicker`, `LaboratoryGroups`, `CopyButton`), меню — `components/AppLayout/Sidebar/navigation.ts`.
- В production фронт отдаёт nginx (`frontend/nginx/templates/`): CSP, заголовки безопасности, проксирование `/public/` и `/notification-hub` на API.
