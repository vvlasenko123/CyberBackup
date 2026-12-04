import { afterEach, expect, it, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import { API, server } from '../../test/mocks/server';
import { setSession, tokenFor } from '../../test/helpers/session';
import {
    clearSession, isSessionExpired, loginRedirectPath, logoutRequest, refreshSession, safeReturnPath,
    SESSION_EXPIRED_REASON, SessionExpiredError,
} from './session';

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

afterEach(() => vi.unstubAllGlobals());

it.each([
    ['/labs/7?tab=report#top', '/labs/7?tab=report#top'],
    ['/dashboard', '/dashboard'],
    [null, null],
    ['', null],
    ['labs', null],
    ['//evil.example/path', null],
    ['/\\evil.example', null],
    ['https://evil.example', null],
    ['/login?next=/labs', null],
    ['/logout', null],
    ['/labs\nSet-Cookie', null],
])('accepts only same-app return paths: %s', (value, expected) => {
    expect(safeReturnPath(value)).toBe(expected);
});

it('builds a login address that returns to the current screen', () => {
    expect(loginRedirectPath(SESSION_EXPIRED_REASON, { pathname: '/labs/7', search: '?tab=report', hash: '' }))
        .toBe('/login?next=%2Flabs%2F7%3Ftab%3Dreport&reason=session_expired');
    expect(loginRedirectPath(undefined, { pathname: '/', search: '', hash: '' })).toBe('/login');
    expect(loginRedirectPath(undefined, { pathname: '/login', search: '?next=/labs', hash: '' })).toBe('/login');
});

function stubLocks() {
    const names: string[] = [];
    let tail = Promise.resolve();
    const request = vi.fn((name: string, task: () => Promise<unknown>) => {
        names.push(name);
        const run = tail.then(task);
        tail = run.then(() => undefined, () => undefined);
        return run;
    });
    vi.stubGlobal('navigator', { ...navigator, locks: { request } });
    // Захват блокировки «другой вкладкой»: обновление ждёт, пока она не отпустит.
    const hold = () => {
        let release!: () => void;
        const gate = new Promise<void>(resolve => { release = resolve; });
        request('neo-lab-auth-refresh', () => gate);
        return () => release();
    };
    return { request, names, hold };
}

it('refreshes under a cross-tab lock', async () => {
    const locks = stubLocks();
    setSession();
    localStorage.setItem('expiresAt', '2000-01-01');
    server.use(http.post(`${API}/public/auth/refresh`, () => HttpResponse.json({
        accessToken: tokenFor('teacher'), expiresAt: '2099-02-01',
    })));
    await refreshSession();
    expect(locks.request).toHaveBeenCalledTimes(1);
    expect(locks.names).toEqual(['neo-lab-auth-refresh']);
    expect(localStorage.getItem('token')).toBe(tokenFor('teacher'));
});

it('skips its own refresh when another tab renewed the session while waiting for the lock', async () => {
    const locks = stubLocks();
    setSession();
    localStorage.setItem('expiresAt', '2000-01-01');
    const release = locks.hold();
    let refreshes = 0;
    server.use(http.post(`${API}/public/auth/refresh`, () => {
        refreshes++;
        return new HttpResponse(null, { status: 401 });
    }));
    const pending = refreshSession();
    // Другая вкладка обменяла refresh-токен и записала новую сессию в общий localStorage.
    localStorage.setItem('token', tokenFor('teacher'));
    localStorage.setItem('expiresAt', '2099-02-01');
    release();
    await expect(pending).resolves.toBeUndefined();
    expect(refreshes).toBe(0);
    expect(localStorage.getItem('token')).toBe(tokenFor('teacher'));
});

it('does not resurrect a session another tab ended while waiting for the lock', async () => {
    const locks = stubLocks();
    setSession();
    localStorage.setItem('expiresAt', '2000-01-01');
    const release = locks.hold();
    const pending = refreshSession();
    clearSession();
    release();
    await expect(pending).rejects.toThrow('Сессия изменена');
    expect(localStorage.getItem('token')).toBeNull();
});
