import type { Page, Request, Route } from '@playwright/test';

/** Адрес API, с которым собран dev-сервер (VITE_API_BASE_URL в playwright.config.ts) */
export const API = 'http://localhost:5000';

type Reply = { status?: number; json?: unknown; body?: string; contentType?: string };
type Handler = (request: Request) => Reply | Promise<Reply>;

/**
 * Подмена API в браузере по образцу MSW в Vitest: каждый тест перечисляет свои ответы,
 * любой другой запрос к API получает 404 и попадает в `unexpected` — тест проверяет, что их нет.
 * Хаб уведомлений (WebSocket) подменяется пустым сокетом, чтобы не ходить на настоящий сервер.
 */
export async function mockApi(page: Page, handlers: Record<string, Handler>) {
    const unexpected: string[] = [];
    const calls: Request[] = [];

    await page.routeWebSocket(/\/notification-hub/, () => { /* сокет без сервера: уведомлений нет */ });
    await page.route(`${API}/**`, async (route: Route) => {
        const request = route.request();
        const url = new URL(request.url());
        const key = `${request.method()} ${url.pathname}`;
        const handler = handlers[key];

        if (!handler) {
            unexpected.push(key);
            await route.fulfill({ status: 404, json: { code: 'resource.not_found', message: 'Нет мока', traceId: 'e2e' } });
            return;
        }

        calls.push(request);
        const reply = await handler(request);
        await route.fulfill({
            status: reply.status ?? 200,
            ...(reply.json !== undefined ? { json: reply.json } : { body: reply.body ?? '', contentType: reply.contentType }),
        });
    });

    return { unexpected, calls };
}

/** Токен в формате, который разбирает клиент (роль и sub из середины), — подпись проверяет только бэкенд */
export function tokenFor(role: string, sub = 'user-1') {
    const payload = btoa(JSON.stringify({ sub, role }));
    return `e2e.${payload}.signature`;
}

/** Готовая сессия в localStorage до загрузки страницы (как setSession в тестах Vitest) */
export async function signIn(page: Page, role: 'student' | 'teacher' | 'admin', fullName = 'Иван Петров') {
    await page.addInitScript(([token, userRole, name]) => {
        localStorage.setItem('token', token);
        localStorage.setItem('expiresAt', '2099-01-01T00:00:00Z');
        localStorage.setItem('user_role', userRole);
        localStorage.setItem('user_id', 'user-1');
        localStorage.setItem('user_name', name);
        localStorage.setItem('must_change_password', 'false');
    }, [tokenFor(role), role, fullName]);
}

/** Ответы, которые запрашивает оболочка приложения (колокольчик уведомлений) на любом защищённом экране */
export const shell: Record<string, Handler> = {
    'GET /public/api/v1/notifications': () => ({ json: [] }),
};
