import type { LinkErrorCode } from '../../features/auth/recoveryApi';

/** Тексты экранов восстановления пароля и подтверждения адреса (макеты CB-20, стр. 26–35). */
export const RECOVERY_TEXT = {
    backToLogin: 'Вернуться ко входу',
    loading: 'Проверяем ссылку…',

    forgotTitle: 'Восстановление пароля',
    forgotSubtitle: 'Введите почту, с которой Вы входите в NeoLab. Мы пришлём ссылку для смены пароля.',
    emailLabel: 'Email',
    emailPlaceholder: 'student@urfu.ru',
    emailRequired: 'Введите почту',
    emailInvalid: 'Проверьте адрес: например, student@urfu.ru',
    sendLink: 'Отправить ссылку',
    sending: 'Отправляем…',
    sendFailed: 'Не удалось отправить ссылку. Повторите попытку',

    sentTitle: 'Проверьте почту',
    sentText: (email: string) =>
        `Если к адресу ${email} привязан аккаунт NeoLab, на него придёт письмо со ссылкой для смены пароля.`,
    sentHint: 'Письмо может прийти в течение нескольких минут. Проверьте папку «Спам».',
    changeEmail: 'Изменить адрес',

    resetTitle: 'Новый пароль',
    resetSubtitle: 'Придумайте новый пароль для входа в NeoLab.',
    newPassword: 'Новый пароль',
    repeatPassword: 'Повторите пароль',
    passwordHint: 'Не менее 8 символов',
    passwordTooShort: 'Пароль короче 8 символов',
    passwordTooLong: 'Пароль длиннее 128 символов',
    passwordBlank: 'Пароль не может состоять только из пробелов',
    passwordsDiffer: 'Пароли не совпадают',
    repeatRequired: 'Повторите пароль',
    savePassword: 'Сохранить пароль',
    saving: 'Сохраняем…',
    saveFailed: 'Не удалось сохранить пароль. Повторите попытку',
    validateFailed: 'Не удалось проверить ссылку. Повторите попытку',
    expiresAt: (time: string) => `Ссылка действует до ${time}.`,
    showPassword: 'Показать пароль',
    hidePassword: 'Скрыть пароль',

    expiredTitle: 'Ссылка устарела',
    expiredText: 'Срок действия ссылки истёк. Запросите новую, чтобы сменить пароль.',
    usedTitle: 'Ссылка уже использована',
    usedText: 'По этой ссылке пароль уже изменён. Если это были не Вы, запросите новую ссылку.',
    invalidTitle: 'Ссылка недействительна',
    invalidText: 'Ссылка неполная или устарела. Запросите новую, чтобы сменить пароль.',
    requestNewLink: 'Запросить новую ссылку',

    doneTitle: 'Пароль изменён',
    doneText: 'Теперь Вы можете войти в NeoLab с новым паролем.',
    signIn: 'Войти',

    confirmTitle: 'Подтверждение адреса',
    confirming: 'Подтверждаем адрес…',
    confirmedTitle: 'Адрес подтверждён',
    confirmedText: 'Спасибо! Адрес почты подтверждён — теперь по нему можно восстановить пароль.',
    confirmFailed: 'Не удалось подтвердить адрес. Повторите попытку',
    confirmExpiredText: 'Срок действия ссылки истёк. Отправим новое письмо для подтверждения.',
    confirmUsedText: 'Эта ссылка уже использована. Если адрес ещё не подтверждён, отправим новое письмо.',
    confirmInvalidText: 'Ссылка неполная или устарела. Отправим новое письмо для подтверждения.',
    confirmPromptTitle: 'Подтвердите адрес',
    confirmPromptText: 'Мы отправим письмо со ссылкой на адрес Вашего аккаунта.',
    confirmLoginText: 'Войдите, чтобы получить новое письмо для подтверждения адреса.',
    resend: 'Отправить письмо ещё раз',
    resending: 'Отправляем…',
    resent: 'Письмо отправлено. Проверьте почту — ссылка действует 48 часов.',
    alreadyConfirmed: 'Адрес уже подтверждён — ничего делать не нужно.',
    resendFailed: 'Не удалось отправить письмо. Повторите попытку',
    toDashboard: 'На главную',
} as const;

/** Сообщения по кодам ошибок для этих экранов (важнее общего словаря parseApiError). */
export const RECOVERY_ERROR_MESSAGES = {
    'auth.rate_limited': (error: { retryAfterSeconds: number | null }) => error.retryAfterSeconds
        ? `Слишком много запросов. Повторите через ${formatWait(error.retryAfterSeconds)}`
        : 'Слишком много запросов. Повторите чуть позже',
};

const minutes = new Intl.NumberFormat('ru-RU', { style: 'unit', unit: 'minute', unitDisplay: 'long' });
const seconds = new Intl.NumberFormat('ru-RU', { style: 'unit', unit: 'second', unitDisplay: 'long' });

function formatWait(value: number) {
    return value < 60 ? seconds.format(Math.max(1, Math.ceil(value))) : minutes.format(Math.ceil(value / 60));
}

/** Время окончания ссылки: «14:35». */
export const formatLinkTime = (iso: string) =>
    new Intl.DateTimeFormat('ru-RU', { hour: '2-digit', minute: '2-digit' }).format(new Date(iso));

/** Политика пароля из макета (стр. 30, 33) и бэкенда (PasswordPolicy: 8–128 символов). */
export const PASSWORD_MIN_LENGTH = 8;
export const PASSWORD_MAX_LENGTH = 128;

export function passwordProblem(password: string): string | null {
    if (password.length < PASSWORD_MIN_LENGTH) return RECOVERY_TEXT.passwordTooShort;
    if (password.length > PASSWORD_MAX_LENGTH) return RECOVERY_TEXT.passwordTooLong;
    if (!password.trim()) return RECOVERY_TEXT.passwordBlank;
    return null;
}

/** Достаточно проверки формы: точную проверку делает сервер. */
export const looksLikeEmail = (value: string) => /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value);

/** Заголовок и текст для отказа по ссылке сброса пароля (макет «Ссылка устарела», стр. 32). */
export const RESET_LINK_PROBLEMS: Record<LinkErrorCode, { title: string; text: string }> = {
    'auth.link_expired': { title: RECOVERY_TEXT.expiredTitle, text: RECOVERY_TEXT.expiredText },
    'auth.link_used': { title: RECOVERY_TEXT.usedTitle, text: RECOVERY_TEXT.usedText },
    'auth.link_invalid': { title: RECOVERY_TEXT.invalidTitle, text: RECOVERY_TEXT.invalidText },
};

/** То же для ссылки подтверждения адреса: вместо новой ссылки предлагается новое письмо. */
export const CONFIRM_LINK_PROBLEMS: Record<LinkErrorCode, { title: string; text: string }> = {
    'auth.link_expired': { title: RECOVERY_TEXT.expiredTitle, text: RECOVERY_TEXT.confirmExpiredText },
    'auth.link_used': { title: RECOVERY_TEXT.usedTitle, text: RECOVERY_TEXT.confirmUsedText },
    'auth.link_invalid': { title: RECOVERY_TEXT.invalidTitle, text: RECOVERY_TEXT.confirmInvalidText },
};
