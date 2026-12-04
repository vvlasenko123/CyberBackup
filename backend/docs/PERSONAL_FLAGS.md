# Персональные флаги лабораторных (CB-18)

У работы два режима флага:

- `static` (`flagMode = 0`) — общий флаг, как раньше: преподаватель вводит значение, сервер хранит его SHA-256 (`laboratory_works.expected_flag_hash`). Все работы, созданные до CB-18, остались в этом режиме (миграция `AddPersonalFlags_202612011801`, `flag_mode DEFAULT 0`).
- `personal` (`flagMode = 1`) — у каждого студента своё значение. Флаг, который сдал соседу первый решивший, соседу не подходит: попытка отклоняется как обычная неверная, а преподаватель видит отметку «сдан чужой флаг».

Лимит попыток CB-19 (10 неверных за 15 минут) действует в обоих режимах.

## Формула

```
stand_key = hex( HMAC-SHA256( server_key, "<labId>:<studentId>" ) )         # 64 hex-символа
digest    = hex( HMAC-SHA256( lab_secret, stand_key ) )[:16]               # первые 16 hex-символов
flag      = template, в котором "%s" заменён на digest                      # NEO{%s} -> NEO{1a2b...}
```

- Все строки — UTF-8, hex — в нижнем регистре.
- `labId` и `studentId` — GUID в нижнем регистре с дефисами (`11111111-1111-1111-1111-111111111111`).
- `server_key` — ключ сервера `PersonalFlagOptions__StandKeySecret` (байты из Base64). Он нужен только сайту: стенд его не знает.
- `lab_secret` — секрет работы: 32 байта из CSPRNG, записанные 64 hex-символами. Ключом HMAC служит **сама строка** из 64 символов (её UTF-8 байты), а не 32 байта после декодирования hex — так формулу легко повторить в bash через `openssl -hmac`.
- `stand_key` — ключ стенда студента. Он детерминированный, в БД не хранится и показывается только самому студенту на странице работы (блок «Ключ стенда»).
- `template` — шаблон флага: от 2 до 100 символов, ровно один `%s`, вне плейсхолдера только латиница, цифры и `_-{}[]():.@#!+=/`. По умолчанию `NEO{%s}`.

Сервер вычисляет ожидаемый флаг для текущего студента и сравнивает его с присланным за постоянное время: сравниваются SHA-256 обоих значений через `CryptographicOperations.FixedTimeEquals`. Пробелы по краям присланного значения отбрасываются, регистр важен.

## Что делает стенд

1. Получает от студента ключ стенда: ввод в консоли стенда или параметр ссылки, например `https://stand.example/lab1?key=<stand_key>`.
2. Берёт секрет работы и шаблон из своей конфигурации. Преподаватель-автор или администратор видит их в форме редактирования работы: «Персональный флаг → Показать секрет».
3. Считает флаг по формуле и показывает его студенту, когда задание решено.

Секрет работы — такой же секрет, как пароль от стенда: храните его в конфигурации стенда, не в репозитории задания. Кнопка «Перевыпустить секрет» создаёт новый секрет, и у всех студентов меняются флаги. После этого стенд нужно перенастроить, а уже принятые флаги остаются принятыми.

## Эталонная реализация (Python 3, только стандартная библиотека)

```python
import hashlib
import hmac


def stand_key(server_key: bytes, lab_id: str, student_id: str) -> str:
    """Ключ стенда. Считает только сайт: server_key стенду не выдаётся."""
    message = f"{lab_id.lower()}:{student_id.lower()}".encode("utf-8")
    return hmac.new(server_key, message, hashlib.sha256).hexdigest()


def personal_flag(lab_secret: str, stand_key_value: str, template: str = "NEO{%s}") -> str:
    """Флаг студента. Это считает стенд по ключу стенда, который ввёл студент."""
    digest = hmac.new(
        lab_secret.encode("utf-8"),
        stand_key_value.strip().lower().encode("utf-8"),
        hashlib.sha256,
    ).hexdigest()[:16]
    return template.replace("%s", digest, 1)


if __name__ == "__main__":
    import sys

    # python3 personal_flag.py <секрет работы> <ключ стенда> [шаблон]
    secret, key = sys.argv[1], sys.argv[2]
    print(personal_flag(secret, key, sys.argv[3] if len(sys.argv) > 3 else "NEO{%s}"))
```

То же в bash:

```bash
digest=$(printf '%s' "$STAND_KEY" | openssl dgst -sha256 -hmac "$LAB_SECRET" | awk '{print $NF}' | cut -c1-16)
echo "NEO{$digest}"
```

## Тестовые векторы

Те же значения проверяет модульный тест `backend/Apps/CyberBackup/Tests/PersonalFlagFormulaTests.cs`: он читает блок ниже из этого файла, поэтому документ и код не разойдутся. Формат строки: `server_key (Base64) | labId | studentId | stand_key | lab_secret | template | flag`. Если `server_key` равен `-`, ключ стенда задан напрямую.

```vectors
AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8= | 11111111-1111-1111-1111-111111111111 | 22222222-2222-2222-2222-222222222222 | 14b19b3d17501a8d9b46b3df33d7c6806c65b0fa0bb651706636dc7ad901a347 | 0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef | NEO{%s} | NEO{fbecea7d1ff4865a}
AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8= | 11111111-1111-1111-1111-111111111111 | 33333333-3333-3333-3333-333333333333 | 03a2e9009adacde5f653f03608152f042c8f0b4064260f376c34fd0678119837 | 0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef | NEO{%s} | NEO{0e7008e8082733a7}
- | - | - | aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa | secret-from-teacher | CTF[%s]_lab1 | CTF[c9c31f6ac66ed60d]_lab1
```

Проверка на Python:

```python
server_key = bytes(range(32))  # AAECAwQF...Hh8= в Base64
key = stand_key(server_key, "11111111-1111-1111-1111-111111111111", "22222222-2222-2222-2222-222222222222")
assert key == "14b19b3d17501a8d9b46b3df33d7c6806c65b0fa0bb651706636dc7ad901a347"
assert personal_flag("0123456789abcdef" * 4, key) == "NEO{fbecea7d1ff4865a}"
```

## Хранение и доступ

| Что | Где | Кто видит |
|---|---|---|
| Ключ сервера `PersonalFlagOptions__StandKeySecret` | конфигурация сервера (Base64, ≥ 32 байт) | никто через API |
| Ключ шифрования `PersonalFlagOptions__SecretEncryptionKey` | конфигурация сервера (Base64, ровно 32 байта) | никто через API |
| Секрет работы | `laboratory_works.flag_secret_encrypted`: AES-256-GCM, формат `v1:` + Base64(nonce ‖ tag ‖ шифртекст), id работы входит в associated data | автор работы и администратор: `GET /public/api/v1/teacher/laboratories/{id}/flag-secret` |
| Шаблон | `laboratory_works.flag_template` | преподаватель-автор, студент (формат флага) |
| Ключ стенда | не хранится, вычисляется на лету | только сам студент: поле `standKey` в `GET /public/api/v1/laboratories/{id}` |
| Сдача чужого флага | `laboratory_flag_attempts.foreign_flag_owner_id` | автор работы (`GET .../teacher/laboratories/{id}/foreign-flag-attempts`, уведомление), преподаватель группы студента (`foreignFlagAttempts` в карточке отчёта) |

Утечка одной базы не раскрывает секреты работ: без ключа шифрования из конфигурации их не расшифровать. Если оба ключа не заданы, персональный режим выключен: старые работы работают как раньше, а создать персональную работу нельзя (409 `laboratory.personal_flags_unavailable`). Смена любого ключа меняет ключи стендов или делает секреты нечитаемыми, поэтому ключи задаются один раз.

Чужой флаг ищется так: если присланное значение по форме совпадает с шаблоном (префикс, 16 hex-символов, суффикс), сервер одним запросом получает студентов, которые открывали работу или состоят в группах, где она доступна, и для каждого вычисляет флаг в памяти (два HMAC на студента). Значение другой формы список не читает.
