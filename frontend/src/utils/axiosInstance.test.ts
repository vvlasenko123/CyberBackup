import { describe, expect, it, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import axiosInstance from './axiosInstance';
import { SessionExpiredError } from '../features/auth/session';
import { API, server } from '../test/mocks/server';
import { setSession, tokenFor } from '../test/helpers/session';

// Вход с возвратом на исходный экран и объяснением, почему нужно войти снова.
const EXPIRED_LOGIN = '/login?next=%2Flabs%2F7%3Ftab%3Dreport&reason=session_expired';

describe('axiosInstance', () => {
    it.each([false, true])('sets authorization only for an active session: %s', async authenticated => {
        if (authenticated) setSession();
        let authorization: string | null = null;
        server.use(http.get(`${API}/test-resource`, ({ request }) => {
            authorization = request.headers.get('Authorization');
            return HttpResponse.json({ value: 42 });
        }));
        const response = await axiosInstance.get('/test-resource');
        expect(response.data).toEqual({ value: 42 });
        expect(authorization).toBe(authenticated ? `Bearer ${tokenFor()}` : null);
    });
    it('propagates a server error without clearing the session', async () => {
        setSession();
        server.use(http.get(`${API}/test-resource`, () => new HttpResponse(null, { status: 500 })));
        await expect(axiosInstance.get('/test-resource')).rejects.toMatchObject({ response: { status: 500 } });
        expect(localStorage.getItem('token')).toBe(tokenFor());
        expect(localStorage.getItem('user_role')).toBe('student');
    });
});

describe('session lifecycle', () => {
    it('uses the current token on every request, including after removal', async () => {
        const headers: (string | null)[] = [];
        server.use(http.get(`${API}/test-resource`, ({ request }) => {
            headers.push(request.headers.get('Authorization'));
            return HttpResponse.json({});
        }));
        setSession();
        await axiosInstance.get('/test-resource');
        localStorage.setItem('token', tokenFor('teacher'));
        await axiosInstance.get('/test-resource');
        localStorage.removeItem('token');
        await axiosInstance.get('/test-resource');
        expect(headers).toEqual([`Bearer ${tokenFor()}`, `Bearer ${tokenFor('teacher')}`, null]);
    });
    it('clears authentication on 401 and requests a login redirect', async () => {
        setSession();
        localStorage.setItem('theme', 'dark');
        const location = { href: '/labs/7?tab=report', pathname: '/labs/7', search: '?tab=report', hash: '' };
        const originalWindow = window;
        vi.stubGlobal('window', new Proxy(originalWindow, {
            get(target, key) { return key === 'location' ? location : Reflect.get(target, key); },
        }));
        server.use(
            http.get(`${API}/test-resource`, () => new HttpResponse(null, { status: 401 })),
            http.post(`${API}/public/auth/refresh`, () => new HttpResponse(null, { status: 401 })),
        );
        await expect(axiosInstance.get('/test-resource')).rejects.toThrow('Сессия истекла');
        expect(location.href).toBe(EXPIRED_LOGIN);
        for (const key of ['token', 'expiresAt', 'user_role', 'user_name']) {
            expect(localStorage.getItem(key)).toBeNull();
        }
        expect(localStorage.getItem('theme')).toBe('dark');
    });
    it.each([403, 503])('preserves the session on HTTP %s', async status => {
        setSession();
        server.use(http.get(`${API}/test-resource`, () => new HttpResponse(null, { status })));
        await expect(axiosInstance.get('/test-resource')).rejects.toMatchObject({ response: { status } });
        expect(localStorage.getItem('token')).toBe(tokenFor());
        expect(window.location.pathname).toBe('/');
    });
    it('preserves the session on a network failure', async () => {
        setSession();
        server.use(http.get(`${API}/test-resource`, () => HttpResponse.error()));
        await expect(axiosInstance.get('/test-resource')).rejects.toThrow();
        expect(localStorage.getItem('token')).toBe(tokenFor());
    });
});


it('refreshes once for concurrent expired requests before sending them', async () => {
    setSession();
    localStorage.setItem('expiresAt', '2000-01-01');
    let refreshes = 0;
    const headers: (string | null)[] = [];
    server.use(
        http.post(`${API}/public/auth/refresh`, async ({ request }) => {
            refreshes++;
            expect(request.credentials).toBe('include');
            await new Promise(resolve => setTimeout(resolve, 20));
            return HttpResponse.json({ accessToken: tokenFor('teacher'), expiresAt: '2099-01-01' });
        }),
        http.get(`${API}/test-resource`, ({ request }) => {
            headers.push(request.headers.get('Authorization'));
            return HttpResponse.json({});
        }),
    );
    await Promise.all([axiosInstance.get('/test-resource'), axiosInstance.get('/test-resource')]);
    expect(refreshes).toBe(1);
    expect(headers).toEqual([`Bearer ${tokenFor('teacher')}`, `Bearer ${tokenFor('teacher')}`]);
    expect(localStorage.getItem('user_role')).toBe('teacher');
});

it('refreshes after a 401 and retries a POST with its original body', async () => {
    setSession();
    const bodies: unknown[] = [];
    server.use(
        http.post(`${API}/public/auth/refresh`, () => HttpResponse.json({
            accessToken: tokenFor('teacher'), expiresAt: '2099-01-01', mustChangePassword: true,
        })),
        http.post(`${API}/test-resource`, async ({ request }) => {
            bodies.push(await request.json());
            return request.headers.get('Authorization') === `Bearer ${tokenFor()}`
                ? new HttpResponse(null, { status: 401 }) : HttpResponse.json({ saved: true });
        }),
    );
    await expect(axiosInstance.post('/test-resource', { value: 42 })).resolves.toMatchObject({ data: { saved: true } });
    expect(bodies).toEqual([{ value: 42 }, { value: 42 }]);
    expect(localStorage.getItem('must_change_password')).toBe('true');
});

it.each([500, 503, 'network'] as const)('preserves credentials if refresh fails temporarily: %s', async status => {
    setSession();
    localStorage.setItem('expiresAt', '2000-01-01');
    server.use(http.post(`${API}/public/auth/refresh`, () => status === 'network'
        ? HttpResponse.error() : new HttpResponse(null, { status })));
    await expect(axiosInstance.get('/test-resource')).rejects.toThrow();
    expect(localStorage.getItem('token')).toBe(tokenFor());
});

it('does not restore credentials when logout happens during refresh', async () => {
    setSession();
    localStorage.setItem('expiresAt', '2000-01-01');
    server.use(http.post(`${API}/public/auth/refresh`, () => {
        localStorage.clear();
        return HttpResponse.json({ accessToken: tokenFor('teacher'), expiresAt: '2099-01-01' });
    }));
    await expect(axiosInstance.get('/test-resource')).rejects.toThrow('Сессия изменена');
    expect(localStorage.getItem('token')).toBeNull();
});

it('stops after one retry when the refreshed token is also rejected', async () => {
    setSession();
    const location = { href: '/labs/7?tab=report', pathname: '/labs/7', search: '?tab=report', hash: '' };
    const originalWindow = window;
    vi.stubGlobal('window', new Proxy(originalWindow, {
        get(target, key) { return key === 'location' ? location : Reflect.get(target, key); },
    }));
    let refreshes = 0;
    server.use(
        http.post(`${API}/public/auth/refresh`, () => {
            refreshes++;
            return HttpResponse.json({ accessToken: tokenFor('teacher'), expiresAt: '2099-01-01' });
        }),
        http.get(`${API}/test-resource`, () => new HttpResponse(null, { status: 401 })),
    );
    await expect(axiosInstance.get('/test-resource')).rejects.toMatchObject({ response: { status: 401 } });
    expect(refreshes).toBe(1);
    expect(location.href).toBe(EXPIRED_LOGIN);
    expect(localStorage.getItem('token')).toBeNull();
});

it('redirects to login with a return path when an expired session cannot be refreshed before a request', async () => {
    setSession();
    localStorage.setItem('expiresAt', '2000-01-01');
    const location = { href: '/labs/7?tab=report', pathname: '/labs/7', search: '?tab=report', hash: '' };
    const originalWindow = window;
    vi.stubGlobal('window', new Proxy(originalWindow, {
        get(target, key) { return key === 'location' ? location : Reflect.get(target, key); },
    }));
    let resourceCalls = 0;
    server.use(
        http.post(`${API}/public/auth/refresh`, () => HttpResponse.json(
            { code: 'auth.session_expired', message: 'Сессия истекла. Войдите снова' }, { status: 401 })),
        http.get(`${API}/test-resource`, () => { resourceCalls++; return HttpResponse.json({}); }),
    );
    await expect(axiosInstance.get('/test-resource')).rejects.toBeInstanceOf(SessionExpiredError);
    expect(location.href).toBe(EXPIRED_LOGIN);
    expect(resourceCalls).toBe(0);
    expect(localStorage.getItem('token')).toBeNull();
});
