import axiosInstance from '../../utils/axiosInstance';

/** Перенос работ в новый период, архив и удаление (CB-21). */
const BASE = '/public/api/v1/teacher/laboratories';

/** Секрет персонального флага при копировании: 0 — новый (по умолчанию), 1 — тот же. */
export const FLAG_SECRET = { regenerate: 0, keep: 1 } as const;
export type FlagSecretMode = typeof FLAG_SECRET[keyof typeof FLAG_SECRET];

/** Ограничения сервера (LaboratoryLifecycleService) — проверяются и на клиенте. */
export const COPY_LIMITS = {
    maxShiftDays: 3650,
    maxPeriodLabel: 50,
    maxTitle: 255,
    maxBulk: 100,
} as const;

export type CopySettings = {
    /** Пусто — работа видна всем группам автора. */
    groupIds: string[];
    /** Новый срок (ISO) — либо сдвиг, либо ничего (без срока). */
    deadlineAtUtc?: string | null;
    shiftDays?: number | null;
    periodLabel?: string | null;
    publish: boolean;
    flagSecret: FlagSecretMode;
};

export type CopyLaboratoryPayload = CopySettings & { title?: string | null };
export type BulkCopyPayload = CopySettings & { laboratoryIds: string[] };

export type CopyLaboratoryResult = {
    id: string;
    sourceLaboratoryId: string;
    title: string;
    isPublished: boolean;
    deadlineAtUtc: string | null;
};

export type BulkCopyItem = {
    sourceLaboratoryId: string;
    sourceTitle: string | null;
    isCopied: boolean;
    laboratoryId: string | null;
    title: string | null;
    deadlineAtUtc: string | null;
    errorCode: string | null;
    errorMessage: string | null;
};

export type BulkCopyResult = {
    copied: number;
    failed: number;
    isPublished: boolean;
    items: BulkCopyItem[];
};

export type ArchiveResult = { id: string; isArchived: boolean; archivedAtUtc: string | null };
export type DeleteResult = { result: 'deleted' | 'archived'; archivedAtUtc: string | null };

/**
 * Ключ повтора для Idempotency-Key: A–Z, a–z, 0–9 и «-», не длиннее 64 символов.
 * crypto.randomUUID есть только в защищённом контексте, поэтому запасной путь — getRandomValues.
 */
export function newIdempotencyKey(): string {
    if (typeof crypto.randomUUID === 'function') return crypto.randomUUID();
    const bytes = crypto.getRandomValues(new Uint8Array(16));
    return Array.from(bytes, byte => byte.toString(16).padStart(2, '0')).join('');
}

const idempotency = (key: string) => ({ 'Idempotency-Key': key });

export async function copyLaboratory(laboratoryId: string, payload: CopyLaboratoryPayload, key: string, signal?: AbortSignal) {
    const { data } = await axiosInstance.post<CopyLaboratoryResult>(
        `${BASE}/${encodeURIComponent(laboratoryId)}/copy`, payload, { headers: idempotency(key), signal });
    return data;
}

export async function bulkCopyLaboratories(payload: BulkCopyPayload, key: string, signal?: AbortSignal) {
    const { data } = await axiosInstance.post<BulkCopyResult>(`${BASE}/copy`, payload, { headers: idempotency(key), signal });
    return data;
}

export async function archiveLaboratory(laboratoryId: string, signal?: AbortSignal) {
    const { data } = await axiosInstance.post<ArchiveResult>(`${BASE}/${encodeURIComponent(laboratoryId)}/archive`, null, { signal });
    return data;
}

export async function unarchiveLaboratory(laboratoryId: string, signal?: AbortSignal) {
    const { data } = await axiosInstance.post<ArchiveResult>(`${BASE}/${encodeURIComponent(laboratoryId)}/unarchive`, null, { signal });
    return data;
}

/** Без сдач и попыток работа удаляется, иначе уходит в архив (result: "archived"). */
export async function deleteLaboratory(laboratoryId: string, signal?: AbortSignal) {
    const { data } = await axiosInstance.delete<DeleteResult>(`${BASE}/${encodeURIComponent(laboratoryId)}`, { signal });
    return data;
}
