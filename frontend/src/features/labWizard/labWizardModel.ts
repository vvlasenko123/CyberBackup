import {
    flagSettingsErrors, flagSettingsPayload, hasFlagSettingsErrors, INITIAL_FLAG_SETTINGS, type FlagSettingsValue,
} from '../../components/LaboratoryFlagSettings/flagSettings';
import { serverNow } from '../../utils/serverClock';

/** Создание и правка работы по шагам (макет m12): модель формы, проверка шага, запрос и черновик. */

export type Difficulty = 1 | 2 | 3;

export type LabForm = {
    title: string;
    shortDescription: string;
    block: string;
    difficulty: Difficulty;
    maxPoints: string;
    description: string;
    narrative: string;
    goal: string;
    environmentUrl: string;
    credentials: string;
    groupIds: string[];
    restrictToGroups: boolean;
    deadline: string; // «2026-12-04T16:40» (как у datetime-local), время устройства
    isPublished: boolean;
    sortOrder: number;
};

export type HintDraft = {
    /** Идентификатор сохранённой подсказки: без него правка работы удалила бы и пересоздала подсказку */
    id: string | null;
    key: string;
    title: string;
    text: string;
    penalty: string;
};

export type WizardState = { form: LabForm; hints: HintDraft[]; flag: FlagSettingsValue };

export const STEPS = ['basics', 'content', 'flag', 'groups', 'preview'] as const;
export type Step = typeof STEPS[number];

export const STEP_TITLES: Record<Step, string> = {
    basics: 'Основное',
    content: 'Содержание и подсказки',
    flag: 'Флаг',
    groups: 'Группы и сроки',
    preview: 'Предпросмотр',
};

/** Краткое описание в списке работ: не длиннее 300 символов (то же правило на сервере). */
export const SHORT_DESCRIPTION_MAX_LENGTH = 300;

export const LIMITS = { title: 255, shortDescription: SHORT_DESCRIPTION_MAX_LENGTH, block: 255, maxPoints: 1000, hints: 20 } as const;

export const ERRORS = {
    titleRequired: 'Введите название работы',
    titleLong: `Название — не длиннее ${LIMITS.title} символов`,
    shortLong: `Краткое описание — не длиннее ${LIMITS.shortDescription} символов. Сократите текст`,
    blockRequired: 'Укажите блок, например «Веб-безопасность»',
    pointsRequired: `Баллы — целое число от 1 до ${LIMITS.maxPoints}`,
    descriptionRequired: 'Опишите задание: что студент должен сделать',
    urlInvalid: 'Адрес стенда начинается с http:// или https://',
    hintText: 'Текст подсказки не может быть пустым',
    hintPenalty: 'Штраф — целое число от 0 до максимума баллов',
    groupsRequired: 'Выберите хотя бы одну группу или откройте работу всем',
    deadlinePast: 'Срок уже прошёл — выберите дату позже',
} as const;

export type FieldErrors = Partial<Record<string, string>>;

let hintSeq = 0;
export const newHint = (): HintDraft => ({ id: null, key: `new-${Date.now().toString(36)}-${++hintSeq}`, title: '', text: '', penalty: '0' });

export const EMPTY_FORM: LabForm = {
    title: '', shortDescription: '', block: '', difficulty: 1, maxPoints: '', description: '', narrative: '', goal: '',
    environmentUrl: '', credentials: '', groupIds: [], restrictToGroups: false, deadline: '', isPublished: true, sortOrder: 0,
};

export const emptyState = (groupId?: string | null): WizardState => ({
    form: groupId ? { ...EMPTY_FORM, groupIds: [groupId], restrictToGroups: true } : EMPTY_FORM,
    hints: [],
    flag: INITIAL_FLAG_SETTINGS,
});

const isInteger = (value: string, min: number, max: number) => /^\d+$/.test(value.trim()) && Number(value) >= min && Number(value) <= max;

/** Ошибки одного шага: ключ — поле (`title`, `hint-<key>-text` и т. д.). */
export function stepErrors(step: Step, state: WizardState, options: { hasExpectedFlag: boolean; isNew: boolean }): FieldErrors {
    const { form, hints, flag } = state;
    const errors: FieldErrors = {};
    if (step === 'basics') {
        if (!form.title.trim()) errors.title = ERRORS.titleRequired;
        else if (form.title.trim().length > LIMITS.title) errors.title = ERRORS.titleLong;
        // Считаем как счётчик под полем — весь текст; старый длинный текст не обрезается молча, а не пускает дальше
        if (form.shortDescription.length > LIMITS.shortDescription) errors.shortDescription = ERRORS.shortLong;
        if (!form.block.trim()) errors.block = ERRORS.blockRequired;
        if (!isInteger(form.maxPoints, 1, LIMITS.maxPoints)) errors.maxPoints = ERRORS.pointsRequired;
    } else if (step === 'content') {
        if (!form.description.trim()) errors.description = ERRORS.descriptionRequired;
        if (form.environmentUrl.trim() && !/^https?:\/\/\S+$/i.test(form.environmentUrl.trim())) errors.environmentUrl = ERRORS.urlInvalid;
        const max = isInteger(form.maxPoints, 1, LIMITS.maxPoints) ? Number(form.maxPoints) : LIMITS.maxPoints;
        for (const hint of hints) {
            if (!hint.text.trim()) errors[`hint-${hint.key}-text`] = ERRORS.hintText;
            if (!isInteger(hint.penalty, 0, max)) errors[`hint-${hint.key}-penalty`] = ERRORS.hintPenalty;
        }
    } else if (step === 'flag') {
        const flagErrors = flagSettingsErrors(flag, options.hasExpectedFlag);
        if (hasFlagSettingsErrors(flagErrors)) Object.assign(errors, flagErrors);
    } else if (step === 'groups') {
        if (form.restrictToGroups && form.groupIds.length === 0) errors.groups = ERRORS.groupsRequired;
        // Новую работу со сроком в прошлом не создаём; у старой работы срок мог пройти законно
        if (options.isNew && form.deadline && new Date(form.deadline).getTime() < serverNow().getTime()) errors.deadline = ERRORS.deadlinePast;
    }
    return errors;
}

/** Первый шаг с ошибкой (или null) — для «Сохранить» с последнего шага. */
export function firstInvalidStep(state: WizardState, options: { hasExpectedFlag: boolean; isNew: boolean }): Step | null {
    return STEPS.find(step => Object.keys(stepErrors(step, state, options)).length > 0) ?? null;
}

export function toPayload({ form, hints, flag }: WizardState) {
    return {
        groupIds: form.restrictToGroups ? form.groupIds : [],
        title: form.title.trim(),
        shortDescription: form.shortDescription.trim(),
        description: form.description.trim(),
        narrative: form.narrative.trim(),
        goal: form.goal.trim(),
        environmentUrl: form.environmentUrl.trim() || null,
        credentials: form.credentials.trim() || null,
        difficulty: form.difficulty,
        block: form.block.trim(),
        maxPoints: Number(form.maxPoints),
        ...flagSettingsPayload(flag),
        isPublished: form.isPublished,
        sortOrder: form.sortOrder,
        deadlineAtUtc: form.deadline ? new Date(form.deadline).toISOString() : null,
        hints: hints.map((hint, index) => ({
            id: hint.id,
            orderNumber: index + 1,
            title: hint.title.trim() || null,
            text: hint.text.trim(),
            penaltyPoints: Number(hint.penalty) || 0,
        })),
    };
}

export const toLocalInput = (iso: string | null): string => {
    if (!iso) return '';
    const date = new Date(iso);
    if (Number.isNaN(date.getTime())) return '';
    const pad = (n: number) => String(n).padStart(2, '0');
    return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
};

// ── Черновик в localStorage ───────────────────────────────────────────
// Флаг (секрет) в черновик не попадает: его вводят заново, если не сохранили работу

export type Draft = { state: WizardState; step: Step; savedAt: string };

const DRAFT_VERSION = 1;
export const draftKey = (labId: string | null) => `lab-wizard-draft:v${DRAFT_VERSION}:${labId ?? 'new'}`;

export function saveDraft(key: string, state: WizardState, step: Step): string | null {
    const savedAt = new Date().toISOString();
    try {
        const safe: WizardState = { ...state, flag: { ...state.flag, expectedFlag: '' } };
        localStorage.setItem(key, JSON.stringify({ state: safe, step, savedAt } satisfies Draft));
        return savedAt;
    } catch {
        return null; // приватный режим или переполнение — форма работает и без черновика
    }
}

export function loadDraft(key: string): Draft | null {
    try {
        const raw = localStorage.getItem(key);
        if (!raw) return null;
        const draft = JSON.parse(raw) as Draft;
        if (!draft?.state?.form || !Array.isArray(draft.state.hints) || !STEPS.includes(draft.step)) return null;
        return { ...draft, state: { ...draft.state, form: { ...EMPTY_FORM, ...draft.state.form }, flag: { ...INITIAL_FLAG_SETTINGS, ...draft.state.flag, expectedFlag: '' } } };
    } catch {
        return null;
    }
}

export function clearDraft(key: string) {
    try { localStorage.removeItem(key); } catch { /* недоступное хранилище не мешает сохранению */ }
}
