import { expect, it } from 'vitest';
import { http, HttpResponse } from 'msw';
import { API, server } from '../../test/mocks/server';
import { setSession, tokenFor } from '../../test/helpers/session';
import { clearSession, isSessionExpired, logoutRequest, refreshSession, SessionExpiredError } from './session';

it('clears all authentication data while preserving unrelated preferences', () => {
    setSession();
    localStorage.setItem('refreshToken', 'legacy');
    localStorage.setItem('refreshTokenExpiresAt', '2099-01-01');
    localStorage.setItem('theme', 'dark');
    clearSession();
    expect({ ...localStorage }).toEqual({ theme: 'dark' });
});

it.each([null, 'invalid', '2000-01-01', '2099-01-01'])('checks expiry before refreshing: %s', expiry => {
    if (expiry) localStorage.setItem('expiresAt', expiry);
    expect(isSessionExpired()).toBe(expiry !== '2099-01-01');
});

it.each([401, 403])('clears credentials only after definitive refresh rejection: %s', async status => {
    setSession();
    server.use(http.post(`${API}/public/auth/refresh`, () => new HttpResponse(null, { status })));
    await expect(refreshSession()).rejects.toBeInstanceOf(SessionExpiredError);
    expect(localStorage.getItem('token')).toBeNull();
    expect(localStorage.getItem('user_id')).toBeNull();
    expect(localStorage.getItem('must_change_password')).toBeNull();
});

it('allows a fresh attempt after a temporary refresh failure', async () => {
    setSession();
    server.use(http.post(`${API}/public/auth/refresh`, () => new HttpResponse(null, { status: 503 })));
    await expect(refreshSession()).rejects.toThrow();
    expect(localStorage.getItem('token')).toBe(tokenFor());
    server.use(http.post(`${API}/public/auth/refresh`, () => HttpResponse.json({
        accessToken: tokenFor('teacher'), expiresAt: '2099-02-01',
    })));
    await refreshSession();
    expect(localStorage.getItem('token')).toBe(tokenFor('teacher'));
    expect(localStorage.getItem('expiresAt')).toBe('2099-02-01');
});

it.each([null, {}, { accessToken: 'broken', expiresAt: '2099-01-01' }])('preserves the current session on malformed refresh data: %j', async data => {
    setSession();
    server.use(http.post(`${API}/public/auth/refresh`, () => HttpResponse.json(data)));
    await expect(refreshSession()).rejects.toThrow('Некорректная авторизация');
    expect(localStorage.getItem('token')).toBe(tokenFor());
    expect(localStorage.getItem('user_role')).toBe('student');
});

it('does not overwrite another account if it changes during refresh', async () => {
    setSession();
    server.use(http.post(`${API}/public/auth/refresh`, () => {
        setSession('admin');
        return HttpResponse.json({ accessToken: tokenFor('teacher'), expiresAt: '2099-02-01' });
    }));
    await expect(refreshSession()).rejects.toThrow('Сессия изменена');
    expect(localStorage.getItem('token')).toBe(tokenFor('admin'));
    expect(localStorage.getItem('user_role')).toBe('admin');
});

it.each([204, 503])('logout clears local credentials and sends cookie credentials even if the server returns %s', async status => {
    setSession();
    let credentials: RequestCredentials | undefined;
    let body: unknown;
    server.use(http.post(`${API}/public/auth/logout`, async ({ request }) => {
        credentials = request.credentials;
        body = await request.json();
        return new HttpResponse(null, { status });
    }));
    const logout = logoutRequest();
    expect(localStorage.getItem('token')).toBeNull();
    if (status === 204) await expect(logout).resolves.toBeUndefined();
    else await expect(logout).rejects.toThrow('Не удалось завершить сессию');
    expect(credentials).toBe('include');
    expect(body).toEqual({});
});
