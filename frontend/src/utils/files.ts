import axiosInstance from './axiosInstance';

/** Формат, который умеет показывать встроенный просмотрщик. */
export type PreviewKind = 'pdf' | 'docx' | 'image';

const IMAGE_TYPES: Record<string, string> = { jpg: 'image/jpeg', jpeg: 'image/jpeg', png: 'image/png', gif: 'image/gif' };

export const PDF_TYPE = 'application/pdf';
export const DOCX_TYPE = 'application/vnd.openxmlformats-officedocument.wordprocessingml.document';

export function fileExtension(name: string): string {
    const dot = name.lastIndexOf('.');
    return dot >= 0 && dot < name.length - 1 ? name.slice(dot + 1).toLowerCase() : '';
}

/** Вид предпросмотра по имени (сервер хранит канонический тип, но старые записи могли прийти с типом клиента). */
export function previewKindOf(name: string): PreviewKind | null {
    const extension = fileExtension(name);
    if (extension === 'pdf') return 'pdf';
    if (extension === 'docx') return 'docx';
    return IMAGE_TYPES[extension] ? 'image' : null;
}

/** MIME-тип для blob предпросмотра: браузер показывает PDF и картинки только с правильным типом. */
export function blobTypeOf(name: string): string {
    const extension = fileExtension(name);
    if (extension === 'pdf') return PDF_TYPE;
    if (extension === 'docx') return DOCX_TYPE;
    return IMAGE_TYPES[extension] ?? 'application/octet-stream';
}

const sizeFormat = new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 1 });

/** Размер файла по-русски: «512 Б», «12,3 КБ», «1,5 МБ». */
export function formatFileSize(bytes: number): string {
    if (bytes < 1024) return `${sizeFormat.format(bytes)} Б`;
    if (bytes < 1024 * 1024) return `${sizeFormat.format(bytes / 1024)} КБ`;
    return `${sizeFormat.format(bytes / (1024 * 1024))} МБ`;
}

/**
 * Скачать защищённый файл: запрос идёт с авторизацией, файл сохраняется под исходным именем.
 * Ошибка пробрасывается вызывающему коду — он показывает её в контексте экрана.
 */
export async function downloadProtectedFile(url: string, filename: string, signal?: AbortSignal): Promise<void> {
    // arraybuffer, а не blob: тело ошибки можно разобрать синхронно и показать код сервера
    const response = await axiosInstance.get<ArrayBuffer>(url, { responseType: 'arraybuffer', signal });
    const blob = new Blob([response.data], { type: blobTypeOf(filename) });
    const blobUrl = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = blobUrl;
    link.download = filename || 'file';
    link.rel = 'noopener';
    document.body.appendChild(link);
    link.click();
    link.remove();
    // Safari начинает сохранение асинхронно — освобождаем ссылку чуть позже
    window.setTimeout(() => URL.revokeObjectURL(blobUrl), 1000);
}
