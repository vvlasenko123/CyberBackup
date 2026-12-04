// CB-12, сценарий 2: преподаватель открывает ведомость (GET /teacher/gradebook) — первая страница и поиск.
// Интенсивность: LOAD_RATE запросов/с на LOAD_DURATION
import http from 'k6/http';
import { check, fail } from 'k6';
import { API, TEACHER_EMAIL, assertSafeTarget, jsonHeaders, login, thresholds } from './lib.js';

const RATE = Number(__ENV.LOAD_RATE || 20);

export const options = {
    scenarios: {
        teacher_gradebook: {
            executor: 'constant-arrival-rate',
            rate: RATE,
            timeUnit: '1s',
            duration: __ENV.LOAD_DURATION || '2m',
            preAllocatedVUs: Number(__ENV.LOAD_VUS || 30),
            maxVUs: Number(__ENV.LOAD_MAX_VUS || 150),
        },
    },
    thresholds: { ...thresholds(500), 'http_req_duration{name:GET /teacher/gradebook}': [`p(95)<${__ENV.LOAD_P95_MS || 500}`] },
    summaryTrendStats: ['avg', 'min', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

export function setup() {
    assertSafeTarget();
    const token = login(TEACHER_EMAIL);
    if (!token) fail('Тестовый преподаватель не вошёл: сначала запустите seed.js');
    return { token };
}

export default function (data) {
    const search = __ITER % 4 === 3 ? '&search=%D0%A1%D1%82%D1%83%D0%B4%D0%B5%D0%BD%D1%82' : '';
    const response = http.get(`${API}/api/v1/teacher/gradebook?page=1&pageSize=20${search}`,
        jsonHeaders(data.token, { name: 'GET /teacher/gradebook' }));
    check(response, { 'ведомость 200': r => r.status === 200 });
}
