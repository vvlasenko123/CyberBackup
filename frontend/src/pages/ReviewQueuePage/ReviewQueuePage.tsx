import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import CustomSelect from '../../components/CustomSelect/CustomSelect';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { useApiResource } from '../../hooks/useApiResource';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import axiosInstance from '../../utils/axiosInstance';
import { plural } from '../../features/labs/labStatus';
import {
    readReviewFilters, REVIEW_TABS, versionLabel, reviewListUrl, reviewPathOf, reviewSummaryUrl, waitingDuration,
    type PagedResult, type ReviewFilters, type ReviewSummary, type ReviewTab, type TeacherReportListItem,
} from '../../features/review/reviewApi';
import type { ReviewQueueState } from '../TeacherReportDetailPage/reviewQueue';
import { ReviewQueueHeroSkeleton, ReviewQueueTableSkeleton } from './ReviewQueueSkeleton';
import '../../components/HeroPanel/HeroPanel.css';
import './ReviewQueuePage.css';

const QUEUE_TEXT = {
    kicker: 'Очередь проверки',
    title: (count: number) => count === 0
        ? 'Новых работ нет'
        : `${count} ${plural(count, ['работа ждёт', 'работы ждут', 'работ ждут'])} проверки`,
    sub: 'Сначала самые старые. После «Принять» или «Нужны правки» откроется следующая работа из этого списка.',
    subEmpty: 'Все сданные работы проверены. Новые появятся здесь, как только студенты загрузят отчёты.',
    longWait: (count: number, days: number) => `${count} ${plural(count, ['ждёт', 'ждут', 'ждут'])} дольше ${days} ${plural(days, ['дня', 'дней', 'дней'])}`,
    start: 'Начать с самой старой',
    tabsLabel: 'Статус отчётов',
    search: 'Студент или работа',
    searchPlaceholder: 'ФИО или работа',
    allGroups: 'Все группы',
    allLabs: 'Все работы',
    otherLab: 'Выбранная работа',
    groupLabel: 'Группа',
    labLabel: 'Работа',
    columns: { student: 'Студент', group: 'Группа', lab: 'Работа', version: 'Версия', waiting: 'Ждёт', submitted: 'Сдан', action: 'Действие' },
    sortOldest: 'Сначала старые',
    sortNewest: 'Сначала новые',
    // Видимый текст кнопки — текущий порядок; подсказка говорит, что сделает нажатие
    sortHintToNewest: 'Нажмите, чтобы сначала показать новые',
    sortHintToOldest: 'Нажмите, чтобы сначала показать старые',
    check: 'Проверить',
    open: 'Открыть',
    more: 'Показать ещё',
    moreLoading: 'Загружаем…',
    shown: (shown: number, total: number) => `Показано ${shown} из ${total}`,
    loadError: 'Не удалось загрузить очередь. Проверьте соединение и попробуйте снова.',
    moreError: 'Не удалось загрузить следующие работы. Попробуйте снова.',
    summaryError: 'Не удалось посчитать работы в очереди.',
    emptyPending: 'Все работы проверены',
    emptyPendingHint: 'Когда студент загрузит отчёт или исправление, работа появится здесь.',
    emptyFiltered: 'По этим фильтрам работ нет',
    emptyFilteredHint: 'Измените поиск, группу или работу.',
    emptyTab: 'Здесь пока пусто',
    reset: 'Сбросить фильтры',
} as const;

const DATE = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short' });
const SEARCH_DELAY_MS = 300;

const initialsOf = (name: string) => name.split(/\s+/).filter(Boolean).slice(0, 2).map(part => part[0]?.toUpperCase() ?? '').join('') || '?';
const AVATAR_TONES = 6;
const avatarTone = (id: string) => [...id].reduce((sum, char) => sum + char.charCodeAt(0), 0) % AVATAR_TONES;

interface Group { id: string; name: string }
interface LabOption { id: string; title: string }

interface ListState {
    key: string;
    items: TeacherReportListItem[];
    total: number;
    page: number;
}

export default function ReviewQueuePage() {
    const navigate = useNavigate();
    const [searchParams, setSearchParams] = useSearchParams();
    const filters = useMemo(() => readReviewFilters(searchParams), [searchParams]);
    const listKey = reviewListUrl(filters, 1);

    const [list, setList] = useState<ListState | null>(null);
    const [listError, setListError] = useState<{ key: string; info: ApiErrorInfo } | null>(null);
    const [moreState, setMoreState] = useState<'idle' | 'loading'>('idle');
    const [moreError, setMoreError] = useState<ApiErrorInfo | null>(null);
    const [attempt, setAttempt] = useState(0);
    const requestRef = useRef<AbortController | null>(null);

    const hasScope = Boolean(filters.group || filters.lab || filters.q);
    const scoped = useApiResource<ReviewSummary>(reviewSummaryUrl(filters), QUEUE_TEXT.summaryError);
    // Число в шапке — без фильтров (как в меню); без фильтров второй запрос не нужен
    const unscoped = useApiResource<ReviewSummary>(hasScope ? reviewSummaryUrl({ ...filters, group: '', lab: '', q: '' }) : null, QUEUE_TEXT.summaryError);
    const summary = scoped;
    const overall = hasScope ? unscoped : scoped;
    const groups = useApiResource<Group[]>('/public/api/v1/teacher/groups', '');
    const labs = useApiResource<PagedResult<LabOption>>('/public/api/v1/teacher/laboratories?page=1&pageSize=100', '');

    // Первая страница: смена фильтров отменяет прежний запрос — в таблице всегда ответ на последние фильтры
    useEffect(() => {
        requestRef.current?.abort();
        const controller = new AbortController();
        requestRef.current = controller;
        axiosInstance.get<PagedResult<TeacherReportListItem>>(listKey, { signal: controller.signal })
            .then(response => {
                if (controller.signal.aborted) return;
                setList({ key: listKey, items: response.data.items ?? [], total: response.data.totalCount ?? 0, page: 1 });
                setListError(null);
            })
            .catch(error => {
                const info = parseApiError(error, { fallback: QUEUE_TEXT.loadError });
                if (info.isCancelled || controller.signal.aborted) return;
                setListError({ key: listKey, info });
            });
        return () => controller.abort();
    }, [listKey, attempt]);

    const loading = list?.key !== listKey && listError?.key !== listKey;
    const error = listError?.key === listKey ? listError.info : null;
    const items = list?.key === listKey ? list.items : [];
    const total = list?.key === listKey ? list.total : 0;

    const loadMore = async () => {
        if (!list || moreState === 'loading') return;
        setMoreState('loading');
        setMoreError(null);
        const nextPage = list.page + 1;
        const controller = new AbortController();
        requestRef.current = controller;
        try {
            const response = await axiosInstance.get<PagedResult<TeacherReportListItem>>(reviewListUrl(filters, nextPage), { signal: controller.signal });
            if (controller.signal.aborted) return;
            setList(previous => previous && previous.key === listKey ? {
                ...previous,
                items: [...previous.items, ...response.data.items.filter(item => !previous.items.some(known => known.reportId === item.reportId))],
                total: response.data.totalCount,
                page: nextPage,
            } : previous);
        } catch (err) {
            const info = parseApiError(err, { fallback: QUEUE_TEXT.moreError });
            if (!info.isCancelled) setMoreError(info);
        } finally {
            setMoreState('idle');
        }
    };

    const update = useCallback((patch: Partial<ReviewFilters>) => {
        const next = { ...readReviewFilters(searchParams), ...patch };
        setSearchParams(new URL(reviewPathOf(next), window.location.origin).searchParams, { replace: true });
        setMoreError(null);
    }, [searchParams, setSearchParams]);

    // Поиск: поле обновляется сразу, адрес и запрос — после паузы в наборе
    const [searchDraft, setSearchDraft] = useState(filters.q);
    const [draftSource, setDraftSource] = useState(filters.q);
    if (filters.q !== draftSource) {
        setDraftSource(filters.q);
        setSearchDraft(filters.q);
    }
    useEffect(() => {
        if (searchDraft === filters.q) return;
        const timer = window.setTimeout(() => update({ q: searchDraft }), SEARCH_DELAY_MS);
        return () => window.clearTimeout(timer);
    }, [searchDraft, filters.q, update]);

    const openReport = (reportId: string) => {
        const state: ReviewQueueState = { queue: items.map(item => item.reportId), from: reviewPathOf(filters) };
        navigate(`/teacher/reports/${reportId}`, { state });
    };

    const pendingTotal = overall.data?.pending ?? 0;
    const isDefaultQueue = filters.tab === 'pending' && filters.sort === 'oldest';
    const waitingColumn = filters.tab === 'pending';
    const sortOldest = filters.sort === 'oldest';
    // Группа из адреса, которой нет в списке (например, чужая ссылка), всё равно видна в поле
    const groupOptions = [
        { value: '', label: QUEUE_TEXT.allGroups },
        ...(filters.group && !groups.data?.some(group => group.name === filters.group) ? [{ value: filters.group, label: filters.group }] : []),
        ...(groups.data ?? []).map(group => ({ value: group.name, label: group.name })),
    ];
    const labOptions = [
        { value: '', label: QUEUE_TEXT.allLabs },
        ...(filters.lab && !labs.data?.items?.some(lab => lab.id === filters.lab) ? [{ value: filters.lab, label: QUEUE_TEXT.otherLab }] : []),
        ...(labs.data?.items ?? []).map(lab => ({ value: lab.id, label: lab.title })),
    ];

    return (
        <div className="rq-page">
            {overall.loading && !overall.data ? <ReviewQueueHeroSkeleton /> : (
                <section className="hero-panel rq-hero" aria-labelledby="rq-hero-title">
                    <div className="rq-hero__copy">
                        <p className="hero-panel__kicker">{QUEUE_TEXT.kicker}</p>
                        <h2 className="hero-panel__title" id="rq-hero-title">{QUEUE_TEXT.title(pendingTotal)}</h2>
                        <p className="hero-panel__sub">
                            {pendingTotal === 0 ? QUEUE_TEXT.subEmpty : QUEUE_TEXT.sub}
                            {overall.data && overall.data.pendingLong > 0 && (
                                <> <strong className="rq-hero__long">{QUEUE_TEXT.longWait(overall.data.pendingLong, overall.data.longWaitDays)}.</strong></>
                            )}
                        </p>
                    </div>
                    {isDefaultQueue && items.length > 0 && (
                        <button type="button" className="hero-panel__primary rq-hero__start" onClick={() => openReport(items[0].reportId)}>
                            {QUEUE_TEXT.start}
                        </button>
                    )}
                </section>
            )}

            <div className="rq-toolbar">
                <div className="rq-tabs" role="group" aria-label={QUEUE_TEXT.tabsLabel}>
                    {REVIEW_TABS.map(tab => (
                        <button key={tab.id} type="button" aria-pressed={filters.tab === tab.id}
                            className={`rq-tab${filters.tab === tab.id ? ' rq-tab--active' : ''}`}
                            onClick={() => update({ tab: tab.id as ReviewTab })}>
                            {tab.label}
                            {summary.data && <span className="rq-tab__count">{tab.count(summary.data)}</span>}
                        </button>
                    ))}
                </div>
                <div className="rq-filters">
                    <label className="rq-search">
                        <span className="rq-visually-hidden">{QUEUE_TEXT.search}</span>
                        <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true">
                            <circle cx="11" cy="11" r="7" /><path d="m20 20-3.5-3.5" />
                        </svg>
                        <input type="search" value={searchDraft} placeholder={QUEUE_TEXT.searchPlaceholder} enterKeyHint="search"
                            onChange={event => setSearchDraft(event.target.value)}
                            onKeyDown={event => { if (event.key === 'Enter') update({ q: searchDraft }); }} />
                    </label>
                    <CustomSelect className="rq-select" aria-label={QUEUE_TEXT.groupLabel} value={filters.group}
                        onChange={value => update({ group: value })} options={groupOptions} />
                    <CustomSelect className="rq-select" aria-label={QUEUE_TEXT.labLabel} value={filters.lab}
                        onChange={value => update({ lab: value })} options={labOptions} />
                    <button type="button" className="rq-sort-btn"
                        title={sortOldest ? QUEUE_TEXT.sortHintToNewest : QUEUE_TEXT.sortHintToOldest}
                        onClick={() => update({ sort: sortOldest ? 'newest' : 'oldest' })}>
                        {sortOldest ? QUEUE_TEXT.sortOldest : QUEUE_TEXT.sortNewest}
                        <span aria-hidden="true">{sortOldest ? '↓' : '↑'}</span>
                    </button>
                </div>
            </div>

            {loading ? (
                <ReviewQueueTableSkeleton rows={Math.min(items.length, 8) || 6} />
            ) : error ? (
                <ErrorBanner error={error} onRetry={() => setAttempt(value => value + 1)} />
            ) : items.length === 0 ? (
                <div className="rq-empty">
                    <p className="rq-empty__title">
                        {hasScope ? QUEUE_TEXT.emptyFiltered : filters.tab === 'pending' ? QUEUE_TEXT.emptyPending : QUEUE_TEXT.emptyTab}
                    </p>
                    <p className="rq-empty__hint">{hasScope ? QUEUE_TEXT.emptyFilteredHint : filters.tab === 'pending' ? QUEUE_TEXT.emptyPendingHint : ''}</p>
                    {hasScope && (
                        <button type="button" className="rq-ghost-btn" onClick={() => update({ group: '', lab: '', q: '' })}>{QUEUE_TEXT.reset}</button>
                    )}
                </div>
            ) : (
                <>
                    <div className="rq-table-wrap">
                        <table className="rq-table">
                            <thead>
                                <tr>
                                    <th scope="col">{QUEUE_TEXT.columns.student}</th>
                                    <th scope="col" className="rq-col--group">{QUEUE_TEXT.columns.group}</th>
                                    <th scope="col">{QUEUE_TEXT.columns.lab}</th>
                                    <th scope="col">{QUEUE_TEXT.columns.version}</th>
                                    <th scope="col" aria-sort={sortOldest ? 'ascending' : 'descending'}>
                                        {waitingColumn ? QUEUE_TEXT.columns.waiting : QUEUE_TEXT.columns.submitted}
                                    </th>
                                    <th scope="col"><span className="rq-visually-hidden">{QUEUE_TEXT.columns.action}</span></th>
                                </tr>
                            </thead>
                            <tbody>
                                {items.map((item, index) => {
                                    const version = versionLabel(item);
                                    const waiting = waitingDuration(item.lastSubmitDateUtc);
                                    const longDays = summary.data?.longWaitDays ?? 5;
                                    const waitTone = waiting.days >= longDays ? 'danger' : waiting.days >= 2 ? 'warning' : 'muted';
                                    const isPending = item.status === 1 || item.status === 2;
                                    return (
                                        <tr key={item.reportId}>
                                            <td className="rq-col--student">
                                                <span className="rq-student">
                                                    <span className={`rq-avatar rq-avatar--${avatarTone(item.studentId)}`} aria-hidden="true">{initialsOf(item.studentFullName)}</span>
                                                    <span className="rq-student__name">{item.studentFullName}</span>
                                                </span>
                                            </td>
                                            <td className="rq-col--group rq-muted">{item.groupName ?? '—'}</td>
                                            <td className="rq-col--lab">{item.laboratoryTitle}</td>
                                            <td className="rq-col--meta"><span className={`rq-chip rq-chip--${version.tone}`}>{version.text}</span></td>
                                            <td className="rq-col--meta">
                                                {waitingColumn
                                                    ? <span className={`rq-wait rq-wait--${waitTone}`}>{waiting.label}</span>
                                                    : <time className="rq-muted" dateTime={item.lastSubmitDateUtc}>{DATE.format(new Date(item.lastSubmitDateUtc))}</time>}
                                            </td>
                                            <td className="rq-col--action">
                                                <button type="button"
                                                    className={`rq-action${index === 0 && isDefaultQueue ? ' rq-action--primary' : ''}`}
                                                    aria-label={`${isPending ? QUEUE_TEXT.check : QUEUE_TEXT.open}: ${item.studentFullName}, ${item.laboratoryTitle}`}
                                                    onClick={() => openReport(item.reportId)}>
                                                    {isPending ? QUEUE_TEXT.check : QUEUE_TEXT.open}
                                                </button>
                                            </td>
                                        </tr>
                                    );
                                })}
                            </tbody>
                        </table>
                    </div>
                    <ErrorBanner error={moreError} onRetry={() => void loadMore()} />
                    {items.length < total && (
                        <div className="rq-more">
                            <span className="rq-muted">{QUEUE_TEXT.shown(items.length, total)}</span>
                            <button type="button" className="rq-ghost-btn" disabled={moreState === 'loading'} onClick={() => void loadMore()}>
                                {moreState === 'loading' ? QUEUE_TEXT.moreLoading : QUEUE_TEXT.more}
                            </button>
                        </div>
                    )}
                </>
            )}
        </div>
    );
}
