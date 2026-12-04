/**
 * Время сервера для сроков (С6): «просрочено» и «осталось N дней» не должны зависеть от часов устройства.
 * Смещение берётся из заголовка `Date` ответов API (сервер отдаёт его в CORS `Access-Control-Expose-Headers`).
 * Заголовок точен до секунды, поэтому разница меньше двух секунд считается совпадением часов — так сроки
 * не «дрожат» от ответа к ответу.
 */
const TOLERANCE_MS = 2000;

let offsetMs = 0;

/** Запоминает смещение по заголовку `Date` ответа; пустой или неразборчивый заголовок ничего не меняет. */
export function noteServerDate(header: unknown, receivedAt: number = Date.now()): void {
    if (typeof header !== 'string' || header === '') return;
    const serverMs = Date.parse(header);
    if (!Number.isFinite(serverMs)) return;
    const raw = serverMs - receivedAt;
    offsetMs = Math.abs(raw) < TOLERANCE_MS ? 0 : raw;
}

/** Текущее время по часам сервера (если ответов ещё не было — по часам устройства). */
export function serverNow(): Date {
    return new Date(Date.now() + offsetMs);
}

/** Смещение часов устройства относительно сервера, мс (для тестов и диагностики). */
export function serverOffsetMs(): number {
    return offsetMs;
}

/** Сбрасывает смещение (тесты). */
export function resetServerClock(): void {
    offsetMs = 0;
}
