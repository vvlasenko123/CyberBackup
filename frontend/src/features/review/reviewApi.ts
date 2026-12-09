/**
 * Очередь «Проверка» (редизайн, волна 1, макет m04): отчёты студентов, сводка вкладок и фильтры в адресе.
 * Сервер считает права и порядок: `pending=true&sort=oldest` — сначала дольше всех ждущие работы.
 */
import { plural } from '../labs/labStatus';
import { serverNow } from '../../utils/serverClock';

/** LaboratoryReportStatus на бэкенде. */
export type ReportStatus = 0 | 1 | 2 | 3 | 4;

export interface TeacherReportListItem {
    reportId: string;
    laboratoryId: string;
    laboratoryTitle: string;
    studentId: string;
    studentFullName: string;
    groupName: string | null;
    currentVersionNumber: number;
    status: ReportStatus;
    points: number | null;
    maxPoints: number;
    allowResubmit: boolean;
    lastSubmitDateUtc: string;
}

export interface PagedResult<T> {
    items: T[];
    totalCount: number;
    page: number;
    pageSize: number;
}

export interface ReviewSummary {
    pending: number;
    pendingLong: number;
    revision: number;
    accepted: number;
    total: number;
    oldestPendingAtUtc: string | null;
    longWaitDays: number;
}

export const REVIEW_PATH = '/teacher/reports';
export const REVIEW_SUMMARY_URL = '/public/api/v1/teacher/reports/summary';
/** Сервер отдаёт не больше 100 строк за раз; очередь редко длиннее — «Показать ещё» догружает остальное. */
export const REVIEW_PAGE_SIZE = 100;

export type ReviewTab = 'pending' | 'revision' | 'accepted' | 'all';
export type ReviewSort = 'oldest' | 'newest';

export const REVIEW_TABS: { id: ReviewTab; label: string; count: (summary: ReviewSummary) => number }[] = [
    { id: 'pending', label: 'Ждут проверки', count: s => s.pending },
    { id: 'revision', label: 'Нужны правки', count: s => s.revision },
    { id: 'accepted', label: 'Принятые', count: s => s.accepted },
    { id: 'all', label: 'Все', count: s => s.total },
];

/** Фильтры экрана — всё, что хранится в адресе. */
export interface ReviewFilters {
    tab: ReviewTab;
    sort: ReviewSort;
    group: string;
    lab: string;
    q: string;
}

const TABS = new Set<ReviewTab>(['pending', 'revision', 'accepted', 'all']);

export function readReviewFilters(params: URLSearchParams): ReviewFilters {
    const tab = params.get('tab') as ReviewTab | null;
    return {
        tab: tab && TABS.has(tab) ? tab : 'pending',
        sort: params.get('sort') === 'newest' ? 'newest' : 'oldest',
        group: params.get('group') ?? '',
        lab: params.get('lab') ?? '',
        q: params.get('q') ?? '',
    };
}

/** Адрес экрана с фильтрами; значения по умолчанию в адрес не пишутся. */
export function reviewPathOf(filters: ReviewFilters): string {
    const params = new URLSearchParams();
    if (filters.tab !== 'pending') params.set('tab', filters.tab);
    if (filters.sort !== 'oldest') params.set('sort', filters.sort);
    if (filters.group) params.set('group', filters.group);
    if (filters.lab) params.set('lab', filters.lab);
    if (filters.q) params.set('q', filters.q);
    const query = params.toString();
    return query ? `${REVIEW_PATH}?${query}` : REVIEW_PATH;
}

const STATUS_BY_TAB: Record<Exclude<ReviewTab, 'pending' | 'all'>, ReportStatus> = { revision: 3, accepted: 4 };

/** Общие фильтры сводки и списка (группа, работа, поиск). */
function scopeParams(filters: ReviewFilters): URLSearchParams {
    const params = new URLSearchParams();
    if (filters.group) params.set('groupName', filters.group);
    if (filters.lab) params.set('laboratoryId', filters.lab);
    if (filters.q.trim()) params.set('search', filters.q.trim());
    return params;
}

export function reviewSummaryUrl(filters: ReviewFilters): string {
    const query = scopeParams(filters).toString();
    return query ? `${REVIEW_SUMMARY_URL}?${query}` : REVIEW_SUMMARY_URL;
}

export function reviewListUrl(filters: ReviewFilters, page: number, pageSize = REVIEW_PAGE_SIZE): string {
    const params = scopeParams(filters);
    if (filters.tab === 'pending') params.set('pending', 'true');
    else if (filters.tab !== 'all') params.set('status', String(STATUS_BY_TAB[filters.tab]));
    params.set('sort', filters.sort);
    params.set('page', String(page));
    params.set('pageSize', String(pageSize));
    return `/public/api/v1/teacher/reports?${params.toString()}`;
}

const DAY_MS = 24 * 60 * 60 * 1000;
const HOUR_MS = 60 * 60 * 1000;

/** Сколько ждёт работа: «3 часа», «1 день», «6 дней». */
export function waitingDuration(sinceIso: string, now: Date = serverNow()): { label: string; days: number } {
    const since = new Date(sinceIso).getTime();
    if (Number.isNaN(since)) return { label: '—', days: 0 };
    const diff = Math.max(0, now.getTime() - since);
    const days = Math.floor(diff / DAY_MS);
    if (days >= 1) return { label: `${days} ${plural(days, ['день', 'дня', 'дней'])}`, days };
    const hours = Math.floor(diff / HOUR_MS);
    if (hours < 1) return { label: 'меньше часа', days: 0 };
    return { label: `${hours} ${plural(hours, ['час', 'часа', 'часов'])}`, days: 0 };
}

/** Подпись версии: «v1 · Сдан», «v2 · Исправлен», «Нужны правки», «Принят · 8 / 10». */
export function versionLabel(item: Pick<TeacherReportListItem, 'status' | 'currentVersionNumber' | 'points' | 'maxPoints'>): { text: string; tone: string } {
    const version = `v${item.currentVersionNumber}`;
    switch (item.status) {
        case 3: return { text: `${version} · Нужны правки`, tone: 'warning' };
        case 4: return { text: `${version} · Принят${item.points !== null ? ` · ${item.points} / ${item.maxPoints}` : ''}`, tone: 'success' };
        case 1:
        case 2: return item.currentVersionNumber > 1
            ? { text: `${version} · Исправлен`, tone: 'violet' }
            : { text: `${version} · Сдан`, tone: 'info' };
        default: return { text: version, tone: 'muted' };
    }
}


/** Старые ссылки на вкладку «Отчёты студентов» (`/labs?tab=reports&status=…`) ведут в очередь с теми же фильтрами. */
export function legacyReportsPath(params: URLSearchParams): string {
    const status = params.get('status');
    const tab: ReviewTab = status === '3' ? 'revision' : status === '4' ? 'accepted' : 'pending';
    return reviewPathOf({ tab, sort: 'oldest', group: params.get('group') ?? '', lab: '', q: params.get('q') ?? '' });
}
