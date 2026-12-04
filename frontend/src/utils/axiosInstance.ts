import axios from 'axios';
import type { InternalAxiosRequestConfig } from 'axios';
import {
    clearSession, isSessionExpired, loginRedirectPath, refreshSession, SESSION_EXPIRED_REASON, SessionExpiredError,
} from '../features/auth/session';
import { API_TIMEOUT_MS, reportConnection, reportRequestFailure } from './apiError';
import { noteServerDate } from './serverClock';

const API_BASE = (import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5000').replace(/\/$/, '');
const axiosInstance = axios.create({
    baseURL: API_BASE,
    // Без таймаута зависший запрос держит экран в загрузке бесконечно; загрузки файлов задают свой UPLOAD_TIMEOUT_MS
    timeout: API_TIMEOUT_MS,
    headers: { 'Content-Type': 'application/json' },
});

type SessionRequest = InternalAxiosRequestConfig & { sessionRetried?: boolean };

// После входа пользователь вернётся на этот же экран и увидит, почему пришлось войти снова.
function redirectToLogin() {
    window.location.href = loginRedirectPath(SESSION_EXPIRED_REASON);
}

axiosInstance.interceptors.request.use(async config => {
    if (localStorage.getItem('token') && isSessionExpired()) {
        try {
            await refreshSession();
        } catch (error) {
            if (error instanceof SessionExpiredError) redirectToLogin();
            throw error;
        }
    }
    const token = localStorage.getItem('token');
    if (token) config.headers.Authorization = `Bearer ${token}`;
    else delete config.headers.Authorization;
    return config;
});

axiosInstance.interceptors.response.use(
    response => response,
    async error => {
        const config: SessionRequest | undefined = error.config;
        if (error.response?.status !== 401 || !config || !localStorage.getItem('token')) throw error;
        if (config.sessionRetried) {
            clearSession();
            redirectToLogin();
            throw error;
        }
        config.sessionRetried = true;
        // Ответ со старым токеном мог прийти уже после завершения обновления.
        if (config.headers.Authorization === `Bearer ${localStorage.getItem('token')}`) {
            try {
                await refreshSession();
            } catch (refreshError) {
                if (refreshError instanceof SessionExpiredError) redirectToLogin();
                throw refreshError;
            }
        }
        return axiosInstance(config);
    }
);

// Общий сигнал о связи для тоста в AppLayout; ошибку не меняет, экраны разбирают её через parseApiError
axiosInstance.interceptors.response.use(
    response => {
        reportConnection('restored');
        // С6: сроки считаются по часам сервера, а не устройства
        noteServerDate(response.headers?.date);
        return response;
    },
    error => {
        reportRequestFailure(error);
        throw error;
    }
);

export default axiosInstance;
