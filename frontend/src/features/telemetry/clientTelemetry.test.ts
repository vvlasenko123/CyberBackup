import { http, HttpResponse } from 'msw';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { API, server } from '../../test/mocks/server';
import {
    ClsAccumulator, defaultSend, defaultTelemetryOptions, estimateInp, initClientTelemetry, normalizeRoute, scrubText,
    TELEMETRY_PATH,
} from './clientTelemetry';

type Sent = { url: string; body: { release: string; events: Record<string, unknown>[] } };

function setup(overrides: Parameters<typeof initClientTelemetry>[0] = {}) {
    const sent: Sent[] = [];
    const dispose = initClientTelemetry({
        endpoint: `${API}${TELEMETRY_PATH}`,
        release: '1.2.3',
        random: () => 0,
        errorFlushDelayMs: 1000,
        send: (url, body) => sent.push({ url, body: JSON.parse(body) }),
        ...overrides,
    });
    return { sent, dispose };
}

function hide() {
    Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'hidden' });
    document.dispatchEvent(new Event('visibilitychange'));
}

afterEach(() => {
    Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'visible' });
});

describe('clientTelemetry', () => {
    it('normalizes routes without query and identifiers', () => {
        expect(normalizeRoute('/labs/42/report')).toBe('/labs/:id/report');
        expect(normalizeRoute('/labs/3fa85f64-5717-4562-b3fc-2c963f66afa6')).toBe('/labs/:id');
        expect(normalizeRoute('/')).toBe('/');
    });

    it('removes emails, tokens and query strings and truncates', () => {
        expect(scrubText('Ошибка для ivan@urfu.ru', 100)).toBe('Ошибка для [email]');
        expect(scrubText('at f (http://localhost:5173/src/App.tsx?t=17:10:5)', 100))
            .toBe('at f (http://localhost:5173/src/App.tsx:10:5)');
        expect(scrubText('GET /public/auth/password/reset/validate?token=abc failed', 100))
            .toBe('GET /public/auth/password/reset/validate failed');
        expect(scrubText('jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.sig', 100)).toBe('jwt [REDACTED]');
        expect(scrubText('x'.repeat(20), 5)).toBe('xxxxx…');
    });

    it('estimates INP as the 98th percentile and CLS by session windows', () => {
        expect(estimateInp([], 0)).toBeNull();
        expect(estimateInp([120, 40, 300], 3)).toBe(300);
        const many = Array.from({ length: 100 }, (_, i) => i + 1);
        expect(estimateInp(many, 100)).toBe(98);

        const cls = new ClsAccumulator();
        cls.add({ value: 0.05, startTime: 0 });
        cls.add({ value: 0.05, startTime: 500 });
        cls.add({ value: 0.5, startTime: 600, hadRecentInput: true });
        cls.add({ value: 0.02, startTime: 3000 });
        expect(cls.value).toBeCloseTo(0.1);
    });

    it('sends JavaScript errors in one batch with release and route, once per message', () => {
        vi.useFakeTimers();
        window.history.replaceState({}, '', '/labs/42?tab=secret');
        const { sent, dispose } = setup();

        window.dispatchEvent(new ErrorEvent('error', {
            message: 'boom', error: new TypeError('Нет поля у ivan@urfu.ru'),
        }));
        window.dispatchEvent(new ErrorEvent('error', {
            message: 'boom', error: new TypeError('Нет поля у ivan@urfu.ru'),
        }));
        const rejection = new Event('unhandledrejection') as PromiseRejectionEvent;
        Object.defineProperty(rejection, 'reason', { value: 'network down' });
        window.dispatchEvent(rejection);
        // Ошибка загрузки ресурса: без message и error
        window.dispatchEvent(new ErrorEvent('error'));
        expect(sent).toHaveLength(0);

        vi.advanceTimersByTime(1000);

        expect(sent).toHaveLength(1);
        expect(sent[0].url).toBe(`${API}${TELEMETRY_PATH}`);
        expect(sent[0].body.release).toBe('1.2.3');
        expect(sent[0].body.events).toEqual([
            expect.objectContaining({ type: 'error', source: 'error', message: 'TypeError: Нет поля у [email]', route: '/labs/:id' }),
            expect.objectContaining({ type: 'error', source: 'unhandledrejection', message: 'network down' }),
        ]);
        expect(JSON.stringify(sent)).not.toContain('secret');
        dispose();
    });

    it('caps errors per page and respects the error sampling decision', () => {
        vi.useFakeTimers();
        const capped = setup({ maxErrorsPerPage: 2 });
        for (let i = 0; i < 5; i += 1) window.dispatchEvent(new ErrorEvent('error', { message: `e${i}` }));
        vi.advanceTimersByTime(1000);
        expect(capped.sent[0].body.events).toHaveLength(2);
        capped.dispose();

        const sampledOut = setup({ random: () => 0.99, errorSampleRate: 0.5 });
        window.dispatchEvent(new ErrorEvent('error', { message: 'dropped' }));
        vi.advanceTimersByTime(1000);
        hide();
        expect(sampledOut.sent).toHaveLength(0);
        sampledOut.dispose();
    });

    it('flushes pending events when the page is hidden and stops after dispose', () => {
        const { sent, dispose } = setup({ errorFlushDelayMs: 60_000 });
        window.dispatchEvent(new ErrorEvent('error', { message: 'before hide' }));

        hide();

        expect(sent).toHaveLength(1);
        dispose();
        window.dispatchEvent(new ErrorEvent('error', { message: 'after dispose' }));
        hide();
        expect(sent).toHaveLength(1);
    });

    it('reports LCP, CLS and INP from PerformanceObserver once when the page is hidden', () => {
        const callbacks = new Map<string, (list: { getEntries: () => unknown[] }) => void>();
        class FakeObserver {
            static supportedEntryTypes = ['largest-contentful-paint', 'layout-shift', 'event'];
            private readonly callback: (list: { getEntries: () => unknown[] }) => void;
            constructor(callback: (list: { getEntries: () => unknown[] }) => void) { this.callback = callback; }
            observe(init: { type: string }) { callbacks.set(init.type, this.callback); }
            disconnect() {}
        }
        vi.stubGlobal('PerformanceObserver', FakeObserver);
        window.history.replaceState({}, '', '/labs');
        const { sent, dispose } = setup();
        const emit = (type: string, entries: unknown[]) => callbacks.get(type)?.({ getEntries: () => entries });

        emit('largest-contentful-paint', [{ startTime: 900 }, { startTime: 1834.6 }]);
        emit('layout-shift', [{ value: 0.03, startTime: 100 }, { value: 0.2, startTime: 200, hadRecentInput: true }]);
        emit('event', [{ interactionId: 1, duration: 56 }, { interactionId: 1, duration: 88 }, { interactionId: 0, duration: 999 }]);
        hide();
        hide();

        expect(sent).toHaveLength(1);
        expect(sent[0].body.events).toEqual([
            { type: 'vital', name: 'LCP', value: 1835, route: '/labs' },
            { type: 'vital', name: 'CLS', value: 0.03, route: '/labs' },
            { type: 'vital', name: 'INP', value: 88, route: '/labs' },
        ]);
        dispose();
    });

    it('does not observe vitals in sessions outside the sample', () => {
        const observe = vi.fn();
        vi.stubGlobal('PerformanceObserver', class {
            static supportedEntryTypes = ['largest-contentful-paint'];
            observe = observe;
            disconnect() {}
        });
        const { sent, dispose } = setup({ random: () => 0.5, vitalsSampleRate: 0.2 });
        hide();
        expect(observe).not.toHaveBeenCalled();
        expect(sent).toHaveLength(0);
        dispose();
    });

    it('reads release and sampling from Vite env with safe defaults', () => {
        vi.stubEnv('VITE_APP_VERSION', '2.0.0+abc');
        vi.stubEnv('VITE_TELEMETRY_VITALS_SAMPLE_RATE', '5');
        const options = defaultTelemetryOptions();
        expect(options.release).toBe('2.0.0+abc');
        expect(options.vitalsSampleRate).toBe(0.2);
        expect(options.errorSampleRate).toBe(1);
        expect(options.endpoint).toBe(`${API}${TELEMETRY_PATH}`);
        vi.unstubAllEnvs();
    });

    it('defaultSend uses sendBeacon and falls back to a keepalive text/plain fetch', async () => {
        const beacon = vi.fn(() => true);
        vi.stubGlobal('navigator', { sendBeacon: beacon });
        defaultSend(`${API}${TELEMETRY_PATH}`, '{"events":[]}');
        expect(beacon).toHaveBeenCalledWith(`${API}${TELEMETRY_PATH}`, '{"events":[]}');

        let contentType: string | null = null;
        const received = new Promise<void>(resolve => {
            server.use(http.post(`${API}${TELEMETRY_PATH}`, ({ request }) => {
                contentType = request.headers.get('content-type');
                resolve();
                return new HttpResponse(null, { status: 202 });
            }));
        });
        vi.stubGlobal('navigator', { sendBeacon: vi.fn(() => false) });
        defaultSend(`${API}${TELEMETRY_PATH}`, '{"events":[]}');
        await received;
        expect(contentType).toBe('text/plain;charset=UTF-8');
    });
});
