/**
 * Блок «Дальше» на главной студента (HUB-1, макеты m01/m02): до трёх дел по важности —
 * нужны правки, просроченное, срок в ближайшие 7 дней, новый ответ преподавателя. Чистая логика без запросов.
 */
import { plural, type StudentLabStatus } from '../labs/labStatus';
import { serverNow } from '../../utils/serverClock';

export interface HubLab {
    id: string;
    title: string;
    status: StudentLabStatus;
    maxPoints: number;
    deadlineAtUtc?: string | null;
    flagSubmitted?: boolean;
}

export interface HubGradebookLab {
    laboratoryId: string;
    teacherComment?: string | null;
}

/** QuestionStatus: 0 открыт, 1 есть ответ, 2 закрыт. */
export interface HubQuestion {
    id: string;
    laboratoryTitle?: string | null;
    status: 0 | 1 | 2;
    createdAtUtc: string;
}

export type NextKind = 'revision' | 'overdue' | 'deadline' | 'answer';

export interface NextStep {
    key: string;
    kind: NextKind;
    badge: string;
    meta: string;
    title: string;
    detail: string;
    action: string;
    to: string;
}

export const NEXT_LIMIT = 3;
export const SOON_DAYS = 7;
const DAY_MS = 24 * 60 * 60 * 1000;

export const NEXT_TEXT = {
    revision: 'Нужны правки',
    revisionAction: 'Загрузить исправленную версию',
    revisionDetail: 'Преподаватель вернул отчёт — посмотрите комментарий и загрузите новую версию.',
    overdue: 'Срок прошёл',
    overdueAction: 'Открыть задание',
    overdueDetail: 'Напишите преподавателю, можно ли сдать позже.',
    deadline: (days: number) => days <= 0 ? 'Срок сегодня' : `Срок через ${days} ${plural(days, ['день', 'дня', 'дней'])}`,
    deadlineAction: 'Открыть задание',
    answer: 'Новый ответ',
    answerAction: 'Прочитать ответ',
    answerTitle: (lab: string | null | undefined) => lab ? `Вопрос по ${lab}` : 'Ответ на ваш вопрос',
    answerDetail: 'Преподаватель ответил на ваш вопрос.',
    points: (max: number) => `${max} ${plural(max, ['балл', 'балла', 'баллов'])}`,
    reportMissing: 'отчёт не сдан',
    flagMissing: 'флаг не сдан',
    flagDone: 'флаг сдан',
} as const;

const dateTime = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
const relative = new Intl.RelativeTimeFormat('ru-RU', { numeric: 'auto' });

/** «до 2 дек., 23:59». */
export const deadlineText = (iso: string) => `до ${dateTime.format(new Date(iso))}`;

/** «20 минут назад», «вчера». */
export function agoText(iso: string, now: Date): string {
    const diff = new Date(iso).getTime() - now.getTime();
    const minutes = Math.round(diff / 60000);
    if (Math.abs(minutes) < 60) return relative.format(Math.min(-1, minutes), 'minute');
    const hours = Math.round(minutes / 60);
    if (Math.abs(hours) < 24) return relative.format(hours, 'hour');
    return relative.format(Math.round(hours / 24), 'day');
}

/** Работа ещё не сдана на проверку и не принята. */
const isOpen = (lab: HubLab) => lab.status === 0 || lab.status === 1;

/** Сколько календарных дней до срока (0 — сегодня, отрицательное — прошёл). */
export function daysUntil(iso: string, now: Date): number {
    const deadline = new Date(iso);
    const startOfToday = new Date(now.getFullYear(), now.getMonth(), now.getDate()).getTime();
    const startOfDeadline = new Date(deadline.getFullYear(), deadline.getMonth(), deadline.getDate()).getTime();
    return Math.round((startOfDeadline - startOfToday) / DAY_MS);
}

function labDetail(lab: HubLab): string {
    return [NEXT_TEXT.reportMissing, lab.flagSubmitted ? NEXT_TEXT.flagDone : NEXT_TEXT.flagMissing, NEXT_TEXT.points(lab.maxPoints)].join(' · ');
}

/**
 * Все дела по важности; первые {@link NEXT_LIMIT} показываются карточками, остальные — ссылкой «ещё N».
 * Правки — с комментарием преподавателя (из ведомости), сроки — от ближайшего, ответы — от свежего.
 */
export function buildNextSteps(labs: HubLab[], questions: HubQuestion[], gradebook: HubGradebookLab[] = [], now: Date = serverNow()): NextStep[] {
    const comments = new Map(gradebook.filter(item => item.teacherComment).map(item => [item.laboratoryId, item.teacherComment!.trim()]));
    const withDeadline = labs.filter(lab => isOpen(lab) && lab.deadlineAtUtc && !Number.isNaN(new Date(lab.deadlineAtUtc).getTime()))
        .sort((a, b) => new Date(a.deadlineAtUtc!).getTime() - new Date(b.deadlineAtUtc!).getTime());

    const revision: NextStep[] = labs.filter(lab => lab.status === 4).map(lab => ({
        key: `revision-${lab.id}`,
        kind: 'revision',
        badge: NEXT_TEXT.revision,
        meta: lab.deadlineAtUtc ? deadlineText(lab.deadlineAtUtc) : '',
        title: lab.title,
        detail: comments.get(lab.id) ? `«${comments.get(lab.id)}»` : NEXT_TEXT.revisionDetail,
        action: NEXT_TEXT.revisionAction,
        to: `/labs/${lab.id}/report`,
    }));

    const overdue: NextStep[] = withDeadline.filter(lab => new Date(lab.deadlineAtUtc!).getTime() < now.getTime()).map(lab => ({
        key: `overdue-${lab.id}`,
        kind: 'overdue',
        badge: NEXT_TEXT.overdue,
        meta: dateTime.format(new Date(lab.deadlineAtUtc!)),
        title: lab.title,
        detail: NEXT_TEXT.overdueDetail,
        action: NEXT_TEXT.overdueAction,
        to: `/labs/${lab.id}`,
    }));

    const soon: NextStep[] = withDeadline.filter(lab => {
        const time = new Date(lab.deadlineAtUtc!).getTime();
        return time >= now.getTime() && daysUntil(lab.deadlineAtUtc!, now) <= SOON_DAYS;
    }).map(lab => ({
        key: `deadline-${lab.id}`,
        kind: 'deadline',
        badge: NEXT_TEXT.deadline(daysUntil(lab.deadlineAtUtc!, now)),
        meta: deadlineText(lab.deadlineAtUtc!),
        title: lab.title,
        detail: labDetail(lab),
        action: NEXT_TEXT.deadlineAction,
        to: `/labs/${lab.id}`,
    }));

    const answers: NextStep[] = questions.filter(question => question.status === 1)
        .sort((a, b) => new Date(b.createdAtUtc).getTime() - new Date(a.createdAtUtc).getTime())
        .map(question => ({
            key: `answer-${question.id}`,
            kind: 'answer',
            badge: NEXT_TEXT.answer,
            meta: '',
            title: NEXT_TEXT.answerTitle(question.laboratoryTitle),
            detail: NEXT_TEXT.answerDetail,
            action: NEXT_TEXT.answerAction,
            to: `/questions/${question.id}`,
        }));

    return [...revision, ...overdue, ...soon, ...answers];
}

export interface UpcomingDeadline {
    id: string;
    title: string;
    deadlineAtUtc: string;
    days: number;
}

/** Ближайшие сроки несданных работ (для колонки справа), включая дальше недели. */
export function upcomingDeadlines(labs: HubLab[], now: Date = serverNow(), limit = 3): UpcomingDeadline[] {
    return labs
        .filter(lab => isOpen(lab) && lab.deadlineAtUtc && new Date(lab.deadlineAtUtc).getTime() >= now.getTime())
        .sort((a, b) => new Date(a.deadlineAtUtc!).getTime() - new Date(b.deadlineAtUtc!).getTime())
        .slice(0, limit)
        .map(lab => ({ id: lab.id, title: lab.title, deadlineAtUtc: lab.deadlineAtUtc!, days: daysUntil(lab.deadlineAtUtc!, now) }));
}

/** Приветствие по времени суток устройства. */
export function greeting(now: Date, name: string | null): string {
    const hour = now.getHours();
    const part = hour < 5 ? 'Доброй ночи' : hour < 12 ? 'Доброе утро' : hour < 18 ? 'Добрый день' : 'Добрый вечер';
    const first = name?.trim().split(/\s+/)[1] ?? name?.trim().split(/\s+/)[0];
    return first ? `${part}, ${first}` : part;
}

/** «Дальше: 3 дела», «Дальше: 1 дело». */
export const nextTitle = (count: number) => `Дальше: ${count} ${plural(count, ['дело', 'дела', 'дел'])}`;

export interface TeacherLab { id: string; title: string; deadlineAtUtc?: string | null; archivedAtUtc?: string | null; isPublished?: boolean }

/** Работы преподавателя со сроком в ближайшие {@link SOON_DAYS} дней (опубликованные и не в архиве). */
export function weekDeadlines(labs: TeacherLab[], now: Date = serverNow()): (TeacherLab & { days: number })[] {
    return labs
        .filter(lab => lab.deadlineAtUtc && !lab.archivedAtUtc && lab.isPublished !== false
            && new Date(lab.deadlineAtUtc).getTime() >= now.getTime() && daysUntil(lab.deadlineAtUtc, now) <= SOON_DAYS)
        .sort((a, b) => new Date(a.deadlineAtUtc!).getTime() - new Date(b.deadlineAtUtc!).getTime())
        .map(lab => ({ ...lab, days: daysUntil(lab.deadlineAtUtc!, now) }));
}
