# API: обзор по модулям и ролям

Сверено с контроллерами `backend/Apps/CyberBackup/Api/Controllers/` на `neo/plan` @ `1763adb`. Точная схема полей — Swagger стенда в Development: http://localhost:5000/swagger. Коды ошибок — только в каталоге [`backend/docs/API_ERRORS.md`](../../backend/docs/API_ERRORS.md), здесь — по одному-два типовых кода на модуль.

## Общие правила

- **Префикс.** Все маршруты контроллеров начинаются с `/public`: `[Route("api/v1/laboratories")]` → `/public/api/v1/laboratories`. Исключения: хаб `/notification-hub` и проверки `/health`, `/health/live`, `/health/ready`. Служебные `/internal/migrations/*` — только superadmin, только при `PostgresOptions__MigrationEndpointsEnabled=true` и никогда в Production.
- **Аутентификация.** JWT в `Authorization: Bearer <accessToken>` или в HttpOnly-cookie `access_token` (её ставит вход). Хаб принимает токен в `?access_token=`.
- **Роли** в таблицах ниже: **S** — student, **T** — teacher, **A** — admin, **SA** — superadmin, **все** — любой вошедший, **аноним** — без входа. `AdminOrSuperAdmin` в коде = A и SA.
- **JSON** — поля в `camelCase`; enum'ы передаются **числами** (`role: 1`, `status: 4`), строкового конвертера нет.
- **Списки.** Параметры `page` (с 1) и `pageSize` (по умолчанию 20, максимум 100, `Application/DTO/PageQuery.cs`), ответ `{ "items": [...], "totalCount", "page", "pageSize" }`. У `user/get-all` и `admin/groups` без `page`/`pageSize` — прежний ответ массивом (обратная совместимость).
- **Повтор без дублей.** Заголовок `Idempotency-Key` принимают сообщения в вопросах и копирование работ: повтор с тем же ключом не создаёт вторую запись (ключ живёт 24 часа).
- **Файлы** отдаются потоком; `?inline=true` открывает PDF и картинки в браузере, остальное скачивается (`backend/docs/FILE_PREVIEW.md`).
- **Права на ресурс.** Чужая или недоступная работа, отчёт, группа отвечают 404, а не 403.

### Формат ошибки

```json
{
  "code": "laboratory_report.pending_review",
  "message": "Предыдущая версия отчета ожидает проверки",
  "traceId": "4bf92f3577b34da6a3ce929d0e0e4736"
}
```

Дополнительно: `errors: { "поле": ["сообщение"] }` у 400 `request.invalid`; `remainingAttempts`, `retryAfterSeconds`, `unlockAtUtc` и заголовок `Retry-After` у лимитов попыток. Общие коды: 401 `auth.required`, 403 `access.forbidden`, 404 `resource.not_found`, 413 `request.too_large`, 429 `request.rate_limited`, 500 `server.internal_error`. `traceId` — ключ для поиска в журнале, см. [operations.md](operations.md).

## Вход, сессии, пароль

| Метод и путь | Роль | Что делает |
|---|---|---|
| `POST /public/auth/login` | аноним | Вход: `{email, password}` → `LoginResponse` + cookie `access_token`, `refresh_token` |
| `POST /public/auth/refresh` | аноним (по cookie) | Обмен одноразового refresh-токена на новую пару; отказ — 401 `auth.session_expired` |
| `POST /public/auth/logout` | аноним (по cookie) | Гасит сессию, удаляет cookie; 204 |
| `POST /public/auth/register` | аноним | Саморегистрация студента; всегда 202 `{message}`, 10 запросов за 10 минут с IP |
| `POST /public/user/password/change` | все | Смена пароля; гасит остальные сессии |
| `POST /public/auth/password/forgot` | аноним | Письмо со ссылкой сброса; 202 одинаков для любого адреса |
| `GET /public/auth/password/reset/validate?token=` | аноним | Проверка ссылки до показа формы |
| `POST /public/auth/password/reset` | аноним | Новый пароль по ссылке |
| `POST /public/auth/email/confirm` | аноним | Подтверждение адреса по ссылке |
| `POST /public/auth/email/confirmation/resend` | все | Повторное письмо подтверждения (3 в час) |

```http
POST /public/auth/login
Content-Type: application/json

{"email":"student1@example.com","password":"<пароль>"}
```

```json
HTTP/1.1 200 OK
Set-Cookie: access_token=…; HttpOnly; Secure; SameSite=None
Set-Cookie: refresh_token=…; HttpOnly; Secure; SameSite=None

{"accessToken":"eyJhbGciOiJIUzI1NiIs…","expiresAt":"2026-12-04T10:15:00+00:00","mustChangePassword":false}
```

Неверный пароль — 401 `auth.invalid_credentials` с `remainingAttempts`; после серии ошибок — 429 `auth.rate_limited` с `Retry-After`. Ссылка из письма просрочена — 400 `auth.link_expired`.

## Пользователи и профиль

| Метод и путь | Роль | Что делает |
|---|---|---|
| `POST /public/api/v1/user/create` | A, SA | `{email, fullName, password, role}` → 201; пользователь обязан сменить пароль при первом входе |
| `PUT /public/api/v1/user/update/{id}` | A, SA | Изменить ФИО, почту, роль, активность |
| `DELETE /public/api/v1/user/delete/{id}` | A, SA | Удалить (себя нельзя — 403 `user.self_delete_forbidden`) |
| `GET /public/api/v1/user/get/{id}` | все | Себя — любой; другого — только A, SA |
| `GET /public/api/v1/user/get-all?page&pageSize&search` | A, SA | Список с поиском по ФИО и почте |
| `POST /public/api/v1/user/bulk-import` | A, SA | multipart: `file` (RTF), `groupId` (необязательно); до 2000 строк, временные пароли в ответе |
| `GET`, `PUT /public/api/v1/user/me` | все | Свой профиль; `PUT` — полная замена (не переданное поле очищается), «О себе» ≤ 300 символов |
| `PUT`, `DELETE /public/api/v1/user/me/avatar` | все | Аватар ≤ 1 МБ, JPEG/PNG/WebP, 64–4096 px |
| `GET /public/api/v1/user/{id}/avatar` | все | Картинка аватара |
| `DELETE /public/api/v1/user/{id}/avatar` | A, SA | Удалить чужой аватар |

Администратор не может управлять ролью выше своей и суперадминистратором — 403 `user.role_forbidden`; занятая почта — 409 `user.email_taken`.

## Группы

| Метод и путь | Роль | Что делает |
|---|---|---|
| `GET /public/api/v1/admin/groups?page&pageSize` | A, SA | Список групп |
| `GET /public/api/v1/admin/groups/{groupId}` | A, SA | Группа с составом |
| `POST /public/api/v1/admin/groups` | A, SA | `{name}` → `{id}` |
| `PUT /public/api/v1/admin/groups/{groupId}` | A, SA | Переименовать |
| `DELETE /public/api/v1/admin/groups/{groupId}` | A, SA | Удалить |
| `GET /public/api/v1/admin/groups/ungrouped-students?page&pageSize&search` | A, SA | Студенты без группы |
| `POST`, `DELETE .../admin/groups/{groupId}/students/{userId}`, `POST .../students/bulk` | A, SA | Состав студентов |
| `POST`, `DELETE .../admin/groups/{groupId}/teachers/{userId}`, `POST .../teachers/bulk` | A, SA | Преподаватели группы |
| `GET /public/api/v1/teacher/groups` | T, A, SA | Свои группы преподавателя (для выбора при создании работы) |

## Лабораторные работы (студент)

| Метод и путь | Роль | Что делает |
|---|---|---|
| `GET /public/api/v1/laboratories?block&difficulty&status&search&page&pageSize` | S, T, A, SA | Доступные работы (архивные студенту не показываются) |
| `GET /public/api/v1/laboratories/{laboratoryId}` | S, T, A, SA | Карточка: описание, подсказки, срок, `flagMode`, `flagTemplate`, `standKey` (только своему студенту), `flagAttempts` |
| `POST /public/api/v1/laboratories/{laboratoryId}/hints/{hintId}/open` | S, T, A, SA | Открыть подсказку (может снять баллы) |
| `POST /public/api/v1/laboratories/{laboratoryId}/flag` | S, T, A, SA | Сдать флаг `{flag}` |
| `GET /public/api/v1/laboratories/progress/my` | S, T, A, SA | Свой прогресс |
| `GET /public/api/v1/laboratories/progress/leaderboard` | S, T, A, SA | Рейтинг группы |

```http
POST /public/api/v1/laboratories/{laboratoryId}/flag
Authorization: Bearer <accessToken>
Content-Type: application/json

{"flag":"NEO{1a2b3c4d5e6f7a8b}"}
```

Ответ 200 — `{ isCorrect, message, earnedPoints, status, remainingAttempts, retryAfterSeconds, unlockAtUtc }`; неверный флаг тоже 200 с `isCorrect: false` и остатком попыток. После 10 неверных за 15 минут — 429 `laboratory_flag.attempts_exceeded` с `Retry-After`. Персональный режим не настроен на сервере — 409 `laboratory.personal_flags_unavailable`.

## Отчёты

| Метод и путь | Роль | Что делает |
|---|---|---|
| `POST /public/api/v1/laboratories/{laboratoryId}/reports` | S, T, A, SA | multipart `file`: PDF или DOCX ≤ 10 МБ, новая версия отчёта |
| `GET /public/api/v1/laboratories/{laboratoryId}/reports/my` | S, T, A, SA | Свой отчёт и история версий |
| `GET /public/api/v1/laboratories/{laboratoryId}/reports/my/versions/{versionId}/file?inline=` | S, T, A, SA | Файл своей версии |
| `GET /public/api/v1/teacher/reports?status&laboratoryId&search&groupName&page&pageSize` | T, A, SA | Очередь проверки |
| `GET /public/api/v1/teacher/reports/{reportId}` | T, A, SA | Отчёт, версии, отметка `foreignFlagAttempts` |
| `GET /public/api/v1/teacher/reports/{reportId}/versions/{versionId}/file?inline=` | T, A, SA | Файл версии |
| `POST /public/api/v1/teacher/reports/{reportId}/review` | T, A, SA | Решение по последней версии |

Статусы отчёта (`LaboratoryReportStatus`): 0 — не отправлен, 1 — отправлен, 2 — на проверке, 3 — нужны правки, 4 — принят.

```bash
curl -s -X POST "$API/public/api/v1/laboratories/<laboratoryId>/reports" \
  -H "Authorization: Bearer $TOKEN" -F "file=@report.pdf"
# {"reportId":"…","versionId":"…","versionNumber":1,"status":1,"fileName":"report.pdf","fileSizeBytes":48213,"createDateUtc":"…"}
```

```http
POST /public/api/v1/teacher/reports/{reportId}/review
Content-Type: application/json

{"status":3,"points":null,"comment":"Добавьте вывод по шагу 2","allowResubmit":true}
```

Типовые ошибки: 409 `laboratory_report.pending_review` (прошлая версия ещё не проверена), 409 `laboratory_report.deadline_expired`, 413 `laboratory_report.file_too_large`, 400 `laboratory_report.invalid_file_type`, 409 `laboratory_report.not_pending_review` при повторной проверке.

## Лабораторные работы (преподаватель)

| Метод и путь | Роль | Что делает |
|---|---|---|
| `GET /public/api/v1/teacher/laboratories?block&difficulty&isPublished&search&archived&page&pageSize` | T, A, SA | Свои работы; `archived=true` — архив |
| `GET /public/api/v1/teacher/laboratories/{laboratoryId}` | T, A, SA | Работа для редактирования |
| `POST /public/api/v1/teacher/laboratories` | T, A, SA | Создать: название, описание, блок, сложность, баллы, срок, группы, подсказки, `flagMode` (0/1), `flagTemplate` |
| `PUT /public/api/v1/teacher/laboratories/{laboratoryId}` | T, A, SA | Изменить; архивную — 409 `laboratory.archived` |
| `GET /public/api/v1/teacher/laboratories/blocks` | T, A, SA | Названия блоков для подсказки ввода |
| `GET /public/api/v1/teacher/laboratories/{laboratoryId}/flag-secret` | T (автор), A, SA | Секрет персонального флага (`Cache-Control: no-store`) |
| `POST /public/api/v1/teacher/laboratories/{laboratoryId}/flag-secret/regenerate` | T (автор), A, SA | Перевыпуск секрета, у всех студентов меняются флаги |
| `GET /public/api/v1/teacher/laboratories/{laboratoryId}/foreign-flag-attempts?page&pageSize` | T (автор), A, SA | Сдачи чужого флага |
| `POST /public/api/v1/teacher/laboratories/{laboratoryId}/copy` | T (автор), A, SA | Копия в новый период; `Idempotency-Key` |
| `POST /public/api/v1/teacher/laboratories/copy` | T, A, SA | Массовое копирование до 100 работ, отчёт «скопировано N, ошибок M» |
| `POST .../{laboratoryId}/archive`, `.../{laboratoryId}/unarchive` | T (автор), A, SA | Архив и возврат |
| `DELETE /public/api/v1/teacher/laboratories/{laboratoryId}` | T (автор), A, SA | Без связанных данных — удаляет, иначе архивирует (`result: archived`) |

Чужая группа в работе — 403 `laboratory.groups_forbidden`; чужая работа — 404 `laboratory.not_found`; повтор ключа копирования с другим телом — 409 `request.idempotency_key_reused`.

## Ведомость и аналитика

| Метод и путь | Роль | Что делает |
|---|---|---|
| `GET /public/api/v1/gradebook/my` | S, T, A, SA | Своя ведомость |
| `GET /public/api/v1/teacher/gradebook?groupName&isExamAllowed&search&page&pageSize` | T, A, SA | Ведомость групп преподавателя |
| `PUT /public/api/v1/teacher/gradebook/{studentId}` | T, A, SA | `{lessonsAttended, totalLessons, isExamAllowed, hasAutomaticGrade}` по студенту |
| `GET /public/api/v1/teacher/gradebook/export` | T, A, SA | Выгрузка xlsx; занято 2 слота — 429 `auth.rate_limited` + `Retry-After` |
| `GET /public/api/v1/teacher/analytics/groups/{groupId}?from&to` | T (свои группы), A, SA | Сводка, распределение баллов, активность по неделям, проблемные работы; период ≤ 53 недель |

Чужая группа в аналитике — 404 `group.not_found`; неверный период — 400 `analytics.period_invalid`.

## Новости, вопросы, форум

| Метод и путь | Роль | Что делает |
|---|---|---|
| `GET /public/api/v1/posts?category&page&pageSize` | S, T, A, SA | Лента новостей (`canDelete` у автора и администратора) |
| `POST /public/api/v1/posts`, `DELETE /public/api/v1/posts/{postId}` | T, A, SA | Публикация и удаление |
| `GET /public/api/v1/questions/my?page&pageSize`, `GET .../questions/{questionId}` | S | Свои вопросы преподавателю |
| `POST /public/api/v1/questions` | S | Новый вопрос |
| `POST .../questions/{questionId}/message`, `.../message/attachments` | S | Сообщение и до 5 файлов по 10 МБ; `Idempotency-Key` |
| `GET .../questions/{questionId}/attachments/{attachmentId}?inline=` | S | Вложение |
| `POST .../questions/{questionId}/close` | S | Закрыть вопрос |
| `GET /public/api/v1/teacher/questions?status&laboratoryTitle&search&page&pageSize` | T, A, SA | Вопросы студентов |
| `GET .../teacher/questions/{questionId}`, `POST .../reply`, `POST .../reply/attachments`, `GET .../attachments/{attachmentId}`, `POST .../close`, `GET .../teacher/questions/lab-titles` | T, A, SA | Ответы, вложения, закрытие, фильтр по работам |
| `GET`, `POST /public/api/v1/forum/topics` | S, T, A, SA | Темы (`search`, `laboratoryId`, `mine`, `status`) и новая тема (5 за 10 мин) |
| `GET /public/api/v1/forum/topics/{topicId}`, `GET`, `POST .../replies` | S, T, A, SA | Тема и ответы (20 за 5 мин) |
| `PUT /public/api/v1/forum/topics/{topicId}/accepted-reply` | автор темы, T | Отметить решение |
| `PUT .../topics/{topicId}/hidden`, `DELETE .../topics/{topicId}`, `PUT .../replies/{replyId}/hidden`, `DELETE .../replies/{replyId}` | T, A, SA | Модерация |
| `GET /public/api/v1/forum/laboratories` | S, T, A, SA | Работы, к которым можно привязать тему |

Флаг в тексте форума автоматически прячется под спойлер (`ForumTextRules`). Слишком часто — 429 `forum.rate_limited`.

## Календарь, уведомления, почта

| Метод и путь | Роль | Что делает |
|---|---|---|
| `GET /public/calendar/events?from&to` | все | События периода |
| `POST /public/calendar/event`, `DELETE /public/calendar/event/{id}` | T, A, SA | Создание и удаление |
| `GET /public/api/v1/notifications`, `POST .../notifications/read-all` | S, T, A, SA | История уведомлений, «прочитать все» |
| `/notification-hub` (WebSocket, SignalR) | все | Событие `NotificationReceived` |
| `POST /public/api/v1/admin/mail/test` | SA | Тестовое письмо `{to}`: 200 `accepted`, почта выключена — 503, ошибка SMTP — 502 |

## Служебные

| Путь | Доступ | Что делает |
|---|---|---|
| `GET /health/live` | без входа | Процесс жив (без проверок зависимостей) |
| `GET /health/ready`, `GET /health` | без входа | PostgreSQL и MinIO доступны; используется healthcheck Docker и смоук выкладки |
| `POST /public/api/v1/client-telemetry` | аноним, `Origin` из CORS, 120 пачек в минуту с IP | Ошибки JS и Web Vitals фронта, 202 **[после интеграции]** |
| `/internal/migrations/{get-all,latest,apply,rollback}` | SA + `PostgresOptions__MigrationEndpointsEnabled=true`, не Production | Ручное управление миграциями, см. [database.md](database.md) |

## Как проверить маршрут руками

1. Получите токен входом (пример в [onboarding.md](onboarding.md#5-тестовые-пользователи)) или нажмите «Authorize» в Swagger.
2. Для ролей и чужих ресурсов держите трёх пользователей: двух студентов из разных групп и преподавателя без доступа к группе — так проверяются 403 и 404.
3. В ответе об ошибке берите `traceId` и ищите его в журнале API.
