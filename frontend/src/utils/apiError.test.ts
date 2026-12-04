import { afterEach, describe, expect, it, vi } from 'vitest';
import { http, HttpResponse, delay } from 'msw';
import axiosInstance from './axiosInstance';
import {
    API_ERROR_MESSAGES, API_TIMEOUT_MS, ApiRequestError, apiRequestErrorFrom, fieldError, formatRetryAfter,
    parseApiError, parseApiResponse, reportConnection, subscribeConnection,
} from './apiError';
import { API, server } from '../test/mocks/server';

async function failure(handler: Parameters<typeof http.get>[1], config = {}) {
    server.use(http.get(`${API}/probe`, handler));
    try {
        await axiosInstance.get('/probe', config);
    } catch (error) {
        return error;
    }
    throw new Error('request unexpectedly succeeded');
}

afterEach(() => reportConnection('restored'));

describe('parseApiError', () => {
    it('reads code, message, field errors and traceId from the unified body', async () => {
        const info = parseApiError(await failure(() => HttpResponse.json({
            code: 'request.invalid', message: 'Проверьте данные запроса', traceId: 'abc',
            errors: { title: ['Название обязательно'], points: ['Некорректное значение', 'Ещё'] },
        }, { status: 400 })));
        expect(info).toMatchObject({
            status: 400, code: 'request.invalid', traceId: 'abc', isNetwork: false, isTimeout: false, retryable: false,
            message: 'Проверьте отмеченные поля',
            fieldErrors: { title: ['Название обязательно'], points: ['Некорректное значение', 'Ещё'] },
        });
        expect(fieldError(info, 'title')).toBe('Название обязательно');
        expect(fieldError(info, 'missing')).toBeUndefined();
    });

    it('prefers the dictionary over the server text for known codes', async () => {
        const info = parseApiError(await failure(() => HttpResponse.json(
            { code: 'question.closed', message: 'Вопрос уже закрыт', traceId: 't' }, { status: 409 })));
        expect(info.message).toBe(API_ERROR_MESSAGES['question.closed']);
    });

    it('explains a rejected Idempotency-Key without the header name', async () => {
        const info = parseApiError(await failure(() => HttpResponse.json(
            { code: 'request.idempotency_key_invalid', message: 'Некорректный заголовок Idempotency-Key', traceId: 't' }, { status: 400 })));
        expect(info.message).toBe(API_ERROR_MESSAGES['request.idempotency_key_invalid']);
        expect(info.message).not.toContain('Idempotency-Key');
    });

    it('uses the Russian server message for codes outside the dictionary', async () => {
        const info = parseApiError(await failure(() => HttpResponse.json(
            { code: 'group.name_too_long', message: 'Название группы слишком длинное', traceId: 't' }, { status: 400 })));
        expect(info.message).toBe('Название группы слишком длинное');
    });

    it('never shows non-Russian server text and falls back to the screen text', async () => {
        const info = parseApiError(await failure(() => HttpResponse.json(
            { code: 'weird.code', message: 'NullReferenceException at Foo.Bar()' }, { status: 400 })),
            { fallback: 'Не удалось сохранить' });
        expect(info.message).toBe('Не удалось сохранить');
    });

    it('uses the screen text for a server failure and keeps the trace id', async () => {
        const info = parseApiError(await failure(() => HttpResponse.json(
            { code: 'server.internal_error', message: 'Внутренняя ошибка сервера', traceId: 'trace-500' }, { status: 500 })),
            { fallback: 'Не удалось загрузить вопросы' });
        expect(info).toMatchObject({ message: 'Не удалось загрузить вопросы', traceId: 'trace-500', retryable: true });
    });

    it('falls back by status when the body is empty', async () => {
        expect(parseApiError(await failure(() => new HttpResponse(null, { status: 403 }))).message)
            .toBe('Недостаточно прав для этого действия');
        expect(parseApiError(await failure(() => new HttpResponse(null, { status: 502 }))).message)
            .toBe('На сервере произошла ошибка. Повторите позже');
    });

    it('lets the screen override a code', async () => {
        const info = parseApiError(await failure(() => HttpResponse.json(
            { code: 'access.forbidden', message: 'Недостаточно прав' }, { status: 403 })),
            { messages: { 'access.forbidden': 'Проверять отчёты может только преподаватель' } });
        expect(info.message).toBe('Проверять отчёты может только преподаватель');
    });

    it('reads retry timing from the body or the Retry-After header', async () => {
        const body = parseApiError(await failure(() => HttpResponse.json(
            { code: 'auth.rate_limited', message: 'x', remainingAttempts: 0, retryAfterSeconds: 45 }, { status: 429 })));
        expect(body).toMatchObject({ retryAfterSeconds: 45, remainingAttempts: 0, retryable: true });
        expect(body.message).toBe('Слишком много попыток. Повторите через 45 с');
        const header = parseApiError(await failure(() => new HttpResponse(null, { status: 429, headers: { 'Retry-After': '120' } })));
        expect(header.retryAfterSeconds).toBe(120);
    });

    it('detects a network failure', async () => {
        const info = parseApiError(await failure(() => HttpResponse.error()));
        expect(info).toMatchObject({
            status: null, code: 'network.offline', isNetwork: true, retryable: true,
            message: 'Нет связи с сервером. Проверьте интернет и повторите',
        });
    });

    it('detects a timeout of the axios instance', async () => {
        // XHR-перехватчик MSW в jsdom не соблюдает timeout; fetch-адаптер axios отрабатывает его так же, как браузер
        const info = parseApiError(await failure(async () => { await delay(500); return HttpResponse.json({}); },
            { timeout: 20, adapter: 'fetch' }));
        expect(info).toMatchObject({ code: 'network.timeout', isTimeout: true, retryable: true });
        expect(info.message).toBe('Сервер долго не отвечает. Повторите попытку');
    });

    it('detects a cancelled request', async () => {
        const controller = new AbortController();
        controller.abort();
        server.use(http.get(`${API}/probe`, () => HttpResponse.json({})));
        const error = await axiosInstance.get('/probe', { signal: controller.signal }).catch(e => e);
        expect(parseApiError(error)).toMatchObject({ code: 'request.cancelled', isCancelled: true, retryable: false });
    });

    it('parses fetch responses into ApiRequestError', async () => {
        const response = new Response(JSON.stringify({ code: 'auth.invalid_credentials', message: 'Неверная почта или пароль. Осталось попыток: 3', remainingAttempts: 3, traceId: 'f' }),
            { status: 401, headers: { 'Content-Type': 'application/json' } });
        const error = await apiRequestErrorFrom(response);
        expect(error).toBeInstanceOf(ApiRequestError);
        expect(error.message).toBe('Неверная почта или пароль. Осталось попыток: 3');
        expect(parseApiError(error, { messages: { 'auth.invalid_credentials': 'Своё' } }).message).toBe('Своё');
        expect(parseApiError(new TypeError('Failed to fetch')).code).toBe('network.offline');
        expect(parseApiError(new DOMException('t', 'TimeoutError')).code).toBe('network.timeout');
    });

    it('keeps unknown errors generic', () => {
        expect(parseApiError(new Error('boom'))).toMatchObject({ code: 'unknown', message: 'Что-то пошло не так. Повторите попытку' });
        expect(parseApiResponse(418, 'not json').code).toBe('http.418');
    });

    it('formats waiting time in Russian', () => {
        expect(formatRetryAfter(30)).toBe('30 с');
        expect(formatRetryAfter(61)).toBe('2 мин');
    });
});

describe('axios instance', () => {
    it('has a default timeout', () => {
        expect(axiosInstance.defaults.timeout).toBe(API_TIMEOUT_MS);
        expect(API_TIMEOUT_MS).toBe(30_000);
    });

    it('signals connection loss and recovery without changing the error', async () => {
        const states: string[] = [];
        const unsubscribe = subscribeConnection(state => states.push(state));
        const error = await failure(() => HttpResponse.error());
        expect(parseApiError(error).isNetwork).toBe(true);
        server.use(http.get(`${API}/ok`, () => HttpResponse.json({})));
        await axiosInstance.get('/ok');
        unsubscribe();
        expect(states).toEqual(['lost', 'restored']);
    });

    it('does not signal connection problems for HTTP errors', async () => {
        const listener = vi.fn();
        const unsubscribe = subscribeConnection(listener);
        await failure(() => new HttpResponse(null, { status: 500 }));
        unsubscribe();
        expect(listener).not.toHaveBeenCalled();
    });
});

describe('forum codes (CB-17)', () => {
    it('explains the forum rate limit with Retry-After and keeps the trace id', () => {
        const info = parseApiResponse(429, { code: 'forum.rate_limited', message: 'Слишком часто', traceId: 't-17' }, {}, '90');
        expect(info).toMatchObject({ code: 'forum.rate_limited', retryAfterSeconds: 90, traceId: 't-17', retryable: true });
        expect(info.message).toBe('Слишком часто. Отправьте снова через 2 мин — текст сохранён');
    });

    it('shows the server text for forum validation and the catalog text for missing topics', () => {
        expect(parseApiResponse(400, { code: 'forum.invalid', message: 'Заголовок — от 3 до 200 символов' }).message)
            .toBe('Заголовок — от 3 до 200 символов');
        expect(parseApiResponse(404, { code: 'forum.topic_not_found', message: 'x' }).message)
            .toBe(API_ERROR_MESSAGES['forum.topic_not_found']);
    });
});

describe('binary requests', () => {
    it('reads the coded error of a file request made as an array buffer', async () => {
        server.use(http.get(`${API}/file`, () => HttpResponse.json(
            { code: 'question.attachment_not_found', message: 'Вложение не найдено', traceId: 'bin-1' }, { status: 404 })));
        const error = await axiosInstance.get(`${API}/file`, { responseType: 'arraybuffer' }).catch(err => err);
        const info = parseApiError(error, { fallback: 'Не удалось скачать файл' });
        expect(info).toMatchObject({ status: 404, code: 'question.attachment_not_found', traceId: 'bin-1', message: 'Вложение не найдено' });
    });

    it('falls back when the binary error body is not JSON', async () => {
        server.use(http.get(`${API}/file`, () => new HttpResponse('<html>bad gateway</html>', { status: 502 })));
        const error = await axiosInstance.get(`${API}/file`, { responseType: 'arraybuffer' }).catch(err => err);
        expect(parseApiError(error, { fallback: 'Не удалось скачать файл' })).toMatchObject({ status: 502, code: 'http.502', message: 'Не удалось скачать файл' });
    });
});
