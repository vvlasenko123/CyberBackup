// CB-11: ошибки JavaScript и Web Vitals (LCP, INP, CLS) без сторонних библиотек.
// События копятся и уходят пачкой через navigator.sendBeacon (text/plain — без предварительного запроса CORS)
// при уходе со страницы, а ошибки — ещё и через несколько секунд после появления.
// В событиях нет пользователя, query string и адресов почты; сервер очищает текст ещё раз.

export const TELEMETRY_PATH = '/public/api/v1/client-telemetry';

/** Пороги web.dev: хорошо / требует улучшения; выше второго — плохо */
export const VITAL_THRESHOLDS = {
    LCP: [2500, 4000],
    INP: [200, 500],
    CLS: [0.1, 0.25],
} as const;

export type VitalName = keyof typeof VITAL_THRESHOLDS;

export type TelemetryEvent =
    | { type: 'error'; source: 'error' | 'unhandledrejection'; message: string; stack?: string; route: string }
    | { type: 'vital'; name: VitalName; value: number; route: string };

export interface TelemetryOptions {
    endpoint: string;
    release: string;
    /** Доля сессий, которые отправляют Web Vitals (0..1) */
    vitalsSampleRate: number;
    /** Доля сессий, которые отправляют ошибки (0..1) */
    errorSampleRate: number;
    /** Не больше стольких ошибок за загрузку страницы */
    maxErrorsPerPage: number;
    /** Через сколько миллисекунд после ошибки отправить пачку */
    errorFlushDelayMs: number;
    random: () => number;
    send: (url: string, body: string) => void;
}

const MAX_MESSAGE = 300;
const MAX_STACK = 2000;
const MAX_BATCH = 20;

function numberFromEnv(value: string | undefined, fallback: number): number {
    const parsed = value === undefined || value === '' ? Number.NaN : Number(value);
    return Number.isFinite(parsed) && parsed >= 0 && parsed <= 1 ? parsed : fallback;
}

export function defaultSend(url: string, body: string): void {
    try {
        if (typeof navigator !== 'undefined' && typeof navigator.sendBeacon === 'function'
            && navigator.sendBeacon(url, body)) {
            return;
        }
    } catch {
        // sendBeacon может бросить на слишком большом теле — тогда пробуем fetch
    }
    if (typeof fetch === 'function') {
        fetch(url, {
            method: 'POST',
            body,
            keepalive: true,
            credentials: 'omit',
            headers: { 'Content-Type': 'text/plain;charset=UTF-8' },
        }).catch(() => undefined);
    }
}

export function defaultTelemetryOptions(): TelemetryOptions {
    const base = (import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5000').replace(/\/$/, '');
    return {
        endpoint: `${base}${TELEMETRY_PATH}`,
        release: import.meta.env.VITE_APP_VERSION || 'dev',
        vitalsSampleRate: numberFromEnv(import.meta.env.VITE_TELEMETRY_VITALS_SAMPLE_RATE, 0.2),
        errorSampleRate: numberFromEnv(import.meta.env.VITE_TELEMETRY_ERROR_SAMPLE_RATE, 1),
        maxErrorsPerPage: 10,
        errorFlushDelayMs: 5000,
        random: Math.random,
        send: defaultSend,
    };
}

/** Путь без query и хэша; числа и GUID заменяются на :id (так же делает сервер) */
export function normalizeRoute(pathname: string): string {
    const segments = pathname.split(/[?#]/)[0].split('/').filter(Boolean).slice(0, 8)
        .map(segment => (/^\d+$/.test(segment) || /^[0-9a-f-]{32,36}$/i.test(segment) || segment.length > 24
            ? ':id' : segment));
    return `/${segments.join('/')}`;
}

/** Убирает адреса почты и query string у ссылок, обрезает текст */
export function scrubText(text: string, max: number): string {
    const cleaned = text
        .replace(/[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}/g, '[email]')
        .replace(/\beyJ[\w-]+\.[\w-]+\.[\w-]*/g, '[REDACTED]')
        .replace(/((?:https?:\/\/|\/)[^\s?#"'()<>]*)[?#][^\s"'()<>]*?(:\d+:\d+)?(?=[\s"'()<>]|$)/g, '$1$2');
    return cleaned.length > max ? `${cleaned.slice(0, max)}…` : cleaned;
}

function describe(reason: unknown): { message: string; stack?: string } {
    if (reason instanceof Error) return { message: `${reason.name}: ${reason.message}`, stack: reason.stack };
    if (typeof reason === 'string') return { message: reason };
    try {
        return { message: JSON.stringify(reason) ?? String(reason) };
    } catch {
        return { message: String(reason) };
    }
}

function supports(type: string): boolean {
    return typeof PerformanceObserver !== 'undefined'
        && Array.isArray(PerformanceObserver.supportedEntryTypes)
        && PerformanceObserver.supportedEntryTypes.includes(type);
}

/** Оценка INP: 98-й процентиль длительностей взаимодействий (как web-vitals: по одному из каждых 50) */
export function estimateInp(durations: number[], interactionCount: number): number | null {
    if (durations.length === 0) return null;
    const sorted = [...durations].sort((a, b) => b - a);
    const index = Math.min(sorted.length - 1, Math.floor(interactionCount / 50));
    return sorted[index];
}

/** CLS: наибольшее окно сдвигов (разрыв до 1 с, окно до 5 с) без сдвигов после ввода */
export class ClsAccumulator {
    private sessionValue = 0;
    private sessionStart = 0;
    private lastTime = 0;
    value = 0;

    add(entry: { value: number; startTime: number; hadRecentInput?: boolean }): void {
        if (entry.hadRecentInput) return;
        if (this.sessionValue > 0 && (entry.startTime - this.lastTime >= 1000 || entry.startTime - this.sessionStart >= 5000)) {
            this.sessionValue = 0;
        }
        if (this.sessionValue === 0) this.sessionStart = entry.startTime;
        this.sessionValue += entry.value;
        this.lastTime = entry.startTime;
        this.value = Math.max(this.value, this.sessionValue);
    }
}

/**
 * Подключить сбор. Возвращает функцию отключения (для тестов и HMR).
 * Решение о выборке принимается один раз на загрузку страницы
 */
export function initClientTelemetry(overrides: Partial<TelemetryOptions> = {}): () => void {
    if (typeof window === 'undefined') return () => undefined;
    const options = { ...defaultTelemetryOptions(), ...overrides };
    const sendErrors = options.random() < options.errorSampleRate;
    const sendVitals = options.random() < options.vitalsSampleRate;
    const queue: TelemetryEvent[] = [];
    const seenErrors = new Set<string>();
    const observers: PerformanceObserver[] = [];
    let errorCount = 0;
    let flushTimer: ReturnType<typeof setTimeout> | undefined;
    let vitalsReported = false;

    const route = () => normalizeRoute(window.location.pathname);

    const flush = () => {
        if (flushTimer !== undefined) {
            clearTimeout(flushTimer);
            flushTimer = undefined;
        }
        while (queue.length > 0) {
            const events = queue.splice(0, MAX_BATCH);
            options.send(options.endpoint, JSON.stringify({ release: options.release, events }));
        }
    };

    const pushError = (source: 'error' | 'unhandledrejection', reason: unknown) => {
        if (!sendErrors || errorCount >= options.maxErrorsPerPage) return;
        const { message, stack } = describe(reason);
        const key = `${source}:${message}`;
        if (seenErrors.has(key)) return;
        seenErrors.add(key);
        errorCount += 1;
        queue.push({
            type: 'error',
            source,
            message: scrubText(message, MAX_MESSAGE),
            stack: stack ? scrubText(stack, MAX_STACK) : undefined,
            route: route(),
        });
        flushTimer ??= setTimeout(flush, options.errorFlushDelayMs);
    };

    const onError = (event: ErrorEvent) => {
        // Ошибки загрузки картинок и скриптов приходят без message и error — их не отправляем
        if (!event.message && !event.error) return;
        pushError('error', event.error ?? event.message);
    };
    const onRejection = (event: PromiseRejectionEvent) => pushError('unhandledrejection', event.reason);
    window.addEventListener('error', onError);
    window.addEventListener('unhandledrejection', onRejection);

    let lcp: number | null = null;
    const cls = new ClsAccumulator();
    const interactions = new Map<number, number>();

    const observe = (type: string, callback: (entries: PerformanceEntryList) => void, init: PerformanceObserverInit) => {
        if (!supports(type)) return;
        try {
            const observer = new PerformanceObserver(list => callback(list.getEntries()));
            observer.observe(init);
            observers.push(observer);
        } catch {
            // Старые браузеры не знают часть параметров — замер просто не делается
        }
    };

    if (sendVitals) {
        observe('largest-contentful-paint', entries => {
            const last = entries[entries.length - 1];
            if (last) lcp = last.startTime;
        }, { type: 'largest-contentful-paint', buffered: true });
        observe('layout-shift', entries => {
            for (const entry of entries) cls.add(entry as unknown as { value: number; startTime: number; hadRecentInput?: boolean });
        }, { type: 'layout-shift', buffered: true });
        observe('event', entries => {
            for (const entry of entries as (PerformanceEntry & { interactionId?: number })[]) {
                if (!entry.interactionId) continue;
                interactions.set(entry.interactionId, Math.max(interactions.get(entry.interactionId) ?? 0, entry.duration));
            }
        }, { type: 'event', buffered: true, durationThreshold: 40 } as PerformanceObserverInit);
    }

    const reportVitals = () => {
        if (!sendVitals || vitalsReported) return;
        vitalsReported = true;
        const current = route();
        if (lcp !== null) queue.push({ type: 'vital', name: 'LCP', value: Math.round(lcp), route: current });
        if (supports('layout-shift')) queue.push({ type: 'vital', name: 'CLS', value: Number(cls.value.toFixed(4)), route: current });
        const inp = estimateInp([...interactions.values()], interactions.size);
        if (inp !== null) queue.push({ type: 'vital', name: 'INP', value: Math.round(inp), route: current });
    };

    const onHidden = () => {
        if (document.visibilityState !== 'hidden') return;
        reportVitals();
        flush();
    };
    const onPageHide = () => {
        reportVitals();
        flush();
    };
    document.addEventListener('visibilitychange', onHidden);
    window.addEventListener('pagehide', onPageHide);

    return () => {
        window.removeEventListener('error', onError);
        window.removeEventListener('unhandledrejection', onRejection);
        document.removeEventListener('visibilitychange', onHidden);
        window.removeEventListener('pagehide', onPageHide);
        observers.forEach(observer => observer.disconnect());
        if (flushTimer !== undefined) clearTimeout(flushTimer);
    };
}
