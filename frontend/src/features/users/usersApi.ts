import axiosInstance from '../../utils/axiosInstance';
import { UPLOAD_TIMEOUT_MS } from '../../utils/apiError';
import { csvCell } from '../../pages/UsersPage/printCredentials';

/** Пользователи и мастер импорта (макеты m07, m08). */

export type RoleFilter = 'all' | 'student' | 'teacher' | 'admin';
export const ROLE_FILTERS: RoleFilter[] = ['all', 'student', 'teacher', 'admin'];

export interface UserRow {
    id: string;
    fullName: string;
    email: string;
    role: number; // 0 студент, 1 преподаватель, 2 администратор, 3 суперадмин
    isActive: boolean;
    mustChangePassword: boolean;
    groupNames: string[];
}

export interface RoleCounts { student: number; teacher: number; admin: number }

export interface UsersListPage {
    items: UserRow[];
    totalCount: number;
    roleCounts: RoleCounts;
}

export interface UsersQuery {
    page: number;
    pageSize: number;
    role: RoleFilter;
    groupId: string;
    search: string;
}

export async function fetchUsers(query: UsersQuery, signal?: AbortSignal): Promise<UsersListPage> {
    const response = await axiosInstance.get<UsersListPage>('/public/api/v1/user/get-all', {
        params: {
            page: query.page,
            pageSize: query.pageSize,
            ...(query.role !== 'all' ? { role: query.role } : {}),
            ...(query.groupId ? { groupId: query.groupId } : {}),
            ...(query.search ? { search: query.search } : {}),
        },
        signal,
    });
    return {
        ...response.data,
        items: response.data.items.map(item => ({ ...item, groupNames: item.groupNames ?? [] })),
        roleCounts: response.data.roleCounts ?? { student: 0, teacher: 0, admin: 0 },
    };
}

export type PreviewStatus = 'ready' | 'invalid' | 'duplicate' | 'taken';

export interface PreviewRow {
    row: number;
    personalNumber: string;
    fullName: string;
    email: string;
    status: PreviewStatus;
    message: string | null;
    takenBy: string | null;
}

export interface ImportPreview { rows: PreviewRow[]; ready: number; skipped: number }

export interface ImportResultRow {
    fullName: string;
    email: string;
    password?: string;
    success: boolean;
    error?: { code: string; message: string };
}

const multipart = { headers: { 'Content-Type': 'multipart/form-data' }, timeout: UPLOAD_TIMEOUT_MS };

/** Разбор и проверка файла без записи: ни учётных записей, ни паролей, ни писем. */
export async function previewImport(file: File): Promise<ImportPreview> {
    const form = new FormData();
    form.append('file', file);
    return (await axiosInstance.post<ImportPreview>('/public/api/v1/user/bulk-import/preview', form, multipart)).data;
}

/** Создание после подтверждения: строки с ошибками сервер пропускает сам. */
export async function runImport(file: File, groupId: string): Promise<ImportResultRow[]> {
    const form = new FormData();
    form.append('file', file);
    if (groupId) form.append('groupId', groupId);
    return (await axiosInstance.post<{ imported: ImportResultRow[] }>('/public/api/v1/user/bulk-import', form, multipart)).data.imported;
}

/** CSV для Excel: точка с запятой, BOM, формулы в ячейках обезврежены (csvCell). */
export function credentialsCsv(rows: ImportResultRow[]): string {
    const lines = rows
        .filter(row => row.success && row.password)
        .map(row => [row.fullName, row.email, row.password ?? ''].map(csvCell).join(';'));
    return ['"ФИО";"Почта";"Временный пароль"', ...lines].join('\r\n');
}

export function downloadText(text: string, filename: string) {
    const blob = new Blob(['﻿' + text], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = filename;
    link.click();
    URL.revokeObjectURL(url);
}
