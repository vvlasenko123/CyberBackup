import { useCallback, useEffect, useRef, useState } from 'react';
import axiosInstance from '../../utils/axiosInstance';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';

export type TeacherLabListItem = {
    id: string;
    title: string;
    shortDescription: string;
    difficulty: 1 | 2 | 3;
    block: string;
    maxPoints: number;
    hasFlag: boolean;
    /** 1 — персональный флаг (CB-18). */
    flagMode?: number;
    deadlineAtUtc?: string | null;
    /** Работа в архиве с этого момента (CB-21). */
    archivedAtUtc?: string | null;
    /** Работа — копия этой (CB-21). */
    sourceLaboratoryId?: string | null;
    isPublished: boolean;
    sortOrder: number;
    createDateUtc: string;
    updateDateUtc: string | null;
};

type TeacherLabsPagedResult = {
    items: TeacherLabListItem[];
    totalCount?: number;
    page?: number;
    pageSize?: number;
};

export const TEACHER_LABS_PAGE_SIZE = 100;
const LOAD_FAILED = 'Не удалось загрузить лабораторные. Проверьте связь и повторите';
const MORE_FAILED = 'Не удалось загрузить следующие работы. Повторите';

type Loaded = {
    /** Для какого фильтра загружен список и по какому запросу перезагрузки. */
    archived: boolean;
    reloadKey: number;
    items: TeacherLabListItem[];
    total: number;
    page: number;
    error: ApiErrorInfo | null;
};

const fetchPage = (archived: boolean, page: number, signal: AbortSignal) =>
    axiosInstance.get<TeacherLabsPagedResult>('/public/api/v1/teacher/laboratories', {
        params: { page, pageSize: TEACHER_LABS_PAGE_SIZE, ...(archived ? { archived: true } : {}) },
        signal,
    }).then(response => response.data);

/**
 * Список работ преподавателя с фильтром «Активные / Архив» (CB-21): прошлый запрос отменяется при смене фильтра,
 * при перезагрузке того же фильтра старый список остаётся на экране до ответа.
 */
export function useTeacherLabs(enabled: boolean) {
    const [archived, setArchived] = useState(false);
    const [reloadKey, setReloadKey] = useState(0);
    const [loaded, setLoaded] = useState<Loaded | null>(null);
    const [activeTotal, setActiveTotal] = useState<number | null>(null);
    const [loadingMore, setLoadingMore] = useState(false);
    const [moreError, setMoreError] = useState<ApiErrorInfo | null>(null);
    const moreAbort = useRef<AbortController | null>(null);

    useEffect(() => {
        if (!enabled) return;
        const controller = new AbortController();
        moreAbort.current?.abort();
        fetchPage(archived, 1, controller.signal)
            .then(data => {
                const total = data.totalCount ?? data.items.length;
                setLoaded({ archived, reloadKey, items: data.items, total, page: 1, error: null });
                setMoreError(null);
                if (!archived) setActiveTotal(total);
            })
            .catch(error => {
                const info = parseApiError(error, { fallback: LOAD_FAILED });
                if (info.isCancelled) return;
                setLoaded({ archived, reloadKey, items: [], total: 0, page: 0, error: info });
            });
        return () => controller.abort();
    }, [enabled, archived, reloadKey]);

    useEffect(() => () => moreAbort.current?.abort(), []);

    const loadMore = useCallback(async () => {
        if (!loaded || loadingMore) return;
        const controller = new AbortController();
        moreAbort.current?.abort();
        moreAbort.current = controller;
        setLoadingMore(true);
        setMoreError(null);
        try {
            const data = await fetchPage(loaded.archived, loaded.page + 1, controller.signal);
            setLoaded(prev => prev && prev.archived === loaded.archived ? {
                ...prev,
                items: [...prev.items, ...data.items.filter(item => !prev.items.some(known => known.id === item.id))],
                total: data.totalCount ?? prev.total,
                page: prev.page + 1,
            } : prev);
        } catch (error) {
            const info = parseApiError(error, { fallback: MORE_FAILED });
            if (!info.isCancelled) setMoreError(info);
        } finally {
            if (!controller.signal.aborted) setLoadingMore(false);
        }
    }, [loaded, loadingMore]);

    const current = loaded !== null && loaded.archived === archived ? loaded : null;

    return {
        archived,
        setArchived,
        /** Список текущего фильтра; null — ещё грузится (показывать скелетон). */
        items: current && !current.error ? current.items : null,
        error: current?.error ?? null,
        total: current?.total ?? 0,
        /** Идёт перезагрузка того же фильтра — список виден, но устарел. */
        refreshing: current !== null && current.reloadKey !== reloadKey,
        /** Первый ответ получен: можно убрать скелетон страницы. */
        settled: loaded !== null,
        activeTotal,
        hasMore: current !== null && !current.error && current.items.length < current.total,
        loadingMore,
        moreError,
        loadMore,
        reload: useCallback(() => setReloadKey(value => value + 1), []),
    };
}

export type TeacherLabsState = ReturnType<typeof useTeacherLabs>;
