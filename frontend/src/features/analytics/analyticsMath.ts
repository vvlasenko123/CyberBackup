import type { GroupAnalytics, LaboratoryAnalytics, ScoreBucket } from './analyticsApi';

/** Наибольший период, который принимает сервер: 53 недели. */
export const MAX_PERIOD_DAYS = 371;

/** Предустановки периода в неделях. */
export const PERIOD_PRESETS = [4, 12, 26] as const;

/** Порог «проблемной» работы: сдали меньше половины группы или в среднем 5+ попыток флага. */
export const PROBLEM_COMPLETION_PERCENT = 50;
export const PROBLEM_FLAG_ATTEMPTS = 5;

const DAY_MS = 24 * 60 * 60 * 1000;
const ISO_DATE = /^(\d{4})-(\d{2})-(\d{2})$/;

/**
 * Разбор yyyy-mm-dd в день UTC без Date.parse (Safari строго парсит строки дат).
 * Возвращает число дней от эпохи или null для невалидной даты.
 */
export function isoToDay(value: string): number | null {
    const match = ISO_DATE.exec(value);
    if (!match) return null;
    const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])];
    const time = Date.UTC(year, month - 1, day);
    const check = new Date(time);
    if (check.getUTCFullYear() !== year || check.getUTCMonth() !== month - 1 || check.getUTCDate() !== day) return null;
    return Math.round(time / DAY_MS);
}

export function dayToIso(day: number): string {
    const date = new Date(day * DAY_MS);
    const pad = (n: number) => String(n).padStart(2, '0');
    return `${date.getUTCFullYear()}-${pad(date.getUTCMonth() + 1)}-${pad(date.getUTCDate())}`;
}

/** Сегодняшняя дата пользователя (локальный календарь) в формате yyyy-mm-dd. */
export function todayIso(now: Date = new Date()): string {
    const pad = (n: number) => String(n).padStart(2, '0');
    return `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`;
}

/** Период «последние N недель» по сегодняшний день включительно. */
export function presetPeriod(weeks: number, today: string): { from: string; to: string } {
    const end = isoToDay(today) ?? 0;
    return { from: dayToIso(end - weeks * 7 + 1), to: today };
}

export type PeriodError = { field: 'from' | 'to'; message: string } | null;

/** Клиентская проверка периода — те же правила, что на сервере. */
export function validatePeriod(from: string, to: string): PeriodError {
    const start = isoToDay(from);
    const end = isoToDay(to);
    if (start === null) return { field: 'from', message: 'Укажите дату начала' };
    if (end === null) return { field: 'to', message: 'Укажите дату конца' };
    if (start > end) return { field: 'from', message: 'Начало позже конца периода' };
    if (end - start + 1 > MAX_PERIOD_DAYS) return { field: 'from', message: 'Период — не длиннее 53 недель' };
    return null;
}

/** Шаг делений оси: «круглое» число (1, 2, 5 × 10^n), не меньше 1. */
function niceStep(raw: number): number {
    if (raw <= 1) return 1;
    const magnitude = 10 ** Math.floor(Math.log10(raw));
    const step = [1, 2, 5, 10].find(s => s * magnitude >= raw) ?? 10;
    return step * magnitude;
}

/** Шкала оси Y для целых значений: верх кратен шагу, не больше count + 1 делений. */
export function valueScale(maxValue: number, count = 4): { max: number; ticks: number[] } {
    const step = niceStep(Math.max(0, maxValue) / count);
    const max = Math.max(step, Math.ceil(Math.max(0, maxValue) / step) * step);
    const ticks: number[] = [];
    for (let value = 0; value <= max; value += step) ticks.push(value);
    return { max, ticks };
}

export function isProblemLaboratory(lab: LaboratoryAnalytics): boolean {
    return (lab.completionPercent !== null && lab.completionPercent < PROBLEM_COMPLETION_PERCENT)
        || (lab.averageFlagAttempts ?? 0) >= PROBLEM_FLAG_ATTEMPTS;
}

export function hasWeeklyActivity(data: GroupAnalytics): boolean {
    return data.weekly.some(w => w.submitted + w.accepted + w.revisionRequested + w.flagsSolved > 0);
}

const numberFormat = new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 1 });
const percentFormat = new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 1 });
const weekFormat = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short', timeZone: 'UTC' });
const dateFormat = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' });

export const formatNumber = (value: number) => numberFormat.format(value);
export const formatPercent = (value: number) => `${percentFormat.format(value)}%`;

/** «3 нояб.» — подпись недели по её понедельнику. */
export function formatWeek(iso: string): string {
    const day = isoToDay(iso);
    return day === null ? iso : weekFormat.format(new Date(day * DAY_MS));
}

export function formatDate(iso: string): string {
    const day = isoToDay(iso);
    return day === null ? iso : dateFormat.format(new Date(day * DAY_MS));
}

/** Склонение: plural(3, ['студент', 'студента', 'студентов']). */
export function plural(count: number, forms: readonly [string, string, string]): string {
    const mod10 = count % 10;
    const mod100 = count % 100;
    if (mod10 === 1 && mod100 !== 11) return forms[0];
    if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return forms[1];
    return forms[2];
}

/** Подпись корзины баллов: «6–11» или «0», если корзина из одного значения. */
export function rangeLabel(bucket: ScoreBucket): string {
    return bucket.from === bucket.to ? String(bucket.from) : `${bucket.from}–${bucket.to}`;
}
