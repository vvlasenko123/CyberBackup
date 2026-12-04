/**
 * Значения поля даты и времени. Форма хранит то же, что отдавал системный `datetime-local` / `date`:
 * «2026-12-04T16:40» или «2026-12-04» — время устройства, без зоны. На экране — «04.12.2026, 16:40».
 */

export type DateTimeMode = 'datetime' | 'date';

const pad = (n: number) => String(n).padStart(2, '0');

const VALUE_RE = /^(\d{4})-(\d{2})-(\d{2})(?:T(\d{2}):(\d{2}))?$/;
const DISPLAY_RE = /^(\d{1,2})\.(\d{1,2})\.(\d{4})(?:\s*,?\s*(\d{1,2})[:.](\d{2}))?$/;
const TIME_RE = /^(\d{1,2})[:.](\d{2})$/;

function validDate(year: number, month: number, day: number): Date | null {
    if (month < 1 || month > 12 || day < 1 || year < 1000) return null;
    const date = new Date(year, month - 1, day);
    return date.getDate() === day && date.getMonth() === month - 1 ? date : null;
}

const validTime = (hours: number, minutes: number) => hours >= 0 && hours <= 23 && minutes >= 0 && minutes <= 59;

/** Дата (полночь по времени устройства) и время «ЧЧ:ММ» из значения формы; пустое или битое — null. */
export function splitValue(value: string): { date: Date; time: string | null } | null {
    const match = VALUE_RE.exec(value);
    if (!match) return null;
    const date = validDate(Number(match[1]), Number(match[2]), Number(match[3]));
    if (!date) return null;
    return { date, time: match[4] !== undefined ? `${match[4]}:${match[5]}` : null };
}

/** Значение формы из дня и времени: «2026-12-04T16:40» или «2026-12-04». */
export function joinValue(date: Date, time: string | null, mode: DateTimeMode): string {
    const day = `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
    return mode === 'date' ? day : `${day}T${time ?? '00:00'}`;
}

/** «04.12.2026, 16:40» / «04.12.2026»; пустое или битое значение — пустая строка. */
export function formatValue(value: string, mode: DateTimeMode): string {
    const parts = splitValue(value);
    if (!parts) return '';
    const { date, time } = parts;
    const day = `${pad(date.getDate())}.${pad(date.getMonth() + 1)}.${date.getFullYear()}`;
    return mode === 'date' ? day : `${day}, ${time ?? '00:00'}`;
}

/**
 * Значение формы из набранного текста: '' — поле очищено, null — текст пока не дата.
 * Без времени в режиме даты и времени — `fallbackTime`, если он задан, иначе null (время ещё набирают).
 */
export function parseDisplay(text: string, mode: DateTimeMode, fallbackTime: string | null): string | null {
    const trimmed = text.trim();
    if (!trimmed) return '';
    const match = DISPLAY_RE.exec(trimmed);
    if (!match) return null;
    const date = validDate(Number(match[3]), Number(match[2]), Number(match[1]));
    if (!date) return null;
    if (mode === 'date') return match[4] === undefined ? joinValue(date, null, 'date') : null;
    if (match[4] === undefined) return fallbackTime ? joinValue(date, fallbackTime, mode) : null;
    const hours = Number(match[4]);
    const minutes = Number(match[5]);
    return validTime(hours, minutes) ? joinValue(date, `${pad(hours)}:${pad(minutes)}`, mode) : null;
}

/** «9:5» не время, «09:05» и «9:05» — время; результат всегда «ЧЧ:ММ». */
export function parseTime(text: string): string | null {
    const match = TIME_RE.exec(text.trim());
    if (!match) return null;
    const hours = Number(match[1]);
    const minutes = Number(match[2]);
    return validTime(hours, minutes) ? `${pad(hours)}:${pad(minutes)}` : null;
}

/**
 * Маска ввода по сегментам (день, месяц, год, часы, минуты): цифры раскладываются по местам, разделители
 * подставляются сами, «1.» превращается в «01.». Стирание не маскируется, чтобы Backspace работал как обычно.
 */
function maskSegments(previous: string, next: string, sizes: number[], separators: string[]): string {
    if (next.length <= previous.length) return next;
    const segments: string[] = [''];
    for (const token of next.match(/\d+|\D+/g) ?? []) {
        if (/^\d/.test(token)) {
            for (const char of token) {
                if (segments.length > sizes.length) break;
                const index = segments.length - 1;
                if (segments[index].length === sizes[index]) {
                    if (segments.length === sizes.length) break;
                    segments.push('');
                }
                segments[segments.length - 1] += char;
            }
        } else {
            // Разделитель после неполного дня, месяца или часа дописывает ведущий ноль и открывает следующий сегмент
            const index = segments.length - 1;
            const current = segments[index];
            if (current && current.length < sizes[index] && sizes[index] === 2 && index < sizes.length - 1) {
                segments[index] = current.padStart(2, '0');
                segments.push('');
            } else if (current.length === sizes[index] && index < sizes.length - 1) {
                segments.push('');
            }
        }
    }
    let out = '';
    segments.forEach((segment, index) => {
        if (index > 0) out += separators[index - 1];
        out += segment;
    });
    // Заполненный сегмент — сразу разделитель, чтобы его не набирать
    const last = segments.length - 1;
    if (segments[last].length === sizes[last] && last < sizes.length - 1) out += separators[last];
    return out;
}

export function maskDisplay(previous: string, next: string, mode: DateTimeMode): string {
    // Вставка целой даты в привычном виде («4.12.2026 9:05») — сразу к общему виду
    if (next.length - previous.length > 1) {
        const pasted = parseDisplay(next, mode, null);
        if (pasted) return formatValue(pasted, mode);
    }
    return mode === 'date'
        ? maskSegments(previous, next, [2, 2, 4], ['.', '.'])
        : maskSegments(previous, next, [2, 2, 4, 2, 2], ['.', '.', ', ', ':']);
}

export const maskTime = (previous: string, next: string) => maskSegments(previous, next, [2, 2], [':']);
