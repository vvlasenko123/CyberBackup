import axios from 'axios';

/** Таймаут обычного запроса к API. */
export const API_TIMEOUT_MS = 30_000;
/** Таймаут загрузки файлов (отчёт до 10 МБ, вложения до 50 МБ) на медленной сети. */
export const UPLOAD_TIMEOUT_MS = 180_000;

export const NETWORK_ERROR_CODE = 'network.offline';
export const TIMEOUT_ERROR_CODE = 'network.timeout';
export const CANCELLED_ERROR_CODE = 'request.cancelled';
export const UNKNOWN_ERROR_CODE = 'unknown';

/** Разобранная ошибка запроса: всё, что нужно экрану, чтобы показать понятный текст и действие. */
export interface ApiErrorInfo {
    /** HTTP-статус; null — ответа не было (сеть, таймаут, отмена). */
    status: number | null;
    /** Код из каталога backend/docs/API_ERRORS.md или network.* для сбоев без ответа. */
    code: string;
    /** Текст для пользователя: что случилось и что делать. */
    message: string;
    /** Ошибки полей формы (ключ — имя поля в camelCase). */
    fieldErrors: Record<string, string[]>;
    /** Идентификатор запроса для обращения в поддержку. */
    traceId: string | null;
    isNetwork: boolean;
    isTimeout: boolean;
    isCancelled: boolean;
    /** Через сколько секунд можно повторить (лимиты попыток, 429). */
    retryAfterSeconds: number | null;
    /** Сколько попыток осталось (вход, смена пароля). */
    remainingAttempts: number | null;
    /** Повтор того же запроса имеет смысл: сеть, таймаут, 408, 429, 5xx. */
    retryable: boolean;
}

type MessageSource = string | ((error: ApiErrorInfo) => string);

const minutes = new Intl.NumberFormat('ru-RU', { style: 'unit', unit: 'minute', unitDisplay: 'short' });
const seconds = new Intl.NumberFormat('ru-RU', { style: 'unit', unit: 'second', unitDisplay: 'short' });

/** «через 45 с» / «через 5 мин». */
export const formatRetryAfter = (value: number) =>
    value < 60 ? seconds.format(Math.max(1, Math.ceil(value))) : minutes.format(Math.ceil(value / 60));

const attemptsLeft = (error: ApiErrorInfo) => error.retryAfterSeconds
    ? ` Вход заблокирован, повторите через ${formatRetryAfter(error.retryAfterSeconds)}`
    : error.remainingAttempts !== null ? ` Осталось попыток: ${error.remainingAttempts}` : '';

/**
 * Человеческие сообщения по коду. Если кода нет в словаре, показывается сообщение сервера
 * (оно уже по-русски и без технических деталей), а для общих сбоев — текст экрана.
 */
export const API_ERROR_MESSAGES: Record<string, MessageSource> = {
    [NETWORK_ERROR_CODE]: 'Нет связи с сервером. Проверьте интернет и повторите',
    [TIMEOUT_ERROR_CODE]: 'Сервер долго не отвечает. Повторите попытку',
    'auth.required': 'Сессия закончилась. Войдите снова',
    'auth.invalid_token': 'Сессия закончилась. Войдите снова',
    'auth.invalid_credentials': error => `Неверная почта или пароль.${attemptsLeft(error)}`,
    'auth.invalid_password': error => `Текущий пароль указан неверно.${attemptsLeft(error)}`,
    'auth.rate_limited': error => error.retryAfterSeconds
        ? `Слишком много попыток. Повторите через ${formatRetryAfter(error.retryAfterSeconds)}`
        : 'Слишком много попыток. Повторите чуть позже',
    'auth.account_deactivated': 'Аккаунт отключён. Обратитесь к администратору',
    'auth.session_expired': 'Сессия закончилась. Войдите снова',
    'laboratory_flag.attempts_exceeded': error => error.retryAfterSeconds
        ? `Слишком много неверных флагов. Повторите через ${formatRetryAfter(error.retryAfterSeconds)}`
        : 'Слишком много неверных флагов. Повторите чуть позже',
    'access.forbidden': 'Недостаточно прав для этого действия',
    'resource.not_found': 'Не нашли то, что вы ищете. Возможно, это удалили',
    'request.too_large': 'Файл слишком большой. Выберите файл меньше',
    'request.rate_limited': 'Слишком много запросов. Подождите немного и повторите',
    'request.timeout': 'Соединение слишком медленное. Повторите попытку',
    'request.invalid': 'Проверьте отмеченные поля',
    'laboratory_manual.file_required': 'Выберите файл методички',
    'laboratory_manual.file_too_large': 'Методичка больше 20 МБ. Сожмите скриншоты или разделите файл',
    'laboratory_manual.invalid_file_type': 'Методичка — файл PDF или DOCX. Сохраните её в одном из этих форматов',
    'laboratory_manual.not_found': 'Методичка не найдена: преподаватель мог её убрать. Обновите страницу',
    'laboratory_report.file_too_large': 'Файл больше 10 МБ. Сожмите отчёт или сохраните его в PDF',
    'laboratory_report.invalid_file_type': 'Подходят только файлы PDF и DOCX',
    'laboratory_report.pending_review': 'Предыдущая версия ещё на проверке. Новую можно отправить после ответа преподавателя',
    'laboratory_report.accepted_final': 'Отчёт уже принят — новую версию отправлять не нужно',
    'laboratory_report.resubmit_forbidden': 'Преподаватель закрыл повторную отправку. Напишите ему, если нужно',
    'laboratory_report.deadline_expired': 'Срок сдачи истёк. Напишите преподавателю',
    'laboratory_report.not_pending_review': 'Этот отчёт уже проверен. Данные на странице обновлены',
    'laboratory_report.not_found': 'Отчёт не найден или недоступен',
    'laboratory.not_found': 'Лабораторная не найдена или недоступна',
    'laboratory.personal_flags_unavailable': 'Персональные флаги не настроены на сервере. Выберите общий флаг или напишите администратору',
    'laboratory.flag_secret_unavailable': 'У работы нет персонального флага. Сохраните её в этом режиме и откройте снова',
    'laboratory.flag_template_invalid': 'Шаблон флага: ровно один %s, латиница, цифры и _-{}[]():.@#!+=/',
    'laboratory.flag_mode_invalid': 'Выберите режим флага: общий или персональный',
    'analytics.period_invalid': 'Выберите период не длиннее 53 недель: начало — не позже конца',
    'laboratory.archived': 'Работа в архиве. Верните её из архива, чтобы изменить',
    'laboratory_copy.deadline_past': 'Новый срок уже прошёл. Укажите дату в будущем или больший сдвиг',
    'laboratory_copy.deadline_conflict': 'Укажите либо новый срок, либо сдвиг в днях',
    'laboratory_copy.shift_invalid': 'Сдвиг срока — от 1 до 3650 дней',
    'laboratory_copy.period_label_invalid': 'Подпись периода — до 50 символов',
    'laboratory_copy.selection_invalid': 'Выберите работы для копирования заново',
    'laboratory_copy.flag_secret_invalid': 'Выберите, что сделать с секретом флага: новый или тот же',
    'laboratory.groups_forbidden': 'Можно выбрать только свои группы. Обновите список групп',
    'request.idempotency_key_invalid': 'Не удалось повторить запрос. Обновите страницу и попробуйте снова',
    'request.idempotency_key_reused': 'Эта операция уже выполнялась с другими данными. Обновите страницу и повторите',
    'question.closed': 'Вопрос закрыт. Задайте новый, если нужно',
    'question.not_found': 'Вопрос не найден или уже закрыт',
    'forum.topic_not_found': 'Тема не найдена: её удалили или скрыли. Вернитесь к списку тем',
    'forum.reply_not_found': 'Ответ не найден: его удалили или скрыли. Тема обновлена',
    'forum.accept_forbidden': 'Решение отмечают автор темы и преподаватель',
    'forum.laboratory_invalid': 'Выберите лабораторную из списка доступных вам',
    'forum.rate_limited': error => error.retryAfterSeconds
        ? `Слишком часто. Отправьте снова через ${formatRetryAfter(error.retryAfterSeconds)} — текст сохранён`
        : 'Слишком часто. Подождите немного и отправьте снова — текст сохранён',
};

/** Коды общих сбоев: для них уместнее текст экрана («Не удалось сохранить проверку…»). */
const GENERIC_CODES = new Set(['server.internal_error', 'request.rejected', UNKNOWN_ERROR_CODE]);

const STATUS_MESSAGES: Record<number, string> = {
    400: 'Сервер не принял данные. Проверьте поля и повторите',
    401: 'Сессия закончилась. Войдите снова',
    403: 'Недостаточно прав для этого действия',
    404: 'Не нашли то, что вы ищете. Возможно, это удалили',
    409: 'Данные уже изменились. Обновите страницу и повторите',
    413: 'Файл слишком большой. Выберите файл меньше',
    429: 'Слишком много запросов. Подождите немного и повторите',
};
const SERVER_FAILURE_MESSAGE = 'На сервере произошла ошибка. Повторите позже';
const UNKNOWN_FAILURE_MESSAGE = 'Что-то пошло не так. Повторите попытку';

export interface ParseOptions {
    /** Тексты экрана по коду; важнее общего словаря. */
    messages?: Record<string, MessageSource>;
    /** Текст экрана для общих сбоев (500, неизвестный ответ). */
    fallback?: string;
}

const hasCyrillic = (value: string) => /[а-яё]/i.test(value);

const asNumber = (value: unknown) => typeof value === 'number' && Number.isFinite(value) ? value : null;

function readFieldErrors(value: unknown): Record<string, string[]> {
    if (!value || typeof value !== 'object') return {};
    const result: Record<string, string[]> = {};
    for (const [field, messages] of Object.entries(value as Record<string, unknown>)) {
        const list = (Array.isArray(messages) ? messages : [messages])
            .filter((item): item is string => typeof item === 'string' && item.length > 0);
        if (list.length) result[field] = list;
    }
    return result;
}

function retryAfterHeader(value: unknown) {
    const parsed = typeof value === 'string' ? Number.parseInt(value, 10) : NaN;
    return Number.isFinite(parsed) ? parsed : null;
}

function resolveMessage(info: ApiErrorInfo, serverMessage: string | null, options: ParseOptions) {
    const pick = (source: MessageSource | undefined) => typeof source === 'function' ? source(info) : source;
    const own = pick(options.messages?.[info.code]);
    if (own) return own;
    if (!GENERIC_CODES.has(info.code)) {
        const known = pick(API_ERROR_MESSAGES[info.code]);
        if (known) return known;
        if (serverMessage && hasCyrillic(serverMessage)) return serverMessage;
    }
    if (options.fallback) return options.fallback;
    if (info.status !== null && info.status >= 500) return SERVER_FAILURE_MESSAGE;
    return (info.status !== null && STATUS_MESSAGES[info.status]) || UNKNOWN_FAILURE_MESSAGE;
}

function build(partial: Omit<ApiErrorInfo, 'message' | 'retryable'>, serverMessage: string | null, options: ParseOptions): ApiErrorInfo {
    const status = partial.status;
    const info: ApiErrorInfo = {
        ...partial,
        message: '',
        retryable: partial.isNetwork || partial.isTimeout
            || status === 408 || status === 429 || (status !== null && status >= 500),
    };
    info.message = resolveMessage(info, serverMessage, options);
    return info;
}

/** Тело ошибки бинарного запроса (`responseType: 'arraybuffer'`, файлы) — тот же JSON, но байтами. */
function decodeBinaryBody(body: unknown): unknown {
    const tag = Object.prototype.toString.call(body);
    if (tag !== '[object ArrayBuffer]' && !ArrayBuffer.isView(body)) return body;
    try {
        return JSON.parse(new TextDecoder().decode(body as ArrayBuffer | ArrayBufferView));
    } catch {
        return null;
    }
}

/** Разобрать тело ответа об ошибке (для fetch и axios). */
export function parseApiResponse(status: number, rawBody: unknown, options: ParseOptions = {}, retryAfter: unknown = null): ApiErrorInfo {
    const body = decodeBinaryBody(rawBody);
    const data = body && typeof body === 'object' ? body as Record<string, unknown> : {};
    const code = typeof data.code === 'string' && data.code ? data.code : `http.${status}`;
    return build({
        status,
        code,
        fieldErrors: readFieldErrors(data.errors),
        traceId: typeof data.traceId === 'string' ? data.traceId : null,
        isNetwork: false,
        isTimeout: false,
        isCancelled: false,
        retryAfterSeconds: asNumber(data.retryAfterSeconds) ?? retryAfterHeader(retryAfter),
        remainingAttempts: asNumber(data.remainingAttempts),
    }, typeof data.message === 'string' ? data.message : null, options);
}

function failure(code: string, options: ParseOptions): ApiErrorInfo {
    return build({
        status: null,
        code,
        fieldErrors: {},
        traceId: null,
        isNetwork: code === NETWORK_ERROR_CODE,
        isTimeout: code === TIMEOUT_ERROR_CODE,
        isCancelled: code === CANCELLED_ERROR_CODE,
        retryAfterSeconds: null,
        remainingAttempts: null,
    }, null, options);
}

/** Ошибка fetch-запроса с уже разобранным ответом; message — текст для пользователя. */
export class ApiRequestError extends Error {
    readonly info: ApiErrorInfo;
    /** Сообщение сервера как есть, чтобы экран мог выбрать свой текст. */
    readonly serverMessage: string | null;

    constructor(info: ApiErrorInfo, serverMessage: string | null = null) {
        super(info.message);
        this.name = 'ApiRequestError';
        this.info = info;
        this.serverMessage = serverMessage;
    }
}

/** Разобрать неуспешный ответ fetch в ApiRequestError. */
export async function apiRequestErrorFrom(response: Response, options: ParseOptions = {}): Promise<ApiRequestError> {
    let body: unknown = null;
    try {
        body = await response.json();
    } catch { /* Тело не JSON — достаточно статуса. */ }
    const message = body && typeof body === 'object' && typeof (body as { message?: unknown }).message === 'string'
        ? (body as { message: string }).message : null;
    return new ApiRequestError(
        parseApiResponse(response.status, body, options, response.headers.get('Retry-After')), message);
}

/** Привести любую ошибку запроса (axios, fetch, ApiRequestError) к ApiErrorInfo. */
export function parseApiError(error: unknown, options: ParseOptions = {}): ApiErrorInfo {
    if (error instanceof ApiRequestError) {
        const info = { ...error.info };
        info.message = resolveMessage(info, error.serverMessage, options);
        return info;
    }
    if (axios.isCancel(error)) return failure(CANCELLED_ERROR_CODE, options);
    if (axios.isAxiosError(error)) {
        if (error.response) {
            const body = typeof error.response.data === 'string' ? safeJson(error.response.data) : error.response.data;
            return parseApiResponse(error.response.status, body, options, error.response.headers?.['retry-after']);
        }
        if (error.code === 'ECONNABORTED' || error.code === 'ETIMEDOUT') return failure(TIMEOUT_ERROR_CODE, options);
        if (error.code === 'ERR_CANCELED') return failure(CANCELLED_ERROR_CODE, options);
        return failure(NETWORK_ERROR_CODE, options);
    }
    // AbortSignal.timeout() отклоняет fetch с TimeoutError, ручная отмена — AbortError (сравниваем по имени:
    // DOMException из разных окружений не проходит instanceof)
    const name = error && typeof error === 'object' ? (error as { name?: unknown }).name : undefined;
    if (name === 'TimeoutError') return failure(TIMEOUT_ERROR_CODE, options);
    if (name === 'AbortError') return failure(CANCELLED_ERROR_CODE, options);
    // fetch сообщает о недоступной сети TypeError'ом («Failed to fetch», «Load failed» в Safari)
    if (error instanceof TypeError) return failure(NETWORK_ERROR_CODE, options);
    return failure(UNKNOWN_ERROR_CODE, options);
}

function safeJson(value: string): unknown {
    try {
        return JSON.parse(value);
    } catch {
        return null;
    }
}

/** Первая ошибка поля, если сервер её прислал. */
export const fieldError = (info: ApiErrorInfo | null | undefined, field: string) => info?.fieldErrors[field]?.[0];

// ---------- общий сигнал о потере связи (для тоста в AppLayout) ----------

export type ConnectionState = 'lost' | 'slow' | 'restored';
type ConnectionListener = (state: ConnectionState) => void;

const connectionListeners = new Set<ConnectionListener>();
let lastConnectionState: ConnectionState = 'restored';

export function subscribeConnection(listener: ConnectionListener) {
    connectionListeners.add(listener);
    return () => { connectionListeners.delete(listener); };
}

export function reportConnection(state: ConnectionState) {
    if (state === lastConnectionState) return;
    lastConnectionState = state;
    connectionListeners.forEach(listener => listener(state));
}

/** Сообщить слушателям о сетевом сбое или таймауте; остальные ошибки обрабатывают экраны. */
export function reportRequestFailure(error: unknown) {
    const info = parseApiError(error);
    if (info.isNetwork) reportConnection('lost');
    else if (info.isTimeout) reportConnection('slow');
}
