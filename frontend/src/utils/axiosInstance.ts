import axios from 'axios';
import type { InternalAxiosRequestConfig } from 'axios';
import { clearSession, isSessionExpired, refreshSession, SessionExpiredError } from '../features/auth/session';

const API_BASE = (import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5000').replace(/\/$/, '');
const axiosInstance = axios.create({
    baseURL: API_BASE,
    headers: { 'Content-Type': 'application/json' },
});

type SessionRequest = InternalAxiosRequestConfig & { sessionRetried?: boolean };

axiosInstance.interceptors.request.use(async config => {
    if (localStorage.getItem('token') && isSessionExpired()) {
        try {
            await refreshSession();
        } catch (error) {
            if (error instanceof SessionExpiredError) window.location.href = '/login';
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
            window.location.href = '/login';
            throw error;
        }
        config.sessionRetried = true;
        // Ответ со старым токеном мог прийти уже после завершения обновления.
        if (config.headers.Authorization === `Bearer ${localStorage.getItem('token')}`) {
            try {
                await refreshSession();
            } catch (refreshError) {
                if (refreshError instanceof SessionExpiredError) window.location.href = '/login';
                throw refreshError;
            }
        }
        return axiosInstance(config);
    }
);

export default axiosInstance;
