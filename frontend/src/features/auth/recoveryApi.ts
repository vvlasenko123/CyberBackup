import axiosInstance from '../../utils/axiosInstance';
import { API_TIMEOUT_MS, apiRequestErrorFrom } from '../../utils/apiError';

const API_BASE = import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5000';
const AUTH_URL = `${API_BASE}/public/auth`;

/** Коды отказа по ссылке из письма (backend/docs/API_ERRORS.md). */
export const LINK_ERROR_CODES = ['auth.link_expired', 'auth.link_used', 'auth.link_invalid'] as const;
export type LinkErrorCode = typeof LINK_ERROR_CODES[number];
export const isLinkErrorCode = (code: string): code is LinkErrorCode =>
    (LINK_ERROR_CODES as readonly string[]).includes(code);

/** Таймаут запроса плюс отмена при уходе со страницы (без AbortSignal.any — его нет в Safari 16). */
function requestSignal(signal?: AbortSignal): AbortSignal {
    const timeout = AbortSignal.timeout(API_TIMEOUT_MS);
    if (!signal) return timeout;
    const controller = new AbortController();
    const follow = (source: AbortSignal) => {
        if (source.aborted) controller.abort(source.reason);
        else source.addEventListener('abort', () => controller.abort(source.reason), { once: true });
    };
    follow(signal);
    follow(timeout);
    return controller.signal;
}

async function send(path: string, body: unknown, signal?: AbortSignal): Promise<Response> {
    const response = await fetch(`${AUTH_URL}${path}`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(body),
        signal: requestSignal(signal),
    });
    if (!response.ok) throw await apiRequestErrorFrom(response);
    return response;
}

/** Запросить письмо со ссылкой. Ответ одинаков для любого адреса. */
export async function requestPasswordReset(email: string, signal?: AbortSignal): Promise<void> {
    await send('/password/forgot', { email }, signal);
}

/** Проверить ссылку перед показом формы; возвращает срок её действия. */
export async function validateResetToken(token: string, signal?: AbortSignal): Promise<{ expiresAt: string | null }> {
    const response = await fetch(`${AUTH_URL}/password/reset/validate?token=${encodeURIComponent(token)}`, {
        signal: requestSignal(signal),
        // Ссылка одноразовая и секретная: ответ не кэшируется и не отправляет Referer
        cache: 'no-store',
        referrerPolicy: 'no-referrer',
    });
    if (!response.ok) throw await apiRequestErrorFrom(response);
    const data = await response.json() as { expiresAt?: unknown };
    return { expiresAt: typeof data.expiresAt === 'string' ? data.expiresAt : null };
}

/** Задать новый пароль по ссылке. После успеха все сессии пользователя завершены. */
export async function resetPassword(token: string, newPassword: string, signal?: AbortSignal): Promise<void> {
    await send('/password/reset', { token, newPassword }, signal);
}

/** Подтвердить адрес по ссылке из письма. */
export async function confirmEmail(token: string, signal?: AbortSignal): Promise<void> {
    await send('/email/confirm', { token }, signal);
}

/** Повторно отправить письмо подтверждения на адрес текущего пользователя (нужна сессия). */
export async function resendEmailConfirmation(): Promise<void> {
    await axiosInstance.post('/public/auth/email/confirmation/resend', {});
}

/**
 * Токен из ссылки письма: во фрагменте (#token=…, не уходит на сервер и в Referer) или, для совместимости, в запросе.
 */
export function readLinkToken(hash: string, search: string): string | null {
    const fromHash = new URLSearchParams(hash.startsWith('#') ? hash.slice(1) : hash).get('token');
    const token = fromHash ?? new URLSearchParams(search).get('token');
    return token && /^[A-Za-z0-9_-]{20,128}$/.test(token) ? token : null;
}
