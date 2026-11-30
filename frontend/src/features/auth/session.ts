import { storeSession } from './auth';

const API_BASE = (import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5000').replace(/\/$/, '');
let pendingRefresh: Promise<void> | null = null;

export function clearSession() {
    for (const key of ['token', 'expiresAt', 'refreshToken', 'refreshTokenExpiresAt',
        'user_id', 'user_role', 'user_name', 'must_change_password']) localStorage.removeItem(key);
}

export function isSessionExpired() {
    const expiry = Date.parse(localStorage.getItem('expiresAt') ?? '');
    return !Number.isFinite(expiry) || expiry <= Date.now();
}

export class SessionExpiredError extends Error {}

export function refreshSession(): Promise<void> {
    if (pendingRefresh) return pendingRefresh;
    const previousToken = localStorage.getItem('token');
    pendingRefresh = (async () => {
        const response = await fetch(`${API_BASE}/public/auth/refresh`, {
            method: 'POST', credentials: 'include',
            headers: { 'Content-Type': 'application/json' }, body: '{}',
        });
        // Не восстанавливаем сессию после выхода или смены аккаунта.
        if (localStorage.getItem('token') !== previousToken) throw new Error('Сессия изменена');
        if (response.status === 401 || response.status === 403) {
            clearSession();
            throw new SessionExpiredError('Сессия истекла');
        }
        if (!response.ok) throw new Error('Не удалось продлить сессию');
        const data = await response.json();
        if (localStorage.getItem('token') !== previousToken) throw new Error('Сессия изменена');
        storeSession(data);
    })().finally(() => { pendingRefresh = null; });
    return pendingRefresh;
}

export async function logoutRequest() {
    clearSession();
    const response = await fetch(`${API_BASE}/public/auth/logout`, {
        method: 'POST', credentials: 'include',
        headers: { 'Content-Type': 'application/json' }, body: '{}',
    });
    if (!response.ok) throw new Error('Не удалось завершить сессию');
}
