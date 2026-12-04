import { describe, expect, it, vi } from 'vitest';
import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import LoginPage from './LoginPage';
import { renderPage } from '../../test/render';
import { API, server } from '../../test/mocks/server';
import { tokenFor } from '../../test/helpers/session';

async function fillCredentials() {
    const user = userEvent.setup();
    await user.type(screen.getByPlaceholderText('student@urfu.ru'), 'user@example.com');
    await user.type(screen.getByPlaceholderText('••••••••'), 'secret');
    return user;
}

describe('LoginPage', () => {
    it('validates empty fields without sending a request', async () => {
        let calls = 0;
        server.use(http.post(`${API}/public/auth/login`, () => { calls++; return HttpResponse.json({}); }));
        renderPage(<LoginPage />, '/login');
        await userEvent.setup().click(screen.getByRole('button', { name: 'Войти' }));
        expect(screen.getByText('Заполните все поля')).toBeInTheDocument();
        expect(calls).toBe(0);
    });
    it.each([false, true])('logs in and redirects (password change: %s)', async mustChangePassword => {
        let body: unknown;
        server.use(
            http.post(`${API}/public/auth/login`, async ({ request }) => {
                body = await request.json();
                return HttpResponse.json({ accessToken: tokenFor(), expiresAt: '2099-01-01', mustChangePassword });
            }),
            http.get(`${API}/public/api/v1/user/get/user-1`, () => HttpResponse.json({ fullName: 'Test User' })),
        );
        renderPage(<LoginPage />, '/login');
        const user = await fillCredentials();
        await user.keyboard('{Enter}');
        expect(await screen.findByLabelText('Current route')).toHaveTextContent(mustChangePassword ? '/change-password' : '/dashboard');
        expect(body).toEqual({ email: 'user@example.com', password: 'secret' });
        expect(localStorage.getItem('token')).toBe(tokenFor());
    });
    it('disables submission while pending and allows retry after failure', async () => {
        let release!: () => void;
        const pending = new Promise<void>(resolve => { release = resolve; });
        server.use(http.post(`${API}/public/auth/login`, async () => {
            await pending;
            return HttpResponse.json({ message: 'Неверный пароль' }, { status: 401 });
        }));
        renderPage(<LoginPage />, '/login');
        const user = await fillCredentials();
        await user.click(screen.getByRole('button', { name: 'Войти' }));
        try {
            expect(screen.getByRole('button', { name: 'Вход...' })).toBeDisabled();
        } finally { release(); }
        expect(await screen.findByText('Неверный пароль')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Войти' })).toBeEnabled();
    });
    it('links to password recovery', async () => {
        renderPage(<LoginPage />, '/login');
        await userEvent.setup().click(screen.getByRole('link', { name: 'Забыли пароль?' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/forgot-password');
    });
    it('shows a connection error', async () => {
        server.use(http.post(`${API}/public/auth/login`, () => HttpResponse.error()));
        renderPage(<LoginPage />, '/login');
        const user = await fillCredentials();
        await user.click(screen.getByRole('button', { name: 'Войти' }));
        expect(await screen.findByText('Нет связи с сервером. Проверьте интернет и повторите')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Войти' })).toBeEnabled();
    });
    it('shows remaining attempts from the API error code', async () => {
        server.use(http.post(`${API}/public/auth/login`, () => HttpResponse.json({
            code: 'auth.invalid_credentials', message: 'Неверная почта или пароль. Осталось попыток: 2',
            remainingAttempts: 2, retryAfterSeconds: null, unlockAtUtc: null, traceId: 'trace-1',
        }, { status: 401 })));
        renderPage(<LoginPage />, '/login');
        const user = await fillCredentials();
        await user.click(screen.getByRole('button', { name: 'Войти' }));
        expect(await screen.findByRole('alert')).toHaveTextContent('Неверная почта или пароль. Осталось попыток: 2');
        // traceId показываем только для сбоев сервера, не для неверного пароля
        expect(screen.queryByText(/trace-1/)).not.toBeInTheDocument();
    });
    it('explains a lockout with the wait time', async () => {
        server.use(http.post(`${API}/public/auth/login`, () => HttpResponse.json({
            code: 'auth.rate_limited', message: 'Слишком много попыток, повторите через 300 с',
            remainingAttempts: 0, retryAfterSeconds: 300, unlockAtUtc: '2099-01-01T00:05:00Z',
        }, { status: 429, headers: { 'Retry-After': '300' } })));
        renderPage(<LoginPage />, '/login');
        const user = await fillCredentials();
        await user.click(screen.getByRole('button', { name: 'Войти' }));
        expect(await screen.findByRole('alert')).toHaveTextContent('Слишком много попыток. Повторите через 5 мин');
    });
    it('shows field errors next to the fields', async () => {
        server.use(http.post(`${API}/public/auth/login`, () => HttpResponse.json({
            code: 'request.invalid', message: 'Проверьте данные запроса', traceId: 't',
            errors: { email: ['Email имеет некорректный формат'] },
        }, { status: 400 })));
        renderPage(<LoginPage />, '/login');
        const user = await fillCredentials();
        await user.click(screen.getByRole('button', { name: 'Войти' }));
        expect(await screen.findByText('Email имеет некорректный формат')).toBeInTheDocument();
        expect(screen.getByLabelText('Email')).toHaveAttribute('aria-invalid', 'true');
        expect(screen.getByRole('alert')).toHaveTextContent('Проверьте отмеченные поля');
    });
    it('shows the trace id for a server failure', async () => {
        server.use(http.post(`${API}/public/auth/login`, () => HttpResponse.json({
            code: 'server.internal_error', message: 'Внутренняя ошибка сервера', traceId: 'abc123',
        }, { status: 500 })));
        renderPage(<LoginPage />, '/login');
        const user = await fillCredentials();
        await user.click(screen.getByRole('button', { name: 'Войти' }));
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('Не удалось войти. Повторите попытку');
        expect(alert).toHaveTextContent('Код обращения: abc123');
    });
    it('reports a timeout when the server does not answer', async () => {
        vi.spyOn(AbortSignal, 'timeout').mockReturnValue(AbortSignal.abort(new DOMException('timeout', 'TimeoutError')));
        server.use(http.post(`${API}/public/auth/login`, () => HttpResponse.json({})));
        renderPage(<LoginPage />, '/login');
        const user = await fillCredentials();
        await user.click(screen.getByRole('button', { name: 'Войти' }));
        expect(await screen.findByText('Сервер долго не отвечает. Повторите попытку')).toBeInTheDocument();
    });
});

describe('LoginPage after session expiry', () => {
    function mockLogin() {
        server.use(
            http.post(`${API}/public/auth/login`, () => HttpResponse.json({ accessToken: tokenFor(), expiresAt: '2099-01-01' })),
            http.get(`${API}/public/api/v1/user/get/user-1`, () => HttpResponse.json({ fullName: 'Test User' })),
        );
    }
    it('explains the expired session and returns to the original screen after login', async () => {
        mockLogin();
        renderPage(<LoginPage />, '/login', '/login?next=%2Flabs%2F7%3Ftab%3Dreport&reason=session_expired');
        expect(screen.getByRole('status')).toHaveTextContent('Сессия истекла');
        const user = await fillCredentials();
        await user.keyboard('{Enter}');
        expect(await screen.findByLabelText('Current route')).toHaveTextContent('/labs/7');
    });
    it.each(['//evil.example', 'https%3A%2F%2Fevil.example', '%2Flogin'])('ignores an unsafe return path: %s', async next => {
        mockLogin();
        renderPage(<LoginPage />, '/login', `/login?next=${next}`);
        expect(screen.queryByRole('status')).not.toBeInTheDocument();
        const user = await fillCredentials();
        await user.keyboard('{Enter}');
        expect(await screen.findByLabelText('Current route')).toHaveTextContent('/dashboard');
    });
});
