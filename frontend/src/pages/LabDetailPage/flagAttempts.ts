/** Состояние лимита попыток с сервера: поле `flagAttempts` деталей работы. */
export type FlagAttempts = {
    maxAttempts: number;
    remainingAttempts: number | null;
    isLocked: boolean;
    retryAfterSeconds: number | null;
    unlockAtUtc: string | null;
};

/** Блокировка на клиенте: момент разблокировки по часам браузера и секунды на момент получения. */
export type FlagLock = { deadline: number; seconds: number };

/** 905 → «15:05», 3700 → «1:01:40». */
export const formatCountdown = (totalSeconds: number) => {
    const seconds = Math.max(0, totalSeconds);
    const hours = Math.floor(seconds / 3600);
    const minutes = Math.floor((seconds % 3600) / 60);
    const rest = String(seconds % 60).padStart(2, '0');
    return hours > 0 ? `${hours}:${String(minutes).padStart(2, '0')}:${rest}` : `${minutes}:${rest}`;
};

/** Блокировка из ответа сервера; считается в обработчике события, а не при рендере. */
export const lockFromSeconds = (retryAfterSeconds: number | null | undefined): FlagLock | null =>
    retryAfterSeconds && retryAfterSeconds > 0
        ? { deadline: Date.now() + retryAfterSeconds * 1000, seconds: retryAfterSeconds }
        : null;
