/**
 * Очередь проверки: список отчётов в порядке, который преподаватель видел на экране «Проверка»
 * (с его фильтрами), и адрес возврата к этому списку. Передаётся через `location.state`.
 */
export type ReviewQueueState = {
    queue: string[];
    from: string;
};

/** Список отчётов по умолчанию, если экран открыт по прямой ссылке. */
export const REVIEW_LIST_PATH = '/teacher/reports';

/** Куда можно вернуться с экрана проверки: очередь, ведомость (матрица) и главная. Только свои пути, без `//`. */
const RETURN_PREFIXES = ['/teacher/reports', '/statement', '/dashboard', '/labs'];

const isSafeReturn = (from: string) => from.startsWith('/') && !from.startsWith('//') && !from.includes('\\')
    && RETURN_PREFIXES.some(prefix => from === prefix || from.startsWith(`${prefix}?`) || from.startsWith(`${prefix}/`));

export function readQueueState(state: unknown): ReviewQueueState | null {
    if (!state || typeof state !== 'object') return null;
    const { queue, from } = state as Partial<ReviewQueueState>;
    if (!Array.isArray(queue) || typeof from !== 'string' || !isSafeReturn(from)) return null;
    return { queue: queue.filter((id): id is string => typeof id === 'string'), from };
}

/** Следующий отчёт после текущего; null — текущий последний или его нет в очереди. */
export function nextInQueue(queue: string[], currentId: string): string | null {
    const index = queue.indexOf(currentId);
    if (index < 0) return queue[0] ?? null;
    return queue[index + 1] ?? null;
}
