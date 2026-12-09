import axiosInstance from '../../utils/axiosInstance';
import { UPLOAD_TIMEOUT_MS } from '../../utils/apiError';
import { fileExtension, formatFileSize } from '../../utils/files';

/** Методичка к работе (встреча 04.12.2026): один необязательный PDF или DOCX, читается по правам самой работы. */
export type LabManual = { id: string; fileName: string; contentType: string; sizeBytes: number; uploadedAtUtc?: string };

/** Тот же предел, что на сервере (LaboratoryManualService.MaxFileSizeBytes). */
export const MANUAL_MAX_BYTES = 20 * 1024 * 1024;
export const MANUAL_ACCEPT = '.pdf,.docx,application/pdf,application/vnd.openxmlformats-officedocument.wordprocessingml.document';
const ALLOWED = new Set(['pdf', 'docx']);

export const MANUAL_TEXT = {
    title: 'Методичка',
    note: 'Пояснения и скриншоты от преподавателя. PDF открывается прямо в браузере.',
    tooLarge: `Файл больше ${formatFileSize(MANUAL_MAX_BYTES)}. Сожмите скриншоты или разделите методичку`,
    wrongType: 'Методичка — файл PDF или DOCX',
    empty: 'Файл пустой — выберите другой',
} as const;

export const studentManualUrl = (labId: string) => `/public/api/v1/laboratories/${labId}/manual`;
export const teacherManualUrl = (labId: string) => `/public/api/v1/teacher/laboratories/${labId}/manual`;

/** Проверка до отправки: та же, что на сервере, кроме содержимого — его сервер проверяет по сигнатуре. */
export function manualFileError(file: File): string | null {
    if (!ALLOWED.has(fileExtension(file.name))) return MANUAL_TEXT.wrongType;
    if (file.size === 0) return MANUAL_TEXT.empty;
    if (file.size > MANUAL_MAX_BYTES) return MANUAL_TEXT.tooLarge;
    return null;
}

/** Изменение методички в мастере: оставить, заменить новым файлом или убрать. Файл в черновик не попадает. */
export type ManualChange = { kind: 'keep' } | { kind: 'replace'; file: File } | { kind: 'remove' };
export const KEEP_MANUAL: ManualChange = { kind: 'keep' };

/** Применить изменение методички после сохранения текста работы. */
export async function applyManualChange(labId: string, change: ManualChange): Promise<void> {
    if (change.kind === 'replace') {
        const form = new FormData();
        // Два аргумента: с третьим (имя) запрос зависает в тестах (undici + MSW); имя берётся из File
        form.append('file', change.file);
        await axiosInstance.put(teacherManualUrl(labId), form, { headers: { 'Content-Type': 'multipart/form-data' }, timeout: UPLOAD_TIMEOUT_MS });
    } else if (change.kind === 'remove') {
        await axiosInstance.delete(teacherManualUrl(labId));
    }
}
