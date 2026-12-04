/**
 * Относительное время в прошлом: «только что», «6 минут назад», «1 час назад», «3 дня назад».
 * Единицы округляются вниз: «1 час» — только от полных 60 минут, «1 день» — от 24 часов,
 * поэтому отчёт шестиминутной давности не превращается в «1 час назад».
 */

const MINUTE_MS = 60 * 1000;
const HOUR_MS = 60 * MINUTE_MS;
const DAY_MS = 24 * HOUR_MS;

const FORMS = {
    minute: ['минуту', 'минуты', 'минут'],
    hour: ['час', 'часа', 'часов'],
    day: ['день', 'дня', 'дней'],
} as const;

const pluralRules = new Intl.PluralRules('ru-RU');

/** Форма слова для числа: 1 минуту, 2 минуты, 5 минут, 21 минуту. */
export function pluralRu(count: number, forms: readonly [string, string, string]): string {
    const rule = pluralRules.select(count);
    if (rule === 'one') return forms[0];
    if (rule === 'few') return forms[1];
    return forms[2];
}

/** Длительность без «назад»: «6 минут», «1 час», «5 дней»; меньше минуты — «меньше минуты». */
export function formatElapsed(fromIso: string, now: Date): string | null {
    const from = new Date(fromIso).getTime();
    if (Number.isNaN(from)) return null;
    // Часы клиента могут чуть отставать от сервера — будущее считаем «сейчас»
    const diff = Math.max(0, now.getTime() - from);
    if (diff < MINUTE_MS) return 'меньше минуты';
    if (diff < HOUR_MS) {
        const minutes = Math.floor(diff / MINUTE_MS);
        return `${minutes} ${pluralRu(minutes, FORMS.minute)}`;
    }
    if (diff < DAY_MS) {
        const hours = Math.floor(diff / HOUR_MS);
        return `${hours} ${pluralRu(hours, FORMS.hour)}`;
    }
    const days = Math.floor(diff / DAY_MS);
    return `${days} ${pluralRu(days, FORMS.day)}`;
}

/** «только что», «6 минут назад», «1 час назад», «2 дня назад»; непонятная дата — «—». */
export function formatTimeAgo(fromIso: string, now: Date): string {
    const elapsed = formatElapsed(fromIso, now);
    if (elapsed === null) return '—';
    if (elapsed === 'меньше минуты') return 'только что';
    return `${elapsed} назад`;
}
