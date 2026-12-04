import { serverNow } from '../../utils/serverClock';
/**
 * Статус и срок работы в списке студента (CB-23, макет 120; разбор концепции С2).
 * Даты — только через Intl (Safari строго разбирает строки), «сегодня» — по часам сервера (С6, utils/serverClock).
 */

/** Склонение: plural(3, ['работа', 'работы', 'работ']). */
export function plural(count: number, forms: readonly [string, string, string]): string {
    const rule = new Intl.PluralRules('ru-RU').select(count);
    if (rule === 'one') return forms[0];
    if (rule === 'few') return forms[1];
    return forms[2];
}

/** StudentLaboratoryStatus на бэкенде: 0 не начата, 1 в работе, 2 на проверке, 3 выполнена, 4 нужны правки. */
export type StudentLabStatus = 0 | 1 | 2 | 3 | 4;
export type LabTone = 'muted' | 'info' | 'success' | 'warning' | 'danger';

export const LAB_STATUS_TEXT = {
    notStarted: 'Не начата',
    inProgress: 'В работе',
    pending: 'Отчёт на проверке',
    flagSubmitted: 'Флаг сдан',
    accepted: 'Отчёт принят',
    revision: 'Нужны правки',
} as const;

export function labStatusMeta(status: StudentLabStatus, flagSubmitted = false): { label: string; tone: LabTone } {
    switch (status) {
        case 1: return { label: LAB_STATUS_TEXT.inProgress, tone: 'info' };
        case 2: return { label: LAB_STATUS_TEXT.pending, tone: 'info' };
        case 3: return { label: flagSubmitted ? LAB_STATUS_TEXT.flagSubmitted : LAB_STATUS_TEXT.accepted, tone: 'success' };
        case 4: return { label: LAB_STATUS_TEXT.revision, tone: 'warning' };
        default: return { label: LAB_STATUS_TEXT.notStarted, tone: 'muted' };
    }
}

const DAY_MS = 24 * 60 * 60 * 1000;
/** Срок ближе этого — подсвечивается как «скоро». */
const SOON_DAYS = 3;

const shortDate = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short' });
const shortDateWithYear = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short', year: 'numeric' });
const time = new Intl.DateTimeFormat('ru-RU', { hour: '2-digit', minute: '2-digit' });

export const DEADLINE_TEXT = {
    until: (date: string) => `до ${date}`,
    passed: (date: string) => `Срок прошёл ${date}`,
    left: (days: number) => `${plural(days, ['остался', 'осталось', 'осталось'])} ${days} ${plural(days, ['день', 'дня', 'дней'])}`,
    today: (clock: string) => `сегодня до ${clock}`,
} as const;

export type DeadlineInfo = { label: string; tone: LabTone; overdue: boolean; dateTime: string };

/**
 * Подпись срока: «до 12 дек. · осталось 3 дня», «сегодня до 23:59», «Срок прошёл 12 дек.».
 * Для выполненной или отправленной на проверку работы срок только упоминается, без подсветки.
 */
export function describeDeadline(deadlineIso: string | null | undefined, status: StudentLabStatus, now: Date = serverNow()): DeadlineInfo | null {
    if (!deadlineIso) return null;
    const deadline = new Date(deadlineIso);
    if (Number.isNaN(deadline.getTime())) return null;
    const format = deadline.getFullYear() === now.getFullYear() ? shortDate : shortDateWithYear;
    const date = format.format(deadline);
    const dateTime = deadline.toISOString();
    const settled = status === 2 || status === 3;
    const diff = deadline.getTime() - now.getTime();

    if (settled) return { label: DEADLINE_TEXT.until(date), tone: 'muted', overdue: false, dateTime };
    if (diff < 0) return { label: DEADLINE_TEXT.passed(date), tone: 'danger', overdue: true, dateTime };
    if (diff < DAY_MS && deadline.getDate() === now.getDate()) {
        return { label: DEADLINE_TEXT.today(time.format(deadline)), tone: 'danger', overdue: false, dateTime };
    }
    const days = Math.max(1, Math.ceil(diff / DAY_MS));
    return {
        label: `${DEADLINE_TEXT.until(date)} · ${DEADLINE_TEXT.left(days)}`,
        tone: days <= SOON_DAYS ? 'warning' : 'muted',
        overdue: false,
        dateTime,
    };
}
