# Фронтенд NEO Lab Manager

Одностраничное приложение на React 19 + react-router 7, сборка — Vite, стили — обычный CSS рядом с компонентом (токены в `src/index.css`), анимации — `motion`. Работает со студентом, преподавателем и администратором; часть экранов открыта на телефоне (`src/utils/mobileReady.ts`).

## Структура

| Где | Что |
|---|---|
| `src/main.tsx`, `src/App.tsx` | точка входа и маршруты (`ProtectedRoute`, `DeviceGate`, ленивые страницы) |
| `src/pages/<Name>Page/` | страница + `.css` + `.test.tsx` рядом |
| `src/features/<модуль>/` | клиенты API (`*Api.ts`) и логика модулей: сессия, профиль, форум, аналитика, уведомления |
| `src/components/` | общие компоненты (`Skeleton`, `Dialog`, `ErrorBanner`, `ReportPreview`, иконки) |
| `src/utils/axiosInstance.ts`, `src/utils/apiError.ts` | HTTP-клиент с продлением сессии и разбор ошибок API |
| `src/test/` | настройка Vitest + MSW: глобальных хендлеров нет, каждый тест регистрирует свои |
| `e2e/` | сценарии Playwright с подменённым API |

## Команды

```bash
npm ci --no-audit --no-fund
npm run dev              # http://localhost:5173, API — VITE_API_BASE_URL (по умолчанию http://localhost:5000)
npm test                 # Vitest
npm run test:typecheck   # TypeScript без сборки
npm run build            # production-сборка в dist/
npm run lint             # ESLint
npm run size             # бюджет размера бандла после сборки
npm run test:e2e         # Playwright (нужен npx playwright install chromium)
```

Стенд целиком (API, PostgreSQL, MinIO) поднимается через Docker Compose из корня репозитория.

## Документация

- [`docs/dev/onboarding.md`](../docs/dev/onboarding.md) — как поднять стенд и войти;
- [`docs/dev/architecture.md`](../docs/dev/architecture.md) — слои фронта и бэкенда, сессии, роли;
- [`docs/dev/testing.md`](../docs/dev/testing.md) — как писать и запускать тесты;
- [`docs/dev/deploy.md`](../docs/dev/deploy.md) — сборка фронта для production (nginx, CSP, `VITE_API_BASE_URL`);
- [`AGENTS.md`](../AGENTS.md) — таблица «маршрут → страница → тест» по модулям.
