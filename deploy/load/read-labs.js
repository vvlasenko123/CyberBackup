// CB-12, сценарий 1: студенты читают список работ (GET /laboratories). Токены берутся один раз в setup():
// вход дорогой (bcrypt), его меряет full-profile.js. Интенсивность: LOAD_RATE запросов/с на LOAD_DURATION
import http from 'k6/http';
import { check, fail } from 'k6';
import { API, STUDENTS, assertSafeTarget, jsonHeaders, login, studentEmail, thresholds } from './lib.js';

const RATE = Number(__ENV.LOAD_RATE || 50);

export const options = {
    scenarios: {
        student_labs: {
            executor: 'constant-arrival-rate',
            rate: RATE,
            timeUnit: '1s',
            duration: __ENV.LOAD_DURATION || '2m',
            preAllocatedVUs: Number(__ENV.LOAD_VUS || 50),
            maxVUs: Number(__ENV.LOAD_MAX_VUS || 200),
        },
    },
    thresholds: { ...thresholds(300), 'http_req_duration{name:GET /laboratories}': [`p(95)<${__ENV.LOAD_P95_MS || 300}`] },
    summaryTrendStats: ['avg', 'min', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

export function setup() {
    assertSafeTarget();
    const tokens = [];
    for (let i = 0; i < Math.min(STUDENTS, 30); i += 1) {
        const token = login(studentEmail(i));
        if (token) tokens.push(token);
    }
    if (tokens.length === 0) fail('Ни один тестовый студент не вошёл: сначала запустите seed.js');
    return { tokens };
}

export default function (data) {
    const token = data.tokens[(__VU + __ITER) % data.tokens.length];
    const response = http.get(`${API}/api/v1/laboratories?page=1&pageSize=20`,
        jsonHeaders(token, { name: 'GET /laboratories' }));
    check(response, { 'список работ 200': r => r.status === 200 });
}
