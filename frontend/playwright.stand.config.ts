import { defineConfig, devices } from '@playwright/test';

/**
 * CB-4: сценарии на настоящем бэкенде (без моков), в отличие от playwright.config.ts (e2e/, API в page.route).
 * Нужен поднятый стенд, например отдельный проект compose:
 *   docker compose -p neo-smoke -f deploy/docker-compose.dev.yml --env-file <env с портами 15100/15173> --profile mail up --build -d --wait
 * Запуск: `npx playwright test -c playwright.stand.config.ts`. Адреса — STAND_APP_URL, STAND_API_URL, STAND_MAILPIT_URL;
 * скриншоты — в STAND_EVIDENCE_DIR/<проект>/<экран>.png. Сид (аккаунты, группа, работы, новость) создаёт global-setup.
 *
 * Проект roles-chromium проходит ролевые сценарии целиком; шесть проектов матрицы — ключевые экраны в своих браузерах.
 */
const app = process.env.STAND_APP_URL ?? 'http://localhost:15173';
const desktop = { viewport: { width: 1440, height: 900 } };
const cross = '**/cross.stand.ts';

export default defineConfig({
    testDir: './e2e-stand',
    testMatch: '**/*.stand.ts',
    outputDir: './test-results/stand-run',
    globalSetup: './e2e-stand/global-setup.ts',
    fullyParallel: false,
    workers: process.env.STAND_WORKERS ? Number(process.env.STAND_WORKERS) : 3,
    timeout: 150_000,
    expect: { timeout: 15_000 },
    reporter: [['list'], ['json', { outputFile: './test-results/stand-results.json' }]],
    use: {
        baseURL: app,
        locale: 'ru-RU',
        timezoneId: 'Europe/Moscow',
        trace: 'retain-on-failure',
        screenshot: 'only-on-failure',
        actionTimeout: 15_000,
    },
    projects: [
        { name: 'roles-chromium', testMatch: '**/roles.stand.ts', use: { ...devices['Desktop Chrome'], ...desktop } },
        { name: 'chromium-desktop', testMatch: cross, use: { ...devices['Desktop Chrome'], ...desktop } },
        { name: 'firefox-desktop', testMatch: cross, use: { ...devices['Desktop Firefox'], ...desktop } },
        { name: 'webkit-desktop', testMatch: cross, use: { ...devices['Desktop Safari'], ...desktop } },
        { name: 'iphone-13', testMatch: cross, use: { ...devices['iPhone 13'] } },
        { name: 'pixel-7', testMatch: cross, use: { ...devices['Pixel 7'] } },
        { name: 'ipad-gen7', testMatch: cross, use: { ...devices['iPad (gen 7)'] } },
    ],
});
