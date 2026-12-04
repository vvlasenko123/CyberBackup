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

/** Причина перехода на вход, которую страница входа объясняет пользователю. */
export const SESSION_EXPIRED_REASON = 'session_expired';
const REFRESH_LOCK = 'neo-lab-auth-refresh';
const NON_RETURNABLE = /^\/(login|logout)(?:[/?#]|$)/;

/** Безопасный путь возврата после входа: только относительный путь этого приложения. */
export function safeReturnPath(value: string | null | undefined): string | null {
    if (!value || !value.startsWith('/') || value.startsWith('//') || value.includes('\\')) return null;
    // eslint-disable-next-line no-control-regex -- управляющие символы в пути возврата не допускаются
    if (/[\u0000-\u001f\u007f]/.test(value) || NON_RETURNABLE.test(value)) return null;
    return value;
}

/** Адрес страницы входа, которая после входа вернёт пользователя на текущий экран. */
export function loginRedirectPath(reason?: string, location: Pick<Location, 'pathname' | 'search' | 'hash'> = window.location) {
    const params = new URLSearchParams();
    const back = safeReturnPath(`${location.pathname ?? ''}${location.search ?? ''}${location.hash ?? ''}`);
    if (back && back !== '/') params.set('next', back);
    if (reason) params.set('reason', reason);
    const query = params.toString();
    return query ? `/login?${query}` : '/login';
}

// Refresh-токен одноразовый: вкладки одного браузера обновляют сессию по очереди,
// иначе вторая предъявит уже обменянный токен и сервер отзовёт все сессии.
// Web Locks есть в Chrome, Firefox и Safari 15.4+; без них остаётся single-flight внутри вкладки.
function withRefreshLock<T>(task: () => Promise<T>): Promise<T> {
    const locks = typeof navigator === 'undefined' ? undefined : navigator.locks;
    return locks ? locks.request(REFRESH_LOCK, task) : task();
}

export function refreshSession(): Promise<void> {
    if (pendingRefresh) return pendingRefresh;
    const previousToken = localStorage.getItem('token');
    pendingRefresh = withRefreshLock(async () => {
        // Пока ждали очередь, сессию могла обновить другая вкладка.
        const currentToken = localStorage.getItem('token');
        if (currentToken !== previousToken) {
            if (currentToken && !isSessionExpired()) return;
            throw new Error('Сессия изменена');
        }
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
    }).finally(() => { pendingRefresh = null; });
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
