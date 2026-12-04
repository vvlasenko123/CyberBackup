import { API_TIMEOUT_MS, apiRequestErrorFrom } from '../../utils/apiError';

const API_BASE = import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5000';
const API_URL = `${API_BASE}/public/auth`;

export interface LoginResponse {
    accessToken: string;
    expiresAt: string;
    mustChangePassword?: boolean;
}

const parseJwt = (token: string) => {
    try {
        return JSON.parse(atob(token.split('.')[1]));
    } catch {
        return null;
    }
};

const fetchFullName = async (userId: string, token: string): Promise<string | null> => {
    if (!userId) return null;
    try {
        const response = await fetch(`${API_BASE}/public/api/v1/user/get/${userId}`, {
            headers: { 'Authorization': `Bearer ${token}` },
        });
        if (!response.ok) return null;
        const data = await response.json();
        return data.fullName || null;
    } catch {
        return null;
    }
};

export const loginRequest = async (
    email: string,
    password: string
): Promise<LoginResponse> => {
    const response = await fetch(`${API_URL}/login`, {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ email, password }),
        // Без ответа за 30 с fetch отклоняется TimeoutError — форма покажет «Сервер долго не отвечает»
        signal: AbortSignal.timeout(API_TIMEOUT_MS),
    });

    if (!response.ok) {
        // ApiRequestError: message — текст для пользователя, info — код, остаток попыток, traceId
        throw await apiRequestErrorFrom(response, { fallback: 'Не удалось войти. Повторите попытку' });
    }

    const data: LoginResponse = await response.json();

    storeSession(data);

    const userId = localStorage.getItem('user_id')!;
    const fullName = await fetchFullName(userId, data.accessToken);
    localStorage.setItem('user_name', fullName ?? email);
    return data;
};

export function storeSession(data: LoginResponse) {
    const jwtPayload = parseJwt(data?.accessToken);
    if (!jwtPayload || typeof jwtPayload.sub !== 'string' || !jwtPayload.sub
        || !['student', 'teacher', 'admin', 'superadmin'].includes(jwtPayload.role)
        || typeof data.expiresAt !== 'string' || !Number.isFinite(Date.parse(data.expiresAt))) {
        throw new Error('Некорректная авторизация');
    }
    let userRole = 'student';
    if (jwtPayload?.role === 'teacher') userRole = 'teacher';
    if (jwtPayload?.role === 'admin' || jwtPayload?.role === 'superadmin') userRole = 'admin';

    const userId = jwtPayload?.sub || '';

    localStorage.setItem('token', data.accessToken);
    localStorage.setItem('expiresAt', data.expiresAt);
    localStorage.setItem('user_id', userId);
    localStorage.setItem('user_role', userRole);
    localStorage.setItem('must_change_password', data.mustChangePassword ? 'true' : 'false');
}
