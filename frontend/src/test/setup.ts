import { File, Blob } from 'node:buffer';
import { fetch, Request, Response, Headers, FormData } from 'undici';
import '@testing-library/jest-dom/vitest';
import { cleanup, configure } from '@testing-library/react';
import { afterAll, afterEach, beforeAll, beforeEach, expect, vi } from 'vitest';
import { server } from './mocks/server';
import { resetServerClock } from '../utils/serverClock';

Object.assign(globalThis, { fetch, Request, Response, Headers, FormData, File, Blob });

// findBy*/waitFor по умолчанию ждут 1 с. Под нагрузкой (параллельные прогоны, CI с покрытием) ответ MSW
// и ленивые чанки иногда не успевают, и тесты падали через раз. 5 с не замедляют зелёный прогон.
configure({ asyncUtilTimeout: 5000 });

// jsdom не реализует прокрутку к элементу. Заглушка на весь прогон: эффект страницы может сработать
// после afterEach теста (ответ пришёл до размонтирования), и снятая в тесте заглушка роняла его через раз
if (!HTMLElement.prototype.scrollIntoView) HTMLElement.prototype.scrollIntoView = () => { };

const unhandledRequests: string[] = [];
beforeAll(() => server.listen({
    onUnhandledRequest(request, print) {
        unhandledRequests.push(`${request.method} ${request.url}`);
        print.error();
    },
}));
beforeEach(() => {
    unhandledRequests.length = 0;
    localStorage.clear();
    resetServerClock();
    window.history.replaceState({}, '', '/');
});
afterEach(() => {
    cleanup();
    server.resetHandlers();
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
    vi.useRealTimers();
    localStorage.clear();
    expect(unhandledRequests, 'Unexpected HTTP requests').toEqual([]);
});
afterAll(() => server.close());
