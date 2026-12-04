// CB-12: тестовые данные для нагрузки через API: преподаватель, LOAD_STUDENTS студентов, группа LOAD-01
// и LOAD_LABS опубликованных работ с флагом. Повторный запуск ничего не дублирует.
// Только локальный или тестовый стенд (assertSafeTarget). Суперадмин — dev-значения docker-compose.dev.yml
import http from 'k6/http';
import { check, fail } from 'k6';
import {
    API, FLAG, GROUP_NAME, LAB_PREFIX, LABS, PASSWORD, STUDENTS, TEACHER_EMAIL,
    assertSafeTarget, items, jsonHeaders, login, studentEmail,
} from './lib.js';

export const options = {
    vus: 1,
    iterations: 1,
    thresholds: { checks: ['rate==1'] },
};

// ФИО допускает только буквы: номер студента записывается буквами (А, Б, …, БА)
function letters(index) {
    const alphabet = 'АБВГДЕЖЗИКЛМНОПРСТУФХЦЧШЭЮЯ';
    let value = index;
    let result = '';
    do {
        result = alphabet[value % alphabet.length] + result;
        value = Math.floor(value / alphabet.length);
    } while (value > 0);
    return result;
}

function ensureUser(admin, email, fullName, role) {
    const response = http.post(`${API}/api/v1/user/create`,
        JSON.stringify({ email, fullName, password: PASSWORD, role }),
        { ...jsonHeaders(admin), responseCallback: http.expectedStatuses(200, 201, 409) });
    check(response, { [`пользователь ${email}: создан или уже есть`]: r => r.status === 200 || r.status === 201 || r.status === 409 });
}

export default function () {
    assertSafeTarget();
    const admin = login(__ENV.SUPERADMIN_EMAIL || 'superadmin@example.com', __ENV.SUPERADMIN_PASSWORD || 'admin123');
    if (!admin) fail('Суперадмин не вошёл: проверьте SUPERADMIN_EMAIL и SUPERADMIN_PASSWORD');

    ensureUser(admin, TEACHER_EMAIL, 'Нагрузочный Преподаватель', 1);
    for (let i = 0; i < STUDENTS; i += 1) {
        ensureUser(admin, studentEmail(i), `Студент Нагрузочный ${letters(i)}`, 0);
    }

    const users = http.get(`${API}/api/v1/user/get-all`, jsonHeaders(admin)).json();
    const byEmail = {};
    for (const user of users) byEmail[String(user.email).toLowerCase()] = user.id;
    const teacherId = byEmail[TEACHER_EMAIL];
    const studentIds = [];
    for (let i = 0; i < STUDENTS; i += 1) studentIds.push(byEmail[studentEmail(i)]);
    if (!teacherId || studentIds.some(id => !id)) fail('Не все тестовые пользователи найдены');

    let group = items(http.get(`${API}/api/v1/admin/groups`, jsonHeaders(admin))).find(g => g.name === GROUP_NAME);
    if (!group) {
        const created = http.post(`${API}/api/v1/admin/groups`, JSON.stringify({ name: GROUP_NAME }), jsonHeaders(admin));
        check(created, { 'группа создана': r => r.status === 200 });
        group = { id: created.json('id') };
    }

    check(http.post(`${API}/api/v1/admin/groups/${group.id}/students/bulk`,
        JSON.stringify({ userIds: studentIds }), jsonHeaders(admin)), { 'студенты в группе': r => r.status < 300 });
    check(http.post(`${API}/api/v1/admin/groups/${group.id}/teachers/bulk`,
        JSON.stringify({ userIds: [teacherId] }), jsonHeaders(admin)), { 'преподаватель в группе': r => r.status < 300 });

    const teacher = login(TEACHER_EMAIL);
    if (!teacher) fail('Преподаватель не вошёл');
    const existing = items(http.get(`${API}/api/v1/teacher/laboratories?page=1&pageSize=100`, jsonHeaders(teacher)))
        .filter(lab => String(lab.title).startsWith(LAB_PREFIX)).length;
    for (let i = existing; i < LABS; i += 1) {
        const body = {
            groupIds: [group.id],
            title: `${LAB_PREFIX} ${String(i + 1).padStart(2, '0')}`,
            shortDescription: 'Работа для нагрузочного теста',
            description: 'Условие работы для нагрузочного теста. '.repeat(20),
            narrative: 'Легенда',
            goal: 'Найти флаг и сдать отчёт',
            difficulty: 1 + (i % 3),
            block: 'Нагрузка',
            maxPoints: 10,
            hasFlag: true,
            expectedFlag: FLAG,
            flagMode: 0,
            isPublished: true,
            sortOrder: i,
            hints: [{ orderNumber: 1, title: 'Подсказка', text: 'Смотрите внимательно', penaltyPoints: 1 }],
        };
        check(http.post(`${API}/api/v1/teacher/laboratories`, JSON.stringify(body), jsonHeaders(teacher)),
            { 'работа создана': r => r.status === 200 });
    }

    console.log(`seed: group ${GROUP_NAME}, ${STUDENTS} students, ${LABS} labs, teacher ${TEACHER_EMAIL}`);
}
