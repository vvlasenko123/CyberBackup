import { useEffect, useState } from 'react';
import axiosInstance from '../../utils/axiosInstance';
import { REVIEW_SUMMARY_URL, type ReviewSummary } from './reviewApi';

/**
 * Счётчик «ждут проверки» для пункта меню: одна агрегирующая выборка сводки очереди.
 * Обновляется при переходах (после решения по отчёту число меняется); прежний запрос отменяется.
 * Ошибка счётчика не мешает меню — просто нет числа.
 */
export function useReviewPendingCount(enabled: boolean, pathname: string): number | null {
    const [count, setCount] = useState<number | null>(null);
    // Переход внутри экрана проверки (следующая работа) — тоже повод обновить
    const key = enabled ? pathname : null;

    useEffect(() => {
        if (key === null) return;
        const controller = new AbortController();
        axiosInstance.get<ReviewSummary>(REVIEW_SUMMARY_URL, { signal: controller.signal })
            .then(response => { if (!controller.signal.aborted) setCount(response.data.pending); })
            .catch(() => { /* счётчик необязателен */ });
        return () => controller.abort();
    }, [key]);

    return enabled ? count : null;
}
