// CB-12, полный профиль: студенты (вход, список, открытие работы, сдача флага, отправка отчёта, просмотр своего
// отчёта) и преподаватели (очередь отчётов, открытие, проверка с возвратом на доработку, ведомость).
// Студент держит сессию LOAD_SESSION_ITERATIONS итераций, потом входит заново. Между шагами — «раздумье» 0.5–2 с.
// Ожидаемые бизнес-ответы не считаются ошибками: 409 у отчёта (прошлая версия ещё на проверке), 429 у флага (лимит)
import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter, Trend } from 'k6/metrics';
import {
    API, FLAG, REPORT_PDF, STUDENTS, TEACHER_EMAIL, assertSafeTarget, items, jsonHeaders, login, pick, studentEmail,
} from './lib.js';

const PEAK_STUDENTS = Number(__ENV.LOAD_PEAK_STUDENTS || 40);
const TEACHERS = Number(__ENV.LOAD_TEACHERS || 3);
const DURATION = __ENV.LOAD_DURATION || '4m';
const SESSION_ITERATIONS = Number(__ENV.LOAD_SESSION_ITERATIONS || 10);
const THINK = Number(__ENV.LOAD_THINK_SECONDS || 1);

const reportsUploaded = new Counter('cyber_reports_uploaded');
const reportsReviewed = new Counter('cyber_reports_reviewed');
const flagResult = new Counter('cyber_flag_responses');
const loginDuration = new Trend('cyber_login_duration', true);

const uploadExpected = http.expectedStatuses({ min: 200, max: 299 }, 409);
const flagExpected = http.expectedStatuses({ min: 200, max: 299 }, 429);
const reviewExpected = http.expectedStatuses({ min: 200, max: 299 }, 409);

export const options = {
    scenarios: {
        students: {
            executor: 'ramping-vus',
            exec: 'student',
            startVUs: 0,
            stages: [
                { duration: '30s', target: Math.ceil(PEAK_STUDENTS / 2) },
                { duration: '30s', target: PEAK_STUDENTS },
                { duration: DURATION, target: PEAK_STUDENTS },
                { duration: '20s', target: 0 },
            ],
            gracefulRampDown: '10s',
        },
        teachers: {
            executor: 'constant-vus',
            exec: 'teacher',
            vus: TEACHERS,
            duration: `${parseDuration(DURATION) + 80}s`,
        },
    },
    thresholds: {
        http_req_failed: [`rate<${__ENV.LOAD_MAX_ERROR_RATE || 0.01}`],
        'http_req_duration{name:GET /laboratories}': ['p(95)<500'],
        'http_req_duration{name:GET /laboratories/{id}}': ['p(95)<500'],
        'http_req_duration{name:POST /laboratories/{id}/flag}': ['p(95)<800'],
        'http_req_duration{name:POST /laboratories/{id}/reports}': ['p(95)<1500'],
        'http_req_duration{name:GET /teacher/gradebook}': ['p(95)<800'],
        'http_req_duration{name:GET /teacher/reports}': ['p(95)<800'],
        cyber_login_duration: ['p(95)<2000'],
        checks: ['rate>0.98'],
    },
    summaryTrendStats: ['avg', 'min', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

function parseDuration(value) {
    const match = /^(\d+)(s|m)$/.exec(value);
    if (!match) return 240;
    return Number(match[1]) * (match[2] === 'm' ? 60 : 1);
}

export function setup() {
    assertSafeTarget();
    return {};
}

const session = { token: null, labs: [] };

export function student() {
    if (!session.token || __ITER % SESSION_ITERATIONS === 0) {
        const started = Date.now();
        session.token = login(studentEmail((__VU - 1) % STUDENTS));
        loginDuration.add(Date.now() - started);
        if (!session.token) {
            sleep(THINK);
            return;
        }
    }
    const token = session.token;

    const list = http.get(`${API}/api/v1/laboratories?page=1&pageSize=20`, jsonHeaders(token, { name: 'GET /laboratories' }));
    check(list, { 'список 200': r => r.status === 200 });
    session.labs = items(list).map(lab => lab.id || lab.laboratoryId).filter(Boolean);
    if (session.labs.length === 0) return;
    sleep(THINK * (0.5 + Math.random()));

    const labId = pick(session.labs);
    const details = http.get(`${API}/api/v1/laboratories/${labId}`, jsonHeaders(token, { name: 'GET /laboratories/{id}' }));
    check(details, { 'работа 200': r => r.status === 200 });
    sleep(THINK * (0.5 + Math.random()));

    const flag = Math.random() < 0.8 ? FLAG : `NEO{wrong-${__VU}-${__ITER}}`;
    const flagResponse = http.post(`${API}/api/v1/laboratories/${labId}/flag`, JSON.stringify({ flag }), {
        ...jsonHeaders(token, { name: 'POST /laboratories/{id}/flag' }),
        responseCallback: flagExpected,
    });
    check(flagResponse, { 'флаг 200/429': r => r.status === 200 || r.status === 429 });
    flagResult.add(1, { status: String(flagResponse.status) });
    sleep(THINK * (0.5 + Math.random()));

    if (__ITER % 2 === 0) {
        const upload = http.post(`${API}/api/v1/laboratories/${labId}/reports`, {
            file: http.file(REPORT_PDF, `report-${__VU}-${__ITER}.pdf`, 'application/pdf'),
        }, {
            headers: { Authorization: `Bearer ${token}` },
            tags: { name: 'POST /laboratories/{id}/reports' },
            responseCallback: uploadExpected,
        });
        check(upload, { 'отчёт 200/409': r => r.status === 200 || r.status === 409 });
        if (upload.status === 200) reportsUploaded.add(1);
        sleep(THINK * (0.5 + Math.random()));
    }

    const mine = http.get(`${API}/api/v1/laboratories/${labId}/reports/my`, {
        ...jsonHeaders(token, { name: 'GET /laboratories/{id}/reports/my' }),
        responseCallback: http.expectedStatuses(200, 404),
    });
    check(mine, { 'мой отчёт 200/404': r => r.status === 200 || r.status === 404 });
    sleep(THINK * (1 + Math.random()));
}

const teacherSession = { token: null };

export function teacher() {
    if (!teacherSession.token || __ITER % 30 === 0) {
        const started = Date.now();
        teacherSession.token = login(TEACHER_EMAIL);
        loginDuration.add(Date.now() - started);
        if (!teacherSession.token) {
            sleep(THINK);
            return;
        }
    }
    const token = teacherSession.token;

    const queue = http.get(`${API}/api/v1/teacher/reports?status=1&page=1&pageSize=20`,
        jsonHeaders(token, { name: 'GET /teacher/reports' }));
    check(queue, { 'очередь 200': r => r.status === 200 });
    const reports = items(queue);
    sleep(THINK * (0.5 + Math.random()));

    if (reports.length > 0) {
        const report = pick(reports);
        const reportId = report.reportId || report.id;
        const detail = http.get(`${API}/api/v1/teacher/reports/${reportId}`,
            jsonHeaders(token, { name: 'GET /teacher/reports/{id}' }));
        check(detail, { 'отчёт 200': r => r.status === 200 });
        sleep(THINK * (1 + Math.random()));

        // Возврат на доработку с разрешением пересдачи: студент снова может отправить отчёт
        const review = http.post(`${API}/api/v1/teacher/reports/${reportId}/review`, JSON.stringify({
            status: 3, comment: 'Нагрузочный тест: доработайте отчёт', allowResubmit: true,
        }), { ...jsonHeaders(token, { name: 'POST /teacher/reports/{id}/review' }), responseCallback: reviewExpected });
        check(review, { 'проверка 200/409': r => r.status === 200 || r.status === 409 });
        if (review.status === 200) reportsReviewed.add(1);
        sleep(THINK * (0.5 + Math.random()));
    }

    const gradebook = http.get(`${API}/api/v1/teacher/gradebook?page=1&pageSize=20`,
        jsonHeaders(token, { name: 'GET /teacher/gradebook' }));
    check(gradebook, { 'ведомость 200': r => r.status === 200 });
    sleep(THINK * (1 + Math.random()));
}
