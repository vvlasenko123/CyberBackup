# База данных, миграции, резервные копии

Сверено с `neo/plan` @ `1763adb`: 38 миграций, последняя — `AddNotificationAndReportQueueIndexes_202612030103`. Блокировка миграций и раздел «Обновление сервера: проверено 04.12.2026» — `neo/w-harden`. Хранилище данных — PostgreSQL 16 и MinIO; одно без другого не восстанавливается: в базе лежат ссылки на объекты отчётов, вложений и аватаров.

## Миграции

Это **не** FluentMigrator и не EF: контракт собственный.

```csharp
// backend/Libs/Infrastructure/Infrastructure.Database/Migrations/Contracts/IDatabaseMigration.cs
public interface IDatabaseMigration
{
    string Id { get; }                              // = nameof(класса), пишется в public.migrations
    Task MigrateUp(CancellationToken token);
    Task MigrateDown(CancellationToken token);
}
```

### Как применяются

- При старте API `PostgresAutoMigrationHostedService` создаёт базу, если её нет, затем таблицу `public.migrations (id, applied_at)` и применяет все зарегистрированные миграции, которых там нет.
- Порядок — по числу после последнего `_` в `Id` (`MigrationOrdering`); при равных числах — по порядку регистрации в `InfrastructureStartUp.cs`. Номера `202604301231` и `202605210001` встречаются дважды — так исторически, не трогать.
- Применение идёт под сессионной advisory-блокировкой PostgreSQL (`MigrationRunner`, ключ `CBMIGRAT`): если стартуют несколько экземпляров API или рядом вызван `/internal/migrations/apply`, миграции применяет один, остальные пишут в журнал «Миграции применяет другой экземпляр, ожидание блокировки», дожидаются и пропускают уже применённое. Список применённых читается уже под блокировкой. Создание базы и суперадминистратора тоже безопасны при одновременном старте. Проверка — `Api.Tests/MigrationLockPostgresTests.cs`.
- Каждая миграция выполняется и записывается отдельно, общей транзакции нет: упавшая миграция не записывается, а предыдущие остаются применёнными. Поэтому SQL пишется идемпотентно (`IF NOT EXISTS`).
- Выключатель — `PostgresOptions__AutoMigration` (в prod — `POSTGRES_AUTO_MIGRATION`, по умолчанию `true`). Ход видно в журнале API: «Применение миграции …», «Применение миграций завершено».
- Что применено: `SELECT id, applied_at FROM public.migrations ORDER BY applied_at;`

### Как добавить миграцию

1. Файл и класс `backend/Apps/CyberBackup/Infrastructure/Migrations/<Действие>_<yyyyMMddNNNN>.cs`, `internal sealed`, `Id => nameof(Класс)`. Номер — больше всех существующих (сейчас максимум `202612030103`) и уникальный.
2. `MigrateUp` — SQL с `IF NOT EXISTS`, совместимый со старыми данными (новые колонки `NULL` или с `DEFAULT`). `MigrateDown` обязателен и откатывает ровно эту миграцию.
3. Регистрация вручную в `Infrastructure/InfrastructureStartUp.cs`, регион `migrations`: `services.AddTransient<IDatabaseMigration, Класс>();`.
4. Новая выборка или фильтр — индекс в той же или отдельной миграции. Проверка плана — по образцу `backend/Tests/Performance.Checks` или `Api.Tests/*PostgresTests.cs` (EXPLAIN на объёме, Down).
5. Тест порядка — `Tests/MigrationOrderTests.cs`; на чистой БД миграции прогоняют PostgreSQL-тесты и стенд.

Образцы: `AddLoginAttempts_202611210001.cs` (таблица), `AddContactsToUsers_202610230002.cs` (колонки), `AddListPagingIndexes_202612030102.cs` (индексы).

**Нельзя:** править или переименовывать применённую миграцию (`Id` уже записан в `public.migrations`); переименовывать класс `CreateZLaboratories_202605130001` в файле `CreateLaboratories_202605130001.cs`; удалять колонки, которые читает текущий код.

## Основные таблицы

| Таблица | Что хранит | Миграция-источник |
|---|---|---|
| `users` | учётные записи: почта, ФИО, хэш пароля (bcrypt + pepper), роль, активность, `must_change_password`, контакты, «О себе», путь аватара, `email_confirmed_at_utc` | `CreateUsers_202604301231` и дополнения |
| `groups`, `user_groups`, `teacher_groups` | группы, состав студентов (пара студент–группа уникальна, `AddUserGroupsUniqueMembership_202612030101`), преподаватели групп | `CreateGroups_*`, `CreateUserGroups_*`, `CreateTeacherGroupsAndLaboratoryProgress_*` |
| `refresh_tokens` | refresh-токены: SHA-256 хэш, сессия, срок, отзыв | `CreateRefreshTokens_202605030001` |
| `login_attempts` | счётчики неверных паролей и блокировки | `AddLoginAttempts_202611210001` |
| `user_action_tokens` | ссылки сброса пароля и подтверждения адреса (только хэш) | `CreateUserActionTokens_202612012002` |
| `email_outbox` | очередь писем, тело зашифровано, стирается после отправки | `CreateEmailOutbox_202612012003` |
| `rate_limit_counters` | общие для экземпляров счётчики лимитов восстановления пароля | `CreateRateLimitCounters_202612012004` |
| `laboratory_works` | работы: описание, блок, сложность, баллы, срок, флаг (хэш или режим, шаблон, зашифрованный секрет), `archived_at_utc`, `source_laboratory_id` | `CreateLaboratories_202605130001` и дополнения |
| `laboratory_hints`, `student_laboratory_hints` | подсказки и открытые студентом подсказки | `CreateLaboratories_202605130001` |
| `laboratory_groups` | какие группы видят работу | `AddLaboratoryGroups_202610310001` |
| `laboratory_progress` | прогресс студента по работе, баллы | `CreateTeacherGroupsAndLaboratoryProgress_202605210001` |
| `laboratory_flag_attempts` | попытки флага, в т. ч. `foreign_flag_owner_id` | `CreateLaboratories_202605130001`, `AddPersonalFlags_202612011801` |
| `laboratory_reports`, `laboratory_report_versions` | отчёт студента по работе, версии файлов (ключ объекта MinIO), решение преподавателя | `CreateLaboratories_202605130001` |
| `laboratory_copy_operations` | журнал ключей повтора копирования (24 ч) | `AddLaboratoryCopyAndArchive_202612022101` |
| `student_gradebook_records` | ведомость: посещаемость, допуск | `CreateLaboratories_202605130001`, `AddAttendanceLessons_202606100001` |
| `posts` | новости | `CreatePosts_202605270001` |
| `questions`, `question_replies`, `question_attachments`, `question_message_requests` | вопросы преподавателю, переписка, вложения (MinIO), ключи повтора | `CreateQuestions_*`, `UpdateQuestionRepliesForChat_*`, `AddQuestionAttachments_*`, `AddQuestionMessageRequests_*` |
| `forum_topics`, `forum_replies` | форум; поиск по заголовку — `pg_trgm` | `CreateForum_202612012301`, `AddForumTitleSearchIndex_202612012302` |
| `calendar_events`, `notifications` | календарь и уведомления | `CreateCalendarEvents_*`, `CreateNotifications_*` |
| `public.migrations` | применённые миграции | создаётся автоматически |

`AddForumTitleSearchIndex` пытается создать расширение `pg_trgm` (доверенное с PostgreSQL 13, есть в `postgres:16-alpine`). Если прав или модуля нет, миграция не падает: поиск по форуму работает без индекса, медленнее.

## Развёртывание с нуля

1. Поднять стенд (`docker compose ... up --build -d --wait`, см. [deploy.md](deploy.md)). Пустые тома — пустая база.
2. API создаёт базу `POSTGRES_DB`, применяет все миграции и суперадминистратора. Проверка: `GET /health/ready` = 200, в журнале «Применение миграций завершено», в `public.migrations` — все 38 записей.
3. Бакет MinIO создаётся при первом обращении API к хранилищу.

## Обновление существующей установки

1. Сделать резервную копию PostgreSQL **и** MinIO (ниже) и записать текущий SHA развёрнутой версии.
2. Обновить код (`git checkout <sha>`), пересобрать и поднять: `docker compose ... up --build -d --wait`. API при старте применит только новые миграции.
3. Проверить журнал API на ошибки миграций, `GET /health/ready`, вход и ключевой сценарий ([deploy.md](deploy.md#проверки-после-выкладки)).
4. Подробная проверенная процедура с командами — [ниже](#обновление-сервера-проверено-04122026).
5. Если миграция упала посередине, API не станет готовым. Исправленный код перезапуском применит её заново: SQL идемпотентный. Если нужно вернуться — откат ниже.

Сохраняйте имя compose-проекта (`-p`) и значения секретов: смена `-p` создаёт новые пустые тома, смена `PASSWORD_HASH_PEPPER` ломает вход всех пользователей, смена ключей персональных флагов — флаги работ, смена `EMAIL_OUTBOX_KEY` — неотправленные письма.

## Резервное копирование

Команды для production-стенда; для dev замените файл и env (`-f deploy/docker-compose.dev.yml`). Ниже `C` — ваша команда compose целиком:

```bash
C="docker compose -p cyberbackup-prod --env-file deploy/.env.production.local -f deploy/docker-compose.prod.yml"
mkdir -p backup
STAMP=$(date +%Y%m%d-%H%M)
```

### PostgreSQL (без остановки)

В prod-compose порт PostgreSQL не публикуется, поэтому дамп снимается через `exec`:

```bash
$C exec -T postgres sh -c 'pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc' > "backup/pg-$STAMP.dump"
ls -lh "backup/pg-$STAMP.dump"   # файл не должен быть пустым
```

### MinIO (с короткой остановкой)

Объекты лежат в томе `<проект>_minio_data` (без `-p` проект называется `deploy`: `deploy_minio_data`). Для согласованной пары «база + файлы» остановите API и MinIO на время копии; образ `postgres:16-alpine` уже есть на машине и используется только ради `tar`:

```bash
docker volume ls | grep minio_data            # точное имя тома
$C stop backend minio
$C exec -T postgres sh -c 'pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc' > "backup/pg-$STAMP.dump"
docker run --rm --entrypoint tar -v cyberbackup-prod_minio_data:/data:ro -v "$PWD/backup":/backup \
  postgres:16-alpine czf "/backup/minio-$STAMP.tgz" -C /data .
$C start minio backend
```

Храните копии вне сервера стенда, с ограниченным доступом: в дампе — хэши паролей и персональные данные, в архиве MinIO — отчёты студентов. Секреты из env-файла храните отдельно: без `PASSWORD_HASH_PEPPER` и ключей персональных флагов дамп бесполезен. Расписание и срок хранения копий согласует владелец стенда (CB-1, CB-14).

### Проверка копии

Раз в спринт восстанавливайте копию на отдельном проекте compose (`-p cyberbackup-restore-check` с другими портами) и проходите вход и просмотр отчёта. Копия, которую ни разу не восстанавливали, не считается копией.

## Восстановление

```bash
$C stop backend
# PostgreSQL: пересоздать объекты из дампа
$C exec -T postgres sh -c 'pg_restore -U "$POSTGRES_USER" -d "$POSTGRES_DB" --clean --if-exists --no-owner' \
  < backup/pg-<STAMP>.dump
# MinIO: заменить содержимое тома архивом той же даты
$C stop minio
docker run --rm --entrypoint sh -v cyberbackup-prod_minio_data:/data -v "$PWD/backup":/backup postgres:16-alpine \
  -c 'find /data -mindepth 1 -delete && tar xzf /backup/minio-<STAMP>.tgz -C /data'
$C start minio backend
curl -fsS http://127.0.0.1:5000/health/ready
```

`--clean` пересоздаёт только объекты из дампа: таблицы, появившиеся позже (после обновления), останутся. Для отката к копии, снятой перед обновлением, пересоздайте базу целиком — шаг 4б в разделе [«Обновление сервера»](#обновление-сервера-проверено-04122026).

Восстанавливайте базу и файлы **одной даты**. Если код новее дампа, API при старте доприменит недостающие миграции; если код старее дампа — сначала верните код той версии, с которой сняли копию.

## Обновление сервера: проверено 04.12.2026

Проверено на ноутбуке в отдельном проекте compose (`-p neo-mig`, порты 153xx/193xx, после проверки `down -v`): с `origin/main` @ `1606c11` (версия dev-стенда, 21 миграция) на `neo/w-harden` (38 миграций, +17). Команды ниже — для production-стенда; на dev замените файл compose и env-файл.

### Результаты

| Проверка | Как | Результат |
|---|---|---|
| (а) С нуля | пустые тома; два экземпляра API стартуют одновременно (`up backend` + `run backend`) | 38/38 миграций, каждая записана один раз; один экземпляр применил все, второй записал «Миграции применяет другой экземпляр, ожидание блокировки» и пропустил их; `/health/ready` — Healthy. **Найдено и исправлено:** до исправления одновременный старт создавал двух суперадминистраторов (сид проверял и вставлял без блокировки, а уникального индекса на `users.email` нет) — теперь сид под advisory-блокировкой, тест `MigrationLockPostgresTests.Parallel_starts_create_one_superadmin` |
| (б) Обновление | на `1606c11` через API: суперадминистратор, администратор, преподаватель, 2 студента; группа; работа с флагом и подсказкой; неверный и верный флаг; отчёт PDF (MinIO); оценка «принято», 8 баллов; ведомость (посещаемость, допуск); вопрос с вложением PDF (MinIO); новость; событие календаря; вручную — дубль строки `user_groups`. Затем API из `neo/w-harden` на тех же томах | 17 новых миграций применились меньше чем за секунду, ошибок в журнале нет. Снимок до и после совпал полностью: вход всех ролей, карточка работы и открытая подсказка, отчёт и его файл у студента и преподавателя (байт в байт), оценка и комментарий, ведомость преподавателя и студента, вопрос и вложение, новости, календарь, состав группы. Число строк во всех таблицах прежнее, кроме `user_groups` 3 → 2 (дубль удалён миграцией `AddUserGroupsUniqueMembership`, так и задумано) и `refresh_tokens` (новые входы). Существующие 5 учётных записей отмечены подтверждёнными. На старых данных работают новые функции: сдача флага с лимитом попыток, матрица ведомости, счётчики очереди проверки, копирование работы, тема форума, профиль |
| (в1) Откат кода без отката схемы | API `1606c11` на обновлённой базе (38 миграций) | старт без ошибок, снимок совпал с исходным, создание пользователя и добавление в группу работают. **Предпочтительный способ отката** |
| (в2) Откат миграций | копия обновлённой базы (`pg_dump` → `pg_restore` в отдельную базу), API `neo/w-harden` на копии с `PostgresOptions__MigrationEndpointsEnabled=true`, `PostgresOptions__AutoMigration=false`; `POST /internal/migrations/rollback` 17 раз | все 17 `MigrateDown` прошли в обратном порядке; схема (`pg_dump -s`) совпала со схемой `1606c11`, кроме расширения `pg_trgm` (остаётся, безвредно); API `1606c11` на откатанной копии стартует, снимок совпал с исходным |
| (в3) Откат восстановлением копии | шаг 4б ниже на обновлённом стенде: старый код, `dropdb`/`createdb`, `pg_restore` дампа до обновления, `mc mirror --overwrite --remove` | таблиц новой версии не осталось, число строк — как до обновления, лишний объект, загруженный после обновления, удалён из бакета. Снимок совпал после удаления дубля членства, который был в копии (см. ниже) |
| Копии | `pg_dump -Fc`, `pg_restore` в новую базу; `mc mirror` бакета в каталог и обратно в другой MinIO | дамп и восстановление работают; файлы отчёта и вложения скопированы и восстановлены |

**Дубли членства в группах на текущем сервере.** На `1606c11` у `user_groups` нет уникального индекса, и при дубле строки (бывает при одновременном добавлении студента) экран отчёта у преподавателя отвечает 500 (`Sequence contains more than one element` в `GetTeacherReportDetailsAsync`) — воспроизведено на копии. Миграция `AddUserGroupsUniqueMembership` удаляет дубли при обновлении; после отката восстановлением копии они вернутся. Проверка до обновления:

```bash
$C exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Atc \
  "SELECT user_id, group_id, count(*) FROM user_groups GROUP BY 1, 2 HAVING count(*) > 1"'
```

**Что не возвращает откат миграций (в2)** — данные новых колонок и таблиц удаляются вместе с ними:

| Миграция | Что теряется при `MigrateDown` |
|---|---|
| `AddAboutToUsers` | поле «О себе» |
| `AddEmailConfirmationToUsers`, `CreateUserActionTokens`, `CreateEmailOutbox`, `CreateRateLimitCounters` | отметки о подтверждении адресов, неиспользованные ссылки сброса и подтверждения, очередь писем, счётчики лимитов |
| `AddPersonalFlags` | режим и шаблон флага, зашифрованные секреты работ, отметки чужих флагов: персональные работы старым кодом флаги не примут |
| `CreateForum`, `AddForumTitleSearchIndex` | форум целиком (темы и ответы) |
| `AddLaboratoryCopyAndArchive` | признак архива и связь «скопировано из»: **архивные работы снова станут активными и видимыми студентам**; копии остаются обычными (неопубликованными) работами |
| `AddQuestionMessageRequests` | ключи повтора сообщений (24 ч, не нужны) |
| `AddUserGroupsUniqueMembership` | ничего; удалённые при обновлении дубли членства не возвращаются (они и были ошибкой) |
| индексы (`Add*Index*`) | ничего |

Остальные данные, созданные новой версией в старых таблицах (пользователи, отчёты, попытки, оценки), остаются. Поэтому откат миграций — только для тестового стенда; для сервера с людьми — откат кода (в1), а если он не помогает — восстановление копии, снятой перед обновлением.

**Совместимость при откате кода (в1).** Старый код не знает новых колонок: архивные работы показывает как обычные, персональные работы считает работами без флага, пользователи, созданные старым кодом, после повторного обновления окажутся неподтверждёнными (вход работает, не работает только восстановление пароля до подтверждения адреса).

### Порядок: резервная копия → обновление → проверка → откат

Переменные (prod-стенд; для dev — `-p cyberbackup-dev`, `--env-file deploy/.env.dev.local`, `-f deploy/docker-compose.dev.yml`):

```bash
P=cyberbackup-prod
C="docker compose -p $P --env-file deploy/.env.production.local -f deploy/docker-compose.prod.yml"
set -a; . deploy/.env.production.local; set +a        # POSTGRES_*, MINIO_ROOT_*, MINIO_BUCKET_NAME
STAMP=$(date +%Y%m%d-%H%M); mkdir -p backup
git rev-parse HEAD > "backup/sha-$STAMP.txt"           # версия, к которой возвращаться
```

**1. Резервная копия** (без остановки; запросы, пришедшие между двумя командами, могут разойтись — для точной пары остановите `backend` на время копии: `$C stop backend`):

```bash
$C exec -T postgres sh -c 'pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc' > "backup/pg-$STAMP.dump"
$C exec -T postgres pg_restore -l < "backup/pg-$STAMP.dump" > /dev/null && ls -lh "backup/pg-$STAMP.dump"   # дамп читается

# MinIO: образа minio/mc на Docker Hub больше нет — mc собирается из исходников один раз (~2 мин)
docker build -t cyberbackup-mc:local -f deploy/minio/mc.Dockerfile deploy/minio
docker run --rm --network "${P}_default" -v "$PWD/backup":/backup \
  -e MC_HOST_src="http://$MINIO_ROOT_USER:$MINIO_ROOT_PASSWORD@minio:9000" \
  cyberbackup-mc:local mirror --preserve "src/$MINIO_BUCKET_NAME" "/backup/minio-$STAMP/$MINIO_BUCKET_NAME"
```

`mc mirror` можно направить и сразу на другой сервер MinIO (`-e MC_HOST_dst=https://…` и `mirror src/… dst/…`). Альтернатива без `mc` — архив тома с остановкой MinIO ([выше](#minio-с-короткой-остановкой)). Секреты из env-файла храните вместе с копией (в отдельном защищённом месте): без `PASSWORD_HASH_PEPPER` и ключей флагов копия бесполезна.

**2. Обновление.** Сверьте новые переменные (`git diff <старый>..<новый> -- deploy/`, таблица в [deploy.md](deploy.md)), затем:

```bash
git fetch && git checkout --detach <новый sha>
$C up --build -d --wait
$C logs backend | grep -E "миграц|Применено новых миграций"   # «Применено новых миграций: N», «Применение миграций завершено»
```

**3. Проверка.** `curl -fsS http://127.0.0.1:5000/health/ready` → `Healthy`; `$C exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Atc "SELECT count(*) FROM public.migrations"'` — число миграций новой версии (на `neo/w-harden` — 38); вход студентом и преподавателем, карточка работы, отчёт с файлом во встроенном просмотре, ведомость, вопрос с вложением ([deploy.md](deploy.md#проверки-после-выкладки)). Журнал: `$C logs --since 10m backend | grep -E "ERR|FTL"` — пусто.

**4. Откат**, если проверка не прошла:

```bash
# 4а. Код без отката схемы (проверено: старый код работает с новой схемой)
git checkout --detach "$(cat backup/sha-$STAMP.txt)"
$C up --build -d --wait

# 4б. Если и старый код не работает или данные испорчены — восстановить копию шага 1.
#     Базу пересоздать целиком: pg_restore --clean не удаляет таблицы, которых не было в дампе (форум, очередь писем…)
$C stop backend
$C exec -T postgres sh -c 'dropdb -U "$POSTGRES_USER" --force "$POSTGRES_DB" && createdb -U "$POSTGRES_USER" "$POSTGRES_DB"'
$C exec -T postgres sh -c 'pg_restore -U "$POSTGRES_USER" -d "$POSTGRES_DB" --no-owner' < "backup/pg-$STAMP.dump"
docker run --rm --network "${P}_default" -v "$PWD/backup":/backup:ro \
  -e MC_HOST_dst="http://$MINIO_ROOT_USER:$MINIO_ROOT_PASSWORD@minio:9000" \
  cyberbackup-mc:local mirror --overwrite --remove "/backup/minio-$STAMP/$MINIO_BUCKET_NAME" "dst/$MINIO_BUCKET_NAME"
$C up -d --wait backend              # код уже возвращён шагом 4а
```

Откат миграций через `/internal/migrations/rollback` на сервере с людьми не используйте: он удаляет данные новых таблиц и колонок (таблица выше) и недоступен в Production.

## Откат

| Ситуация | Как откатывать |
|---|---|
| Production, новая версия не работает | Вернуть прошлый SHA (`git checkout <прошлый sha>`, `up --build -d --wait`). Если новая версия успела применить миграции, а старый код с новой схемой не работает, — восстановить копию, снятую перед обновлением. Миграции только добавляют, поэтому старый код обычно работает и с новой схемой |
| Dev или тестовый стенд, нужно снять последнюю миграцию | Служебный маршрут `POST /internal/migrations/rollback` откатывает одну последнюю (по `applied_at`) миграцию её `MigrateDown`. Доступен только суперадминистратору, при `PostgresOptions__MigrationEndpointsEnabled=true` и не в Production. После отката сразу верните код без этой миграции, иначе API применит её снова при старте |
| Ошибочные данные после действия пользователя | Точечно — SQL по согласованию с владельцем данных; массово — восстановление копии на отдельный проект и перенос нужных строк |

`/internal/migrations/apply`, `get-all`, `latest` — там же; в Production эти маршруты всегда отвечают 404.
