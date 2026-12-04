import axiosInstance from '../../utils/axiosInstance';
import { CANCELLED_ERROR_CODE, parseApiError } from '../../utils/apiError';

/** Режим флага работы (CB-18): 0 — общий флаг, 1 — персональный */
export type FlagMode = 0 | 1;

export const FLAG_MODE = { static: 0, personal: 1 } as const;

export const DEFAULT_FLAG_TEMPLATE = 'NEO{%s}';
export const FLAG_PLACEHOLDER = '%s';
const TEMPLATE_MIN = 2;
const TEMPLATE_MAX = 100;
const TEMPLATE_SYMBOLS = '_-{}[]():.@#!+=/';

export type FlagSettingsValue = {
    hasFlag: boolean;
    flagMode: FlagMode;
    expectedFlag: string;
    flagTemplate: string;
};

export type FlagSettingsErrors = {
    expectedFlag?: string;
    flagTemplate?: string;
};

export const FLAG_TEXT = {
    section: 'Проверка флагом',
    hasFlag: 'Студенты сдают флаг',
    modeLegend: 'Какой флаг',
    staticMode: 'Общий флаг',
    staticHint: 'Одно значение для всех студентов.',
    personalMode: 'Персональный флаг',
    personalHint: 'У каждого студента свой флаг: стенд вычисляет его по ключу стенда студента. Флаг соседа не засчитывается.',
    expectedFlag: 'Флаг',
    expectedFlagKeep: 'Оставьте пустым, чтобы не менять текущий флаг',
    template: 'Шаблон флага',
    templateHint: 'Ровно один %s — на его место встанут 16 символов, свои у каждого студента. Латиница, цифры и _-{}[]():.@#!+=/',
    secretAfterSave: 'Секрет для настройки стенда появится в редактировании работы после сохранения.',
    errorExpectedFlag: 'Введите флаг, который должны сдать студенты',
    errorTemplateLength: `Шаблон — от ${TEMPLATE_MIN} до ${TEMPLATE_MAX} символов`,
    errorTemplatePlaceholder: 'В шаблоне должен быть ровно один %s',
    errorTemplateSymbols: 'Допустимы латиница, цифры и _-{}[]():.@#!+=/ без пробелов',
} as const;

export const INITIAL_FLAG_SETTINGS: FlagSettingsValue = {
    hasFlag: false,
    flagMode: FLAG_MODE.static,
    expectedFlag: '',
    flagTemplate: DEFAULT_FLAG_TEMPLATE,
};

/** Те же правила, что у сервера (PersonalFlagFormula.IsValidTemplate) */
export function validateFlagTemplate(template: string): string | null {
    const value = template.trim();
    if (value.length < TEMPLATE_MIN || value.length > TEMPLATE_MAX) return FLAG_TEXT.errorTemplateLength;
    const parts = value.split(FLAG_PLACEHOLDER);
    if (parts.length !== 2) return FLAG_TEXT.errorTemplatePlaceholder;
    const rest = parts.join('');
    const allowed = [...rest].every(char => /[A-Za-z0-9]/.test(char) || TEMPLATE_SYMBOLS.includes(char));
    return allowed ? null : FLAG_TEXT.errorTemplateSymbols;
}

export function flagSettingsErrors(value: FlagSettingsValue, hasExpectedFlag = false): FlagSettingsErrors {
    if (!value.hasFlag) return {};
    if (value.flagMode === FLAG_MODE.personal) {
        const template = validateFlagTemplate(value.flagTemplate);
        return template ? { flagTemplate: template } : {};
    }
    return !hasExpectedFlag && !value.expectedFlag.trim() ? { expectedFlag: FLAG_TEXT.errorExpectedFlag } : {};
}

export const hasFlagSettingsErrors = (errors: FlagSettingsErrors) => Boolean(errors.expectedFlag || errors.flagTemplate);

export function flagSettingsPayload(value: FlagSettingsValue) {
    const personal = value.hasFlag && value.flagMode === FLAG_MODE.personal;
    return {
        hasFlag: value.hasFlag,
        flagMode: value.hasFlag ? value.flagMode : FLAG_MODE.static,
        expectedFlag: value.hasFlag && !personal && value.expectedFlag.trim() ? value.expectedFlag.trim() : null,
        flagTemplate: personal ? value.flagTemplate.trim() : null,
    };
}

export type FlagSecret = { secret: string; template: string };

export type ForeignFlagAttempt = {
    attemptId: string;
    studentId: string;
    studentFullName: string;
    studentGroupName: string | null;
    ownerId: string | null;
    ownerFullName: string | null;
    attemptedAtUtc: string;
};

export type ForeignFlagAttemptPage = {
    items: ForeignFlagAttempt[];
    totalCount: number;
    page: number;
    pageSize: number;
};

const base = (labId: string) => `/public/api/v1/teacher/laboratories/${encodeURIComponent(labId)}`;

export async function fetchFlagSecret(labId: string, signal?: AbortSignal) {
    const response = await axiosInstance.get<FlagSecret>(`${base(labId)}/flag-secret`, { signal });
    return response.data;
}

export async function regenerateFlagSecret(labId: string, signal?: AbortSignal) {
    const response = await axiosInstance.post<FlagSecret>(`${base(labId)}/flag-secret/regenerate`, null, { signal });
    return response.data;
}

export const FOREIGN_PAGE_SIZE = 20;

export async function fetchForeignFlagAttempts(labId: string, page: number, signal?: AbortSignal) {
    const response = await axiosInstance.get<ForeignFlagAttemptPage>(`${base(labId)}/foreign-flag-attempts`, {
        params: { page, pageSize: FOREIGN_PAGE_SIZE },
        signal,
    });
    return response.data;
}

/** Понятный текст ошибки по коду API (общий словарь CB-9) или текст экрана для общих сбоев */
export const apiErrorMessage = (error: unknown, fallback: string) => parseApiError(error, { fallback }).message;

export const isAbort = (error: unknown) => parseApiError(error).code === CANCELLED_ERROR_CODE;
