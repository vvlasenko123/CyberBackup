import fs from 'node:fs';
import path from 'node:path';
import { createHmac } from 'node:crypto';
import { deflateSync } from 'node:zlib';
import { expect, request as playwrightRequest, type APIRequestContext, type Page, type TestInfo } from '@playwright/test';

/**
 * CB-4: сценарии на настоящем бэкенде локального стенда (без моков). Адреса и вход суперадмина — из окружения,
 * по умолчанию — отдельный стенд `docker compose -p neo-smoke` (порты 15100/15173) и dev-значения из
 * deploy/docker-compose.dev.yml. Тестовые аккаунты создаются заново на каждый прогон (суффикс RUN в почте).
 */
export const STAND = {
    api: process.env.STAND_API_URL ?? 'http://localhost:15100',
    app: process.env.STAND_APP_URL ?? 'http://localhost:15173',
    mailpit: process.env.STAND_MAILPIT_URL ?? 'http://localhost:18025',
    superadminEmail: process.env.STAND_SUPERADMIN_EMAIL ?? 'superadmin@example.com',
    superadminPassword: process.env.STAND_SUPERADMIN_PASSWORD ?? 'admin123',
    evidenceDir: process.env.STAND_EVIDENCE_DIR ?? path.resolve(import.meta.dirname, '../../test-results/stand-evidence'),
};

/** Пароль тестовых аккаунтов этого стенда: создаётся сидом, живёт только в локальной БД прогона */
export const TEST_PASSWORD = 'Stand-Smoke-Pass-2026';
const TEMP_PASSWORD = 'Stand-Temp-Pass-2026';

export const SEED_FILE = path.resolve(import.meta.dirname, '../../test-results/stand-seed.json');

/** Проекты кроссбраузерной матрицы: у каждого свой студент, чтобы сдачи отчётов не мешали друг другу */
export const CROSS_PROJECTS = ['chromium-desktop', 'firefox-desktop', 'webkit-desktop', 'iphone-13', 'pixel-7', 'ipad-gen7'] as const;

/** ФИО студентов матрицы: бэкенд принимает в ФИО только буквы, пробел и дефис */
const CROSS_NAMES: Record<string, string> = {
    'chromium-desktop': 'Хром Десктопов', 'firefox-desktop': 'Лиса Десктопова', 'webkit-desktop': 'Сафари Десктопов',
    'iphone-13': 'Айфон Мобильный', 'pixel-7': 'Пиксель Мобильный', 'ipad-gen7': 'Айпад Планшетов',
};

export const FLAGS = { shared: 'NEO{shared_flag_ok}', lockout: 'NEO{lockout_flag}', cross: 'NEO{cross_flag_ok}' };

export type Account = { id: string; email: string; fullName: string };
export type Seed = {
    run: string;
    admin: Account;
    teacher: Account;
    student: Account;
    student2: Account;
    cross: Record<string, Account>;
    group: { id: string; name: string };
    labs: { shared: string; personal: string; lockout: string; cross: string; archive: string };
    post: { title: string };
};

export function readSeed(): Seed {
    return JSON.parse(fs.readFileSync(SEED_FILE, 'utf8')) as Seed;
}

/** Одностраничный PDF с текстом и таблицей xref: бэкенд проверяет тип по сигнатуре, просмотрщик показывает строку */
export const PDF = (() => {
    const text = 'CB-4 stand smoke: network scan report';
    const content = `BT /F1 16 Tf 40 760 Td (${text}) Tj ET`;
    const objects = [
        '<< /Type /Catalog /Pages 2 0 R >>',
        '<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
        '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>',
        `<< /Length ${content.length} >>\nstream\n${content}\nendstream`,
        '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>',
    ];
    let body = '%PDF-1.4\n';
    const offsets = objects.map((object, index) => {
        const offset = body.length;
        body += `${index + 1} 0 obj\n${object}\nendobj\n`;
        return offset;
    });
    const xref = body.length;
    body += `xref\n0 ${objects.length + 1}\n0000000000 65535 f \n${offsets.map(o => `${String(o).padStart(10, '0')} 00000 n \n`).join('')}`;
    body += `trailer\n<< /Size ${objects.length + 1} /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`;
    return Buffer.from(body, 'latin1');
})();

/** PNG 64×64 (минимум для аватара), однотонный — собирается без внешних файлов */
export function png64(): Buffer {
    const size = 64;
    const raw = Buffer.alloc((size * 3 + 1) * size);
    for (let y = 0; y < size; y++) {
        const row = y * (size * 3 + 1);
        for (let x = 0; x < size; x++) {
            raw[row + 1 + x * 3] = 40; raw[row + 2 + x * 3] = 90; raw[row + 3 + x * 3] = 200;
        }
    }
    const crcTable = Array.from({ length: 256 }, (_, n) => {
        let c = n;
        for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
        return c >>> 0;
    });
    const crc = (buf: Buffer) => {
        let c = 0xffffffff;
        for (const b of buf) c = crcTable[(c ^ b) & 0xff] ^ (c >>> 8);
        return (c ^ 0xffffffff) >>> 0;
    };
    const chunk = (type: string, data: Buffer) => {
        const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
        const td = Buffer.concat([Buffer.from(type, 'ascii'), data]);
        const c = Buffer.alloc(4); c.writeUInt32BE(crc(td));
        return Buffer.concat([len, td, c]);
    };
    const ihdr = Buffer.alloc(13);
    ihdr.writeUInt32BE(size, 0); ihdr.writeUInt32BE(size, 4); ihdr[8] = 8; ihdr[9] = 2;
    return Buffer.concat([
        Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
        chunk('IHDR', ihdr), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0)),
    ]);
}

/** Клиент API под учётной записью: вход через /public/auth/login, дальше — Bearer */
export async function apiAs(email: string, password: string): Promise<APIRequestContext> {
    const anon = await playwrightRequest.newContext({ baseURL: STAND.api });
    const response = await anon.post('/public/auth/login', { data: { email, password } });
    expect(response.status(), `вход ${email}`).toBe(200);
    const { accessToken } = await response.json() as { accessToken: string };
    await anon.dispose();
    return playwrightRequest.newContext({ baseURL: STAND.api, extraHTTPHeaders: { Authorization: `Bearer ${accessToken}` } });
}

export async function ok<T = unknown>(response: Promise<import('@playwright/test').APIResponse>, what: string): Promise<T> {
    const r = await response;
    if (!r.ok()) throw new Error(`${what}: HTTP ${r.status()} ${await r.text()}`);
    const text = await r.text();
    return (text ? JSON.parse(text) : undefined) as T;
}

/** Ключ стенда и персональный флаг по формуле backend/docs/PERSONAL_FLAGS.md */
export function personalFlag(labSecret: string, standKey: string, template = 'NEO{%s}') {
    const digest = createHmac('sha256', Buffer.from(labSecret, 'utf8')).update(standKey.trim().toLowerCase(), 'utf8').digest('hex').slice(0, 16);
    return template.replace('%s', digest);
}

/** Вход через форму, как пользователь. Ждёт главную. */
export async function login(page: Page, email: string, password = TEST_PASSWORD) {
    await page.goto('/login');
    await page.getByPlaceholder('student@urfu.ru').fill(email);
    await page.getByPlaceholder('••••••••').fill(password);
    await page.getByRole('button', { name: 'Войти' }).click();
    await expect(page).toHaveURL(/\/dashboard$/, { timeout: 20_000 });
}

export type PageGuard = { errors: string[]; csp: string[] };

/**
 * Сбор ошибок консоли, необработанных исключений и нарушений CSP (событие securitypolicyviolation).
 * Ожидаемые ответы API (4xx в сценариях ошибок) браузер пишет в консоль как «Failed to load resource» —
 * их сценарий перечисляет в allow.
 */
export async function guard(page: Page): Promise<PageGuard> {
    const state: PageGuard = { errors: [], csp: [] };
    await page.addInitScript(() => {
        document.addEventListener('securitypolicyviolation', event => {
            const list = ((window as unknown as { __csp?: string[] }).__csp ??= []);
            list.push(`${event.violatedDirective} ${event.blockedURI}`);
        });
    });
    page.on('console', message => {
        if (message.type() !== 'error') return;
        const text = message.text();
        if (/Content.Security.Policy|CSP/i.test(text)) state.csp.push(text);
        else state.errors.push(text);
    });
    page.on('pageerror', error => state.errors.push(`pageerror: ${error.message}`));
    return state;
}

export async function cspViolations(page: Page): Promise<string[]> {
    return page.evaluate(() => (window as unknown as { __csp?: string[] }).__csp ?? []).catch(() => []);
}

/** Нет горизонтальной прокрутки страницы */
export async function expectNoHorizontalScroll(page: Page, screen: string) {
    const { scrollWidth, innerWidth } = await page.evaluate(() => ({
        scrollWidth: document.documentElement.scrollWidth, innerWidth: window.innerWidth,
    }));
    expect.soft(scrollWidth, `${screen}: горизонтальная прокрутка (scrollWidth ${scrollWidth} > ${innerWidth})`).toBeLessThanOrEqual(innerWidth);
}

/** Скриншот экрана в каталог доказательств: <evidence>/<проект>/<экран>.png, плюс проверка прокрутки */
export async function shot(page: Page, testInfo: TestInfo, screen: string, options: { fullPage?: boolean } = {}) {
    await page.waitForLoadState('networkidle', { timeout: 5_000 }).catch(() => undefined);
    await expectNoHorizontalScroll(page, screen);
    const file = path.join(STAND.evidenceDir, testInfo.project.name, `${screen}.png`);
    fs.mkdirSync(path.dirname(file), { recursive: true });
    await page.screenshot({ path: file, fullPage: options.fullPage ?? true, animations: 'disabled' });
}

/** Проверка в конце теста: консоль чистая, CSP не нарушен (allow — ожидаемые ошибки сценария) */
/**
 * Firefox пишет в консоль обрыв сокета уведомлений при полной перезагрузке страницы (page.goto в сценарии) и отклоняет
 * незавершённые запросы прошлой страницы — это шум навигации теста, а не поведение приложения (DEFECTS.md, D-08).
 */
const FIREFOX_NAVIGATION_NOISE = [/was interrupted while the page was loading/, /^pageerror: Request aborted$/];

export async function expectCleanConsole(page: Page, state: PageGuard, allow: RegExp[] = []) {
    const csp = [...state.csp, ...await cspViolations(page)];
    const noise = page.context().browser()?.browserType().name() === 'firefox' ? FIREFOX_NAVIGATION_NOISE : [];
    const errors = state.errors.filter(text => ![...allow, ...noise].some(pattern => pattern.test(text)));
    expect.soft(csp, 'нарушения CSP').toEqual([]);
    expect.soft(errors, 'ошибки в консоли').toEqual([]);
}

// ---------- Сид ----------

async function createUser(admin: APIRequestContext, role: number, email: string, fullName: string): Promise<Account> {
    await ok(admin.post('/public/api/v1/user/create', { data: { email, fullName, password: TEMP_PASSWORD, role } }), `создание ${email}`);
    // Новый аккаунт обязан сменить пароль при первом входе: меняем через API, как сделал бы пользователь
    const user = await apiAs(email, TEMP_PASSWORD);
    await ok(user.post('/public/user/password/change', { data: { currentPassword: TEMP_PASSWORD, newPassword: TEST_PASSWORD } }), `смена пароля ${email}`);
    await user.dispose();
    return { id: '', email, fullName };
}

const inDays = (days: number) => new Date(Date.now() + days * 86_400_000).toISOString();

function labPayload(groupId: string, title: string, extra: Record<string, unknown>) {
    return {
        groupIds: [groupId], title,
        shortDescription: 'Сканирование портов и анализ сервисов учебного стенда',
        description: 'Найдите открытые порты на стенде, определите версии сервисов и опишите уязвимость в отчёте.',
        narrative: 'Компания попросила проверить внешний периметр перед аудитом.',
        goal: 'Научиться искать открытые сервисы и оформлять находки.',
        environmentUrl: 'https://stand.example.test/lab', credentials: 'student / student',
        difficulty: 2, block: 'Сети', maxPoints: 10, hasFlag: true, isPublished: true, sortOrder: 1,
        hints: [
            { orderNumber: 1, title: 'С чего начать', text: 'Начните с nmap -sV по всему диапазону портов.', penaltyPoints: 0 },
            { orderNumber: 2, title: 'Где флаг', text: 'Флаг лежит в баннере нестандартного сервиса.', penaltyPoints: 2 },
        ],
        deadlineAtUtc: inDays(7),
        ...extra,
    };
}

export async function seedStand(): Promise<Seed> {
    const run = Date.now().toString(36);
    const mail = (who: string) => `stand-${who}-${run}@neolab.test`;
    const root = await apiAs(STAND.superadminEmail, STAND.superadminPassword);

    const admin = await createUser(root, 2, mail('admin'), 'Админ Стендов');
    const teacher = await createUser(root, 1, mail('teacher'), 'Анна Преподавателева');
    const student = await createUser(root, 0, mail('student'), 'Иван Студентов');
    const student2 = await createUser(root, 0, mail('student2'), 'Пётр Второй');
    const cross: Record<string, Account> = {};
    for (const project of CROSS_PROJECTS) cross[project] = await createUser(root, 0, mail(project), CROSS_NAMES[project]);

    const all = await ok<{ id: string; email: string }[]>(root.get('/public/api/v1/user/get-all'), 'список пользователей');
    for (const account of [admin, teacher, student, student2, ...Object.values(cross)]) {
        account.id = all.find(user => user.email === account.email)?.id ?? '';
        expect(account.id, account.email).not.toBe('');
    }

    const adminApi = await apiAs(admin.email, TEST_PASSWORD);
    const groupName = `СТ-${run.slice(-4).toUpperCase()}`;
    const { id: groupId } = await ok<{ id: string }>(adminApi.post('/public/api/v1/admin/groups', { data: { name: groupName } }), 'группа');
    const studentIds = [student, student2, ...Object.values(cross)].map(user => user.id);
    await ok(adminApi.post(`/public/api/v1/admin/groups/${groupId}/students/bulk`, { data: { userIds: studentIds } }), 'студенты в группу');
    await ok(adminApi.post(`/public/api/v1/admin/groups/${groupId}/teachers/${teacher.id}`), 'преподаватель в группу');
    await adminApi.dispose();

    const teacherApi = await apiAs(teacher.email, TEST_PASSWORD);
    const createLab = async (title: string, extra: Record<string, unknown>) =>
        (await ok<{ id: string }>(teacherApi.post('/public/api/v1/teacher/laboratories', { data: labPayload(groupId, title, extra) }), title)).id;
    const labs = {
        shared: await createLab('Разведка сети (общий флаг)', { expectedFlag: FLAGS.shared, flagMode: 0, sortOrder: 1 }),
        personal: await createLab('Веб-уязвимости (персональный флаг)', { flagMode: 1, flagTemplate: 'NEO{%s}', sortOrder: 2 }),
        lockout: await createLab('Подбор пароля (лимит попыток)', { expectedFlag: FLAGS.lockout, flagMode: 0, sortOrder: 3 }),
        cross: await createLab('Анализ трафика (кроссбраузерная)', { expectedFlag: FLAGS.cross, flagMode: 0, sortOrder: 4 }),
        archive: await createLab('Старый период (для архива)', { expectedFlag: 'NEO{old}', flagMode: 0, sortOrder: 5 }),
    };
    const postTitle = `Стенд открыт для практики ${run}`;
    await ok(teacherApi.post('/public/api/v1/posts', {
        data: { title: postTitle, content: 'Учебный стенд доступен круглосуточно до конца семестра.', category: 0 },
    }), 'новость');
    await teacherApi.dispose();
    await root.dispose();

    const seed: Seed = { run, admin, teacher, student, student2, cross, group: { id: groupId, name: groupName }, labs, post: { title: postTitle } };
    fs.mkdirSync(path.dirname(SEED_FILE), { recursive: true });
    fs.writeFileSync(SEED_FILE, JSON.stringify(seed, null, 2));
    return seed;
}
