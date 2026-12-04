import { defineConfig, devices } from '@playwright/test';

/**
 * Сценарные тесты (CB-7, TST-4): настоящее приложение в браузере, API подменяется в page.route
 * (e2e/support/api.ts), поэтому стенд не нужен. Запуск: `npm run test:e2e`; браузер — `npx playwright install chromium`.
 * В обязательный CI не входят: запускаются вручную или отдельным workflow по метке.
 */
const PORT = 4173;

export default defineConfig({
    testDir: './e2e',
    testMatch: '**/*.e2e.ts',
    fullyParallel: true,
    forbidOnly: !!process.env.CI,
    retries: process.env.CI ? 1 : 0,
    reporter: process.env.CI ? [['list'], ['html', { open: 'never' }]] : 'list',
    use: {
        baseURL: `http://127.0.0.1:${PORT}`,
        locale: 'ru-RU',
        timezoneId: 'Europe/Moscow',
        trace: 'retain-on-failure',
        screenshot: 'only-on-failure',
    },
    projects: [
        { name: 'desktop-chromium', use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } } },
        // На телефоне доступны не все экраны (DeviceGate): мобильный профиль проверяет вход и главную
        { name: 'mobile-chromium', use: { ...devices['Pixel 7'] }, testMatch: '**/login.e2e.ts' },
    ],
    webServer: {
        command: `npm run dev -- --host 127.0.0.1 --port ${PORT} --strictPort`,
        url: `http://127.0.0.1:${PORT}`,
        reuseExistingServer: !process.env.CI,
        timeout: 120_000,
        env: { VITE_API_BASE_URL: 'http://localhost:5000' },
    },
});
