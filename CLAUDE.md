@AGENTS.md

Главные правила:
- Ничего не пушить и не открывать PR без явной просьбы; работа идёт локальными коммитами в `neo/plan`, сообщение начинается с ID карточки.
- Ворота качества перед коммитом: `dotnet test` в контейнере `sdk:10.0` без новых предупреждений; из `frontend/` — `npm test`, `npm run test:typecheck`, `npm run build`, `npx eslint .` без новых ошибок.
- Стек не расширять: фронт — React, react-router, свой CSS рядом с компонентом и `motion`, без новых UI-библиотек; бэкенд — существующие слои, `*StartUp.cs`, миграции `IDatabaseMigration` только добавлять.
- План `NEO-Lab-Claude-Code-Plan.md`, журнал `NEO-Lab-Claude-Code-Progress.md` и `docs/sources/` не коммитить.
