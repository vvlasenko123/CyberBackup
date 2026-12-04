import axios from 'axios';
import axiosInstance from '../../utils/axiosInstance';

/** Ответ `GET/PUT /public/api/v1/user/me`. Контакты приходят нормализованными с сервера. */
export interface Profile {
    id: string;
    email: string;
    fullName: string;
    role: number;
    createdAt?: string;
    avatarUpdatedAt: string | null;
    phone: string | null;
    telegram: string | null;
    vk: string | null;
    about: string | null;
}

/** Поля, которые пользователь меняет сам. VK в интерфейсе скрыт, но передаётся обратно без изменений. */
export interface ProfileForm {
    phone: string;
    telegram: string;
    about: string;
}

export type ProfileField = keyof ProfileForm | 'avatar';
export type ProfileErrors = Partial<Record<ProfileField, string>>;

/** Значения согласованы с сервером: `ContactNormalizer.AboutMaxLength`, `AvatarLimits` (AvatarDtos.cs). */
export const ABOUT_MAX_LENGTH = 300;
export const AVATAR_MAX_BYTES = 1024 * 1024;
export const AVATAR_MAX_LABEL = '1 МБ';
export const AVATAR_TYPES = ['image/jpeg', 'image/png', 'image/webp'];
export const AVATAR_HINT = `JPG, PNG или WebP, до ${AVATAR_MAX_LABEL}`;

const ME_PATH = '/public/api/v1/user/me';
const AVATAR_PATH = `${ME_PATH}/avatar`;
const REQUEST_TIMEOUT_MS = 20_000;
const UPLOAD_TIMEOUT_MS = 60_000;

const nullable = (value: unknown): string | null => (typeof value === 'string' && value !== '' ? value : null);

const toProfile = (data: Partial<Profile>): Profile => ({
    id: String(data.id ?? ''),
    email: data.email ?? '',
    fullName: data.fullName ?? '',
    role: data.role ?? 0,
    createdAt: data.createdAt,
    avatarUpdatedAt: nullable(data.avatarUpdatedAt),
    phone: nullable(data.phone),
    telegram: nullable(data.telegram),
    vk: nullable(data.vk),
    about: nullable(data.about),
});

export const fetchMyProfile = async (signal?: AbortSignal): Promise<Profile> => {
    const res = await axiosInstance.get<Profile>(ME_PATH, { signal, timeout: REQUEST_TIMEOUT_MS });
    return toProfile(res.data);
};

/** PUT — полная замена: телефон, Telegram, «О себе» и сохранённый VK. Пустая строка очищает поле. */
export const updateMyProfile = async (form: ProfileForm, vk: string | null): Promise<Profile> => {
    const res = await axiosInstance.put<Profile>(ME_PATH, {
        phone: form.phone.trim(),
        telegram: form.telegram.trim(),
        vk: vk ?? '',
        about: form.about.trim(),
    }, { timeout: REQUEST_TIMEOUT_MS });
    return toProfile(res.data);
};

export const uploadAvatar = async (
    file: File,
    options: { onProgress?: (percent: number) => void; signal?: AbortSignal } = {},
): Promise<string> => {
    const body = new FormData();
    body.append('file', file);
    const res = await axiosInstance.put<{ avatarUpdatedAt: string }>(AVATAR_PATH, body, {
        headers: { 'Content-Type': 'multipart/form-data' },
        timeout: UPLOAD_TIMEOUT_MS,
        signal: options.signal,
        onUploadProgress: event => {
            if (options.onProgress && event.total) options.onProgress(Math.round((event.loaded / event.total) * 100));
        },
    });
    return res.data.avatarUpdatedAt;
};

export const deleteAvatar = async (): Promise<void> => {
    await axiosInstance.delete(AVATAR_PATH, { timeout: REQUEST_TIMEOUT_MS });
};

// ---------- изображение аватара ----------

/** Только что загруженный файл показываем без повторного скачивания. */
const primedAvatars = new Map<string, Blob>();
const avatarKey = (userId: string, version: string) => `${userId}:${version}`;

export const primeAvatar = (userId: string, version: string, blob: Blob) => {
    primedAvatars.set(avatarKey(userId, version), blob);
};

/**
 * `<img src>` не может передать заголовок Authorization, поэтому картинку получаем через axiosInstance
 * (с продлением сессии) и показываем как objectURL. Параметр `v` сбрасывает кеш браузера при смене аватара.
 */
export const fetchAvatarBlob = async (userId: string, version: string, signal?: AbortSignal): Promise<Blob> => {
    const primed = primedAvatars.get(avatarKey(userId, version));
    if (primed) {
        primedAvatars.delete(avatarKey(userId, version));
        return primed;
    }
    const res = await axiosInstance.get<Blob>(`/public/api/v1/user/${encodeURIComponent(userId)}/avatar`, {
        params: { v: version },
        responseType: 'blob',
        signal,
        timeout: REQUEST_TIMEOUT_MS,
    });
    return res.data;
};

// ---------- проверка на клиенте (повторяет правила сервера) ----------

const PHONE_ALLOWED = /^\+?[\d\s()-]+$/;
const TELEGRAM_RE = /^[A-Za-z][A-Za-z0-9_]{4,31}$/;
const TELEGRAM_URL_PREFIX = /^(https?:\/\/)?(www\.)?(t\.me|telegram\.me)\//i;
// eslint-disable-next-line no-control-regex -- ищем именно управляющие символы, как сервер
const FORBIDDEN_CONTROL = /[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F-\u009F]/;

export const PHONE_ERROR = 'Номер: от 10 до 15 цифр, например +7 900 123-45-67';
export const TELEGRAM_ERROR = 'Имя от 5 до 32 символов: латиница, цифры и _, первая — буква';
export const ABOUT_LENGTH_ERROR = `Сократите текст до ${ABOUT_MAX_LENGTH} символов`;
export const ABOUT_CHARS_ERROR = 'Уберите из текста служебные символы';

export const normalizeTelegram = (value: string) => {
    let input = value.trim().replace(TELEGRAM_URL_PREFIX, '').replace(/\/+$/, '');
    if (input.startsWith('@')) input = input.slice(1);
    return input;
};

export const normalizeAbout = (value: string) => value.replace(/\r\n?/g, '\n').trim();

export const validateProfile = (form: ProfileForm): ProfileErrors => {
    const errors: ProfileErrors = {};
    const phone = form.phone.trim();
    if (phone) {
        const digits = phone.replace(/\D/g, '').length;
        if (!PHONE_ALLOWED.test(phone) || phone.indexOf('+') > 0 || digits < 10 || digits > 15) {
            errors.phone = PHONE_ERROR;
        }
    }
    if (form.telegram.trim() && !TELEGRAM_RE.test(normalizeTelegram(form.telegram))) {
        errors.telegram = TELEGRAM_ERROR;
    }
    const about = normalizeAbout(form.about);
    if (about.length > ABOUT_MAX_LENGTH) errors.about = ABOUT_LENGTH_ERROR;
    else if (FORBIDDEN_CONTROL.test(about)) errors.about = ABOUT_CHARS_ERROR;
    return errors;
};

export const validateAvatar = (file: File): string | null => {
    if (!AVATAR_TYPES.includes(file.type)) return 'Этот формат не подходит. Выберите JPG, PNG или WebP';
    if (file.size === 0) return 'Файл пустой. Выберите другое фото';
    if (file.size > AVATAR_MAX_BYTES) return `Файл больше ${AVATAR_MAX_LABEL}. Сожмите фото или выберите другое`;
    return null;
};

// ---------- ошибки сервера ----------

const SERVER_FIELD_ERRORS: Record<string, { field: ProfileField; message: string }> = {
    'profile.phone_invalid': { field: 'phone', message: PHONE_ERROR },
    'profile.telegram_invalid': { field: 'telegram', message: TELEGRAM_ERROR },
    'profile.about_too_long': { field: 'about', message: ABOUT_LENGTH_ERROR },
    'profile.about_invalid': { field: 'about', message: ABOUT_CHARS_ERROR },
    'avatar.too_large': { field: 'avatar', message: `Файл больше ${AVATAR_MAX_LABEL}. Сожмите фото или выберите другое` },
    'avatar.invalid_format': { field: 'avatar', message: 'Этот формат не подходит. Выберите JPG, PNG или WebP' },
    'avatar.invalid_dimensions': { field: 'avatar', message: 'Каждая сторона фото — от 64 до 4096 пикселей' },
    'avatar.corrupted_image': { field: 'avatar', message: 'Файл повреждён. Выберите другое фото' },
    'avatar.animation_not_allowed': { field: 'avatar', message: 'Анимированные изображения не подходят' },
    'avatar.file_required': { field: 'avatar', message: 'Файл не дошёл до сервера. Повторите попытку' },
};

export interface DescribedError {
    field?: ProfileField;
    message: string;
    /** Повтор того же запроса может пройти: сеть, таймаут, 5xx, 429. */
    retryable: boolean;
}

export const describeError = (error: unknown): DescribedError => {
    if (axios.isAxiosError(error)) {
        const status = error.response?.status;
        const code = (error.response?.data as { code?: unknown } | undefined)?.code;
        if (typeof code === 'string' && SERVER_FIELD_ERRORS[code]) {
            return { ...SERVER_FIELD_ERRORS[code], retryable: false };
        }
        if (status === 413) return { ...SERVER_FIELD_ERRORS['avatar.too_large'], retryable: false };
        if (!error.response) {
            return { message: 'Нет связи с сервером. Проверьте подключение и повторите', retryable: true };
        }
        if (status === 429 || (status !== undefined && status >= 500)) {
            return { message: 'Сервер не ответил. Повторите попытку чуть позже', retryable: true };
        }
        return { message: 'Сервер не принял данные. Проверьте поля и повторите', retryable: false };
    }
    return { message: 'Что-то пошло не так. Повторите попытку', retryable: true };
};

// ---------- отображение ----------

export const formatPhone = (phone: string | null) => {
    if (!phone) return '';
    const match = /^(\+7|8)(\d{3})(\d{3})(\d{2})(\d{2})$/.exec(phone);
    return match ? `${match[1]} (${match[2]}) ${match[3]}-${match[4]}-${match[5]}` : phone;
};

export const toForm = (profile: Profile): ProfileForm => ({
    phone: formatPhone(profile.phone),
    telegram: profile.telegram ? `@${profile.telegram}` : '',
    about: profile.about ?? '',
});

// ---------- перенос данных из прежнего мока ----------

/** Раньше телефон, Telegram, «О себе» и фото хранились только в браузере под этим ключом. */
export const legacyProfileKey = (userId: string) => `profile_mock:${userId}`;

interface LegacyProfile {
    phone?: unknown;
    telegram?: unknown;
    about?: unknown;
    avatarUrl?: unknown;
}

const readLegacy = (userId: string): LegacyProfile | null => {
    let raw: string | null;
    try {
        raw = localStorage.getItem(legacyProfileKey(userId));
    } catch {
        return null;
    }
    if (raw === null) return null;
    try {
        const parsed: unknown = JSON.parse(raw);
        return parsed && typeof parsed === 'object' ? parsed as LegacyProfile : {};
    } catch {
        return {};
    }
};

const removeLegacy = (userId: string) => {
    try {
        localStorage.removeItem(legacyProfileKey(userId));
    } catch {
        // хранилище недоступно — повторим при следующем открытии
    }
};

const text = (value: unknown) => (typeof value === 'string' ? value.trim() : '');

const dataUrlToFile = (dataUrl: string): File | null => {
    const match = /^data:(image\/(?:jpeg|png|webp));base64,([A-Za-z0-9+/=]+)$/.exec(dataUrl);
    if (!match) return null;
    try {
        const binary = atob(match[2]);
        const bytes = new Uint8Array(binary.length);
        for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
        const extension = match[1] === 'image/jpeg' ? 'jpg' : match[1].slice('image/'.length);
        return new File([bytes], `avatar.${extension}`, { type: match[1] });
    } catch {
        return null;
    }
};

/**
 * Переносит локальные данные на сервер один раз. Сервер главнее: локальное значение заполняет
 * только пустое поле профиля и только если проходит проверку. Ключ удаляется после переноса;
 * при сетевой ошибке или 5xx остаётся, чтобы повторить при следующем открытии.
 */
const migrateLegacy = async (userId: string, profile: Profile): Promise<Profile> => {
    const legacy = readLegacy(userId);
    if (!legacy) return profile;

    let current = profile;
    const server = toForm(profile);
    const candidate: ProfileForm = { ...server };
    const fill = (field: keyof ProfileForm, value: string) => {
        if (server[field] || !value) return false;
        if (validateProfile({ phone: '', telegram: '', about: '', [field]: value })[field]) return false;
        candidate[field] = value;
        return true;
    };
    const changed = [
        fill('phone', text(legacy.phone)),
        fill('telegram', text(legacy.telegram)),
        fill('about', text(legacy.about)),
    ].some(Boolean);

    if (changed) {
        try {
            current = await updateMyProfile(candidate, profile.vk);
        } catch (error) {
            if (describeError(error).retryable) throw error;
        }
    }

    const file = !profile.avatarUpdatedAt && typeof legacy.avatarUrl === 'string' ? dataUrlToFile(legacy.avatarUrl) : null;
    if (file && !validateAvatar(file)) {
        try {
            const avatarUpdatedAt = await uploadAvatar(file);
            primeAvatar(userId, avatarUpdatedAt, file);
            current = { ...current, avatarUpdatedAt };
        } catch (error) {
            if (describeError(error).retryable) throw error;
        }
    }

    removeLegacy(userId);
    return current;
};

const inflightMigrations = new Map<string, Promise<Profile>>();

/** Загружает профиль и при первом открытии переносит данные из `profile_mock:{userId}`. */
export const loadMyProfile = async (signal?: AbortSignal): Promise<Profile> => {
    const profile = await fetchMyProfile(signal);
    const userId = profile.id;
    if (!userId || !readLegacy(userId)) return profile;

    let migration = inflightMigrations.get(userId);
    if (!migration) {
        migration = migrateLegacy(userId, profile).finally(() => inflightMigrations.delete(userId));
        inflightMigrations.set(userId, migration);
    }
    try {
        return await migration;
    } catch {
        // Перенос не удался из-за сети — показываем то, что уже есть на сервере
        return profile;
    }
};

export { DEMO_FALLBACK, DEMO_LEADERBOARD, DEMO_PROGRESS } from '../../utils/demoData';
