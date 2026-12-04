import { useCallback, useEffect, useState } from 'react';
import { parseApiError, type ApiErrorInfo } from '../utils/apiError';
import axiosInstance from '../utils/axiosInstance';

interface ResourceResult<T> {
    key: string;
    data: T | undefined;
    error: ApiErrorInfo | null;
}

export interface ApiResource<T> {
    /** Последний успешный ответ; при повторной загрузке остаётся прежним до нового ответа. */
    data: T | undefined;
    /** Ошибка последнего запроса (уже разобранная), пока идёт новый запрос — null. */
    error: ApiErrorInfo | null;
    loading: boolean;
    /** Повторить тот же запрос (кнопка «Повторить» у ErrorBanner). */
    reload: () => void;
}

/**
 * GET-запрос одного независимого блока экрана: своё состояние загрузки, своя ошибка и повтор.
 * Смена адреса и уход со страницы отменяют прежний запрос (AbortController), поэтому
 * побеждает ответ последнего адреса. `url = null` — запрос не нужен (например, не та роль).
 * Состояние загрузки вычисляется из ключа запроса, а не выставляется в эффекте: без лишнего рендера.
 */
export function useApiResource<T>(url: string | null, fallback: string): ApiResource<T> {
    const [attempt, setAttempt] = useState(0);
    const [result, setResult] = useState<ResourceResult<T> | null>(null);
    const key = url === null ? null : `${attempt}|${url}`;

    useEffect(() => {
        if (url === null || key === null) return;
        const controller = new AbortController();
        axiosInstance.get<T>(url, { signal: controller.signal })
            .then(response => {
                if (!controller.signal.aborted) setResult({ key, data: response.data, error: null });
            })
            .catch(error => {
                const info = parseApiError(error, { fallback });
                if (info.isCancelled || controller.signal.aborted) return;
                setResult(previous => ({ key, data: previous?.data, error: info }));
            });
        return () => controller.abort();
    }, [key, url, fallback]);

    const reload = useCallback(() => setAttempt(value => value + 1), []);
    const loading = key !== null && result?.key !== key;

    return {
        data: result?.data,
        error: loading ? null : result?.error ?? null,
        loading,
        reload,
    };
}
