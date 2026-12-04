// CB-12: общие настройки и запросы сценариев k6. Все параметры — через переменные окружения (-e NAME=value).
import http from 'k6/http';
import { check, fail } from 'k6';

export const BASE_URL = (__ENV.BASE_URL || 'http://backend:8080').replace(/\/$/, '');
export const API = `${BASE_URL}/public`;
export const PASSWORD = __ENV.LOAD_PASSWORD || 'Load-test-pass-2026';
export const STUDENTS = Number(__ENV.LOAD_STUDENTS || 60);
export const LABS = Number(__ENV.LOAD_LABS || 6);
export const GROUP_NAME = __ENV.LOAD_GROUP || 'LOAD-01';
export const LAB_PREFIX = 'Нагрузка';
export const FLAG = 'NEO{load-test}';
export const TEACHER_EMAIL = 'load-teacher@load.test';

export function studentEmail(index) {
    return `load-student-${String(index + 1).padStart(3, '0')}@load.test`;
}

// Нагрузку дают только на локальный или тестовый стенд: адрес продакшена здесь не пройдёт без явного флага
export function assertSafeTarget() {
    const host = BASE_URL.replace(/^https?:\/\//, '').split(/[/:]/)[0];
    const safe = ['localhost', '127.0.0.1', 'backend', 'host.docker.internal'].includes(host)
        || /(^|[.-])(dev|test|staging|load)([.-]|$)/.test(host);
    if (!safe && __ENV.LOAD_ALLOW_REMOTE !== 'yes') {
        fail(`Цель ${host} не похожа на локальный или тестовый стенд. Для учебного стенда задайте LOAD_ALLOW_REMOTE=yes`);
    }
}

export function jsonHeaders(token, tags = {}) {
    const headers = { 'Content-Type': 'application/json' };
    if (token) headers.Authorization = `Bearer ${token}`;
    return { headers, tags };
}

export function login(email, password = PASSWORD) {
    const response = http.post(`${API}/auth/login`, JSON.stringify({ email, password }),
        jsonHeaders(null, { name: 'POST /auth/login' }));
    const ok = check(response, { 'вход 200': r => r.status === 200 });
    if (!ok) return null;
    return response.json('accessToken');
}

/** Элементы страницы списка: { items: [...] } или массив */
export function items(response) {
    if (response.status !== 200) return [];
    const body = response.json();
    if (Array.isArray(body)) return body;
    return body.items || body.Items || [];
}

export function pick(array) {
    return array[Math.floor(Math.random() * array.length)];
}

/** Минимальный валидный PDF (~1 КБ) для тестового отчёта */
export const REPORT_PDF = `%PDF-1.4
1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj
2 0 obj << /Type /Pages /Kids [3 0 R] /Count 1 >> endobj
3 0 obj << /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R >> endobj
4 0 obj << /Length 44 >> stream
BT /F1 12 Tf 72 770 Td (Load test report) Tj ET
endstream endobj
trailer << /Root 1 0 R >>
%%EOF
${'%'.repeat(800)}
`;

/** Пороги: p95 и доля ошибок; значения переопределяются окружением */
export function thresholds(p95Ms) {
    return {
        http_req_failed: [`rate<${__ENV.LOAD_MAX_ERROR_RATE || 0.01}`],
        http_req_duration: [`p(95)<${__ENV.LOAD_P95_MS || p95Ms}`],
        checks: ['rate>0.99'],
    };
}
