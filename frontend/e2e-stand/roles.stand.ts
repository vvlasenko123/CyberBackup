import { expect, test, type Page } from '@playwright/test';
import {
    apiAs, expectCleanConsole, FLAGS, guard, login, ok, PDF, personalFlag, png64, readSeed, shot, STAND, TEST_PASSWORD, type Seed,
} from './support/stand';

/**
 * CB-4: ролевые сценарии на настоящем бэкенде (проект roles-chromium, Chromium 1440×900). Тесты идут по порядку:
 * отчёт студента проверяет преподаватель, флаг первого студента сдаёт второй, и т. д.
 */
// Тесты одного файла идут по порядку в одном воркере (fullyParallel: false); упавший не отменяет остальные

let seed: Seed;
test.beforeAll(() => { seed = readSeed(); });

/** Ответ API, который сценарий ждёт как часть проверки (неверный флаг, блокировка) — браузер пишет его в консоль */
const EXPECTED_API_ERRORS = [/Failed to load resource: the server responded with a status of (400|404|429)/];

async function student(page: Page, who: 'student' | 'student2' = 'student') {
    await login(page, seed[who].email);
}

test('student: news feed, labs with deadlines, lab card and hint with confirmation', async ({ page }, info) => {
    const console = await guard(page);
    await student(page);
    await expect(page.getByText(seed.post.title)).toBeVisible();
    await shot(page, info, '01-student-dashboard');

    await page.getByRole('navigation').getByRole('button', { name: 'Лабораторные' }).click();
    const card = page.getByRole('link', { name: /Разведка сети \(общий флаг\)/ });
    await expect(card).toBeVisible();
    await expect(card.locator('time')).toContainText(/до \d+ дек/);
    await shot(page, info, '02-student-labs');

    await card.click();
    await expect(page.getByRole('heading', { name: 'Разведка сети (общий флаг)' })).toBeVisible();
    // Бесплатная подсказка открывается сразу, платная — через подтверждение со штрафом
    await page.getByRole('button', { name: 'Открыть подсказку #1' }).click();
    await expect(page.getByText('Начните с nmap -sV по всему диапазону портов.')).toBeVisible();
    await page.getByRole('button', { name: 'Открыть подсказку #2' }).click();
    const dialog = page.getByRole('alertdialog', { name: 'Открыть подсказку?' });
    await expect(dialog).toContainText('снимет 2 балла');
    await shot(page, info, '03-student-hint-confirm', { fullPage: false });
    await dialog.getByRole('button', { name: /Открыть за/ }).click();
    await expect(page.getByText('Флаг лежит в баннере нестандартного сервиса.')).toBeVisible();
    await shot(page, info, '04-student-lab-card');
    await expectCleanConsole(page, console);
});

test('student: wrong flags until the lock, counter on screen, then the right flag', async ({ page }, info) => {
    const console = await guard(page);
    await student(page);
    await page.goto(`/labs/${seed.labs.lockout}`);
    const input = page.getByRole('textbox', { name: 'Флаг' });
    const submit = page.getByRole('button', { name: 'Сдать флаг' });
    await expect(page.getByText('Попыток осталось: 10 из 10')).toBeVisible();
    for (let attempt = 1; attempt <= 10; attempt++) {
        await input.fill(`NEO{wrong_${attempt}}`);
        await submit.click();
        if (attempt < 10) await expect(page.getByText(`Попыток осталось: ${10 - attempt} из 10`)).toBeVisible();
    }
    await expect(page.getByText('Попытки закончились').first()).toBeVisible();
    await expect(page.getByText(/Сдача откроется через/)).toBeVisible();
    await shot(page, info, '05-student-flag-locked');

    // Блокировка переживает перезагрузку страницы: состояние приходит с сервера
    await page.reload();
    await expect(page.getByText('Попытки закончились').first()).toBeVisible();

    await page.goto(`/labs/${seed.labs.shared}`);
    await input.fill(FLAGS.shared);
    await submit.click();
    await expect(page.getByText('Флаг принят').first()).toBeVisible();
    await shot(page, info, '06-student-flag-accepted');
    await expectCleanConsole(page, console, EXPECTED_API_ERRORS);
});

test('student: personal flag of the first student is accepted, second student is rejected with it', async ({ page }) => {
    const console = await guard(page);
    // Флаг первого студента: ключ стенда из его карточки + секрет работы у преподавателя (формула PERSONAL_FLAGS.md)
    const studentApi = await apiAs(seed.student.email, TEST_PASSWORD);
    const lab = await ok<{ standKey: string; flagTemplate: string }>(studentApi.get(`/public/api/v1/laboratories/${seed.labs.personal}`), 'карточка');
    await studentApi.dispose();
    const teacherApi = await apiAs(seed.teacher.email, TEST_PASSWORD);
    const { secret } = await ok<{ secret: string }>(teacherApi.get(`/public/api/v1/teacher/laboratories/${seed.labs.personal}/flag-secret`), 'секрет');
    await teacherApi.dispose();
    const firstFlag = personalFlag(secret, lab.standKey, lab.flagTemplate);

    await student(page, 'student2');
    await page.goto(`/labs/${seed.labs.personal}`);
    await expect(page.getByText('Ключ стенда').first()).toBeVisible();
    await page.getByRole('textbox', { name: 'Флаг' }).fill(firstFlag);
    await page.getByRole('button', { name: 'Сдать флаг' }).click();
    await expect(page.getByRole('alert').filter({ hasText: /неверн/i })).toBeVisible();
    await expect(page.getByText('Попыток осталось: 9 из 10')).toBeVisible();

    // Отчёт второго студента по этой работе: на нём преподаватель увидит отметку «чужой флаг»
    await page.goto(`/labs/${seed.labs.personal}/report`);
    await page.getByRole('button', { name: 'Загрузить' }).click();
    await page.locator('input[type="file"]').setInputFiles({ name: 'report-student2.pdf', mimeType: 'application/pdf', buffer: PDF });
    await page.getByRole('button', { name: 'Отправить отчет' }).click();
    await expect(page.getByRole('row').filter({ hasText: 'v1' })).toContainText('На проверке');
    await expectCleanConsole(page, console, EXPECTED_API_ERRORS);

    // Первый студент сдаёт свой персональный флаг — принят
    const page2 = await page.context().browser()!.newPage({ baseURL: STAND.app, locale: 'ru-RU', viewport: { width: 1440, height: 900 } });
    await login(page2, seed.student.email);
    await page2.goto(`/labs/${seed.labs.personal}`);
    await page2.getByRole('textbox', { name: 'Флаг' }).fill(firstFlag);
    await page2.getByRole('button', { name: 'Сдать флаг' }).click();
    await expect(page2.getByText('Флаг принят').first()).toBeVisible();
    await page2.close();
});

test('student: submits a PDF report', async ({ page }, info) => {
    const console = await guard(page);
    await student(page);
    await page.goto(`/labs/${seed.labs.shared}/report`);
    await expect(page.getByText('Отчёты ещё не загружались')).toBeVisible();
    await page.getByRole('button', { name: 'Загрузить' }).click();
    await page.locator('input[type="file"]').setInputFiles({ name: 'report-ivan.pdf', mimeType: 'application/pdf', buffer: PDF });
    await shot(page, info, '07-student-report-form');
    await page.getByRole('button', { name: 'Отправить отчет' }).click();
    const row = page.getByRole('row').filter({ hasText: 'v1' });
    await expect(row).toContainText('На проверке');
    await shot(page, info, '08-student-report-sent');
    await expectCleanConsole(page, console, [/status of 404/]);
});

test('student: profile — about text and avatar are saved', async ({ page }, info) => {
    const console = await guard(page);
    await student(page);
    await page.goto('/profile');
    await page.getByRole('button', { name: 'Редактировать' }).click();
    const modal = page.getByRole('dialog', { name: 'Редактирование профиля' });
    await modal.getByLabel('Файл фото профиля').setInputFiles({ name: 'avatar.png', mimeType: 'image/png', buffer: png64() });
    await expect(page.getByText('Фото обновлено')).toBeVisible();
    await modal.getByLabel('О себе').fill('Люблю разбирать сетевой трафик и CTF.');
    await shot(page, info, '09-student-profile-edit', { fullPage: false });
    await modal.getByRole('button', { name: 'Сохранить' }).click();
    await expect(page.getByText('Профиль сохранён')).toBeVisible();
    await page.reload();
    await expect(page.getByText('Люблю разбирать сетевой трафик и CTF.')).toBeVisible();
    await expect(page.getByRole('img', { name: `Фото: ${seed.student.fullName}` }).first()).toBeVisible();
    await shot(page, info, '10-student-profile');
    await expectCleanConsole(page, console);
});

test('student: forum topic and a reply', async ({ page }, info) => {
    const console = await guard(page);
    await student(page);
    await page.goto('/forum');
    await page.getByRole('link', { name: 'Новая тема' }).click();
    const title = `Не вижу открытых портов ${seed.run}`;
    await page.getByLabel('Заголовок').fill(title);
    await page.getByLabel('Описание').fill('Запускаю nmap по стенду, но все порты filtered. Что проверить?');
    await shot(page, info, '11-student-forum-new');
    await page.getByRole('button', { name: 'Опубликовать' }).click();
    await expect(page.getByRole('heading', { name: title })).toBeVisible();
    await page.getByLabel('Ваш ответ').fill('Проверьте, что VPN до стенда подключён.');
    await page.getByRole('button', { name: 'Ответить' }).click();
    await expect(page.getByText('Проверьте, что VPN до стенда подключён.')).toBeVisible();
    await shot(page, info, '12-student-forum-topic');
    await page.goto('/forum');
    await expect(page.getByText(title)).toBeVisible();
    await shot(page, info, '13-student-forum-list');
    await expectCleanConsole(page, console);
});

test('student: question to the teacher with an attachment', async ({ page }, info) => {
    const console = await guard(page);
    await student(page);
    await page.goto('/questions/new');
    await page.getByLabel('Описание вопроса *').fill('Не понимаю, какой баннер считать нестандартным. Скриншот приложил.');
    await page.getByRole('button', { name: 'Отправить' }).click();
    await expect(page).toHaveURL(/\/questions\/[0-9a-f-]{36}$/);
    await page.getByLabel('Вложения').setInputFiles({ name: 'scan.pdf', mimeType: 'application/pdf', buffer: PDF });
    await page.getByLabel('Сообщение').fill('Вот результат сканирования.');
    await page.getByRole('button', { name: 'Отправить' }).click();
    await expect(page.getByText('Вот результат сканирования.')).toBeVisible();
    await expect(page.getByText('scan.pdf').first()).toBeVisible();
    await shot(page, info, '14-student-question');
    await expectCleanConsole(page, console);
});

test('teacher: review queue, PDF preview, request changes, then accept the new version', async ({ page, browser }, info) => {
    const console = await guard(page);
    await login(page, seed.teacher.email);
    await page.goto('/labs');
    await page.getByRole('button', { name: /Отчёты студентов/ }).click();
    const queueRow = page.getByText(seed.student.fullName).first();
    await expect(queueRow).toBeVisible();
    await shot(page, info, '15-teacher-review-queue');
    await page.getByRole('row').filter({ hasText: seed.student.fullName }).filter({ hasText: 'Разведка сети' }).first().click();
    await expect(page).toHaveURL(/\/teacher\/reports\//);
    await expect(page.locator('.trp-student-name')).toHaveText(seed.student.fullName);
    // Встроенный просмотрщик PDF (iframe/object) появляется без скачивания
    await expect(page.locator('iframe, object, embed').first()).toBeVisible();
    await shot(page, info, '16-teacher-report-review', { fullPage: false });

    await page.getByRole('group', { name: 'Решение' }).getByText('Нужны правки', { exact: true }).click();
    await page.getByLabel('Комментарий').fill('Добавьте вывод и список открытых портов.');
    await page.getByRole('button', { name: 'Запросить правки' }).click();
    await expect(page.getByText('Проверка сохранена')).toBeVisible();
    const reviewUrl = page.url();

    // Студент видит «Нужны правки» и загружает вторую версию
    const studentPage = await browser.newPage({ baseURL: STAND.app, locale: 'ru-RU', viewport: { width: 1440, height: 900 } });
    await login(studentPage, seed.student.email);
    await studentPage.goto(`/labs/${seed.labs.shared}/report`);
    await expect(studentPage.getByText('Добавьте вывод и список открытых портов.').first()).toBeVisible();
    await studentPage.getByRole('button', { name: 'Загрузить' }).click();
    await studentPage.locator('input[type="file"]').setInputFiles({ name: 'report-ivan-v2.pdf', mimeType: 'application/pdf', buffer: PDF });
    await studentPage.getByRole('button', { name: 'Отправить отчет' }).click();
    await expect(studentPage.getByRole('row').filter({ hasText: 'v2' })).toContainText('На проверке');
    await studentPage.close();

    await page.goto(reviewUrl);
    await page.getByRole('group', { name: 'Решение' }).getByText('Принять', { exact: true }).click();
    await page.getByRole('spinbutton').fill('8');
    await page.getByLabel('Комментарий').fill('Отлично, принято.');
    await page.getByRole('button', { name: 'Принять отчёт' }).click();
    await expect(page.getByText('Проверка сохранена')).toBeVisible();
    await shot(page, info, '17-teacher-report-accepted', { fullPage: false });
    await expectCleanConsole(page, console);
});

test('teacher: foreign flag mark on the second student report', async ({ page }, info) => {
    const console = await guard(page);
    await login(page, seed.teacher.email);
    await page.goto('/labs');
    await page.getByRole('button', { name: /Отчёты студентов/ }).click();
    await page.getByRole('row').filter({ hasText: seed.student2.fullName }).first().click();
    await expect(page.getByText('Сдан чужой флаг')).toBeVisible();
    await expect(page.getByText(seed.student.fullName).first()).toBeVisible();
    await shot(page, info, '18-teacher-foreign-flag', { fullPage: false });
    await expectCleanConsole(page, console);
});

test('teacher: copy a lab to a new period and archive an old one', async ({ page }, info) => {
    const console = await guard(page);
    await login(page, seed.teacher.email);
    await page.goto(`/labs/${seed.labs.shared}`);
    await page.getByRole('button', { name: 'Скопировать в новый период' }).click();
    const copy = page.getByRole('dialog', { name: 'Скопировать в новый период' });
    await copy.getByLabel('Подпись периода').fill('2027/28');
    await shot(page, info, '19-teacher-copy-dialog', { fullPage: false });
    await copy.getByRole('button', { name: 'Скопировать', exact: true }).click();
    await expect(page.getByText(/Создана копия «Разведка сети \(общий флаг\) \(2027\/28\)»/)).toBeVisible();
    await page.keyboard.press('Escape');

    await page.goto(`/labs/${seed.labs.archive}`);
    await page.getByRole('button', { name: 'В архив' }).click();
    const archive = page.getByRole('alertdialog').filter({ hasText: 'Отправить в архив?' });
    await archive.getByRole('button', { name: 'В архив' }).click();
    await expect(page.getByText('Работа в архиве').first()).toBeVisible();

    await page.goto('/labs');
    await expect(page.getByText('Разведка сети (общий флаг) (2027/28)')).toBeVisible();
    await page.getByRole('button', { name: 'Архив', exact: true }).click();
    await expect(page.getByText('Старый период (для архива)')).toBeVisible();
    await shot(page, info, '20-teacher-labs-archive');
    await expectCleanConsole(page, console);
});

test('teacher: group analytics reflects the accepted report', async ({ page }, info) => {
    const console = await guard(page);
    await login(page, seed.teacher.email);
    await page.goto('/analytics');
    await page.getByLabel('Группа').selectOption({ label: seed.group.name });
    await expect(page.getByRole('paragraph').filter({ hasText: seed.group.name }).first()).toBeVisible();
    await expect(page.getByRole('listitem').filter({ hasText: 'Сдано работ' })).not.toContainText('0%');
    await shot(page, info, '21-teacher-analytics');
    await expectCleanConsole(page, console);
});

test('admin: users and groups', async ({ page }, info) => {
    const console = await guard(page);
    await login(page, seed.admin.email);
    await page.goto('/users');
    await page.getByPlaceholder('Поиск по имени или email...').fill(seed.student.email);
    await expect(page.getByRole('row').filter({ hasText: seed.student.fullName })).toBeVisible();
    await shot(page, info, '22-admin-users');

    await page.goto('/groups');
    await page.getByRole('button', { name: '+ Создать группу' }).click();
    const name = `НГ-${seed.run.slice(-4).toUpperCase()}`;
    // Окно создания группы без role="dialog" (см. DEFECTS.md), поэтому поле ищется по подсказке
    await page.getByPlaceholder('Например: РИ-111111').fill(name);
    await page.getByRole('button', { name: 'Создать', exact: true }).click();
    await expect(page.getByRole('row').filter({ hasText: name })).toBeVisible();
    await shot(page, info, '23-admin-groups');
    await page.goto(`/groups/${seed.group.id}`);
    await expect(page.getByText(seed.student.email)).toBeVisible();
    await shot(page, info, '24-admin-group-detail');
    await expectCleanConsole(page, console);
});

type MailpitList = { messages: { ID: string; Subject: string }[] };

async function latestLink(email: string, subject: RegExp, path: string): Promise<string> {
    let link = '';
    await expect.poll(async () => {
        const list = await (await fetch(`${STAND.mailpit}/api/v1/search?query=${encodeURIComponent(`to:${email}`)}`)).json() as MailpitList;
        const message = list.messages.find(item => subject.test(item.Subject));
        if (!message) return '';
        const body = await (await fetch(`${STAND.mailpit}/api/v1/message/${message.ID}`)).json() as { Text: string };
        link = new RegExp(`https?://\\S+${path}\\S*#token=[A-Za-z0-9_-]+`).exec(body.Text)?.[0] ?? '';
        return link;
    }, { timeout: 60_000, intervals: [1000, 2000, 5000] }).not.toBe('');
    return link;
}

test('password recovery through the letter in Mailpit', async ({ page }, info) => {
    const console = await guard(page);
    // Восстановление доступно только подтверждённому адресу: сначала ссылка подтверждения из письма о создании
    const confirm = await latestLink(seed.student2.email, /.*/, '/confirm-email');
    await page.goto(confirm.replace(/^https?:\/\/[^/]+/, ''));
    await expect(page.getByText(/подтвержд/i).first()).toBeVisible();

    await page.goto('/forgot-password');
    await page.getByLabel('Email').fill(seed.student2.email);
    await page.getByRole('button', { name: 'Отправить ссылку' }).click();
    await expect(page.getByText(/письм|ссылк/i).first()).toBeVisible();
    await shot(page, info, '25-recovery-sent');

    const reset = await latestLink(seed.student2.email, /.*/, '/reset-password');
    await page.goto(reset.replace(/^https?:\/\/[^/]+/, ''));
    const fields = page.locator('input[type="password"]');
    await fields.nth(0).fill('Stand-Recovered-Pass-2026');
    await fields.nth(1).fill('Stand-Recovered-Pass-2026');
    await shot(page, info, '26-recovery-new-password');
    await page.getByRole('button', { name: /Сохранить|Сменить|Задать/ }).click();
    await expect(page.getByText(/Пароль (изменён|обновлён|сохранён)/i).first()).toBeVisible();

    await login(page, seed.student2.email, 'Stand-Recovered-Pass-2026');
    await expectCleanConsole(page, console);
});

test('errors: unknown address shows 404, a student on an admin page sees access denied', async ({ page }, info) => {
    const console = await guard(page);
    await student(page);
    await page.goto('/no-such-page');
    await expect(page.getByRole('heading', { name: /404/ })).toBeVisible();
    await shot(page, info, '27-error-404');
    await page.goto('/users');
    await expect(page.getByRole('heading', { name: /Доступ запрещён/ })).toBeVisible();
    await expect(page).toHaveURL(/\/unauthorized$/);
    await shot(page, info, '28-error-forbidden');
    // Прямой запрос к чужому API тоже закрыт сервером, а не только скрыт в интерфейсе
    const api = await apiAs(seed.student.email, TEST_PASSWORD);
    expect((await api.get('/public/api/v1/user/get-all')).status()).toBe(403);
    expect((await api.get(`/public/api/v1/teacher/laboratories/${seed.labs.shared}/flag-secret`)).status()).toBe(403);
    await api.dispose();
    await expectCleanConsole(page, console);
});
