import { expect, test, type Page } from '@playwright/test';
import { apiAs, expectCleanConsole, FLAGS, guard, login, ok, PDF, png64, readSeed, shot, TEST_PASSWORD, type Account, type Seed } from './support/stand';

/**
 * CB-4: ключевые сценарии в каждом браузере и устройстве матрицы (Chromium, Firefox, WebKit на ПК, iPhone 13, Pixel 7,
 * iPad gen 7). У каждого проекта свой студент, все сдают одну работу «Анализ трафика». На каждом экране — снимок
 * в evidence/stand/<проект>/, проверка горизонтальной прокрутки, ошибок консоли и нарушений CSP.
 * Сенсорные устройства (pointer: coarse) получают мобильный интерфейс: экраны преподавателя там — «только ПК» по дизайну CB-23.
 */
let seed: Seed;
let me: Account;
test.beforeAll(() => {
    seed = readSeed();
    me = seed.cross[test.info().project.name];
});

const isTouch = (page: Page) => page.evaluate(() => matchMedia('(pointer: coarse)').matches);
const SEND_REPORT = /Отправить отч[её]т/;

test('login and dashboard', async ({ page }, info) => {
    const console = await guard(page);
    await page.goto('/login');
    await expect(page.getByRole('button', { name: 'Войти' })).toBeVisible();
    await shot(page, info, '01-login');
    await login(page, me.email);
    await expect(page.getByText(seed.post.title)).toBeVisible();
    await shot(page, info, '02-dashboard');
    await expectCleanConsole(page, console);
});

test('labs list, lab card and the flag', async ({ page }, info) => {
    const console = await guard(page);
    await login(page, me.email);
    await page.goto('/labs');
    const card = page.getByRole('link', { name: /Анализ трафика \(кроссбраузерная\)/ });
    await expect(card).toBeVisible();
    await expect(card).toContainText(/до \d+ дек/);
    await shot(page, info, '03-labs');
    await card.click();
    await expect(page.getByRole('heading', { name: 'Анализ трафика (кроссбраузерная)' }).first()).toBeVisible();
    await shot(page, info, '04-lab-card');
    // Карточка на телефоне прокручивается внутри оболочки: сама страница не должна уезжать на пустое поле (DEFECTS.md, D-04)
    const { scrollHeight, innerHeight, innerWidth } = await page.evaluate(() => ({
        scrollHeight: document.documentElement.scrollHeight, innerHeight: window.innerHeight, innerWidth: window.innerWidth,
    }));
    if (innerWidth < 768) expect.soft(scrollHeight, 'вертикальная прокрутка документа под карточкой').toBeLessThanOrEqual(innerHeight);
    const flag = page.getByRole('textbox', { name: 'Флаг' });
    await flag.fill(FLAGS.cross);
    await page.getByRole('button', { name: 'Сдать флаг' }).click();
    await expect(page.getByText('Флаг принят').first()).toBeVisible();
    await shot(page, info, '05-lab-flag-accepted');
    await expectCleanConsole(page, console);
});

test('report submission', async ({ page }, info) => {
    const console = await guard(page);
    await login(page, me.email);
    await page.goto(`/labs/${seed.labs.cross}/report`);
    const upload = page.getByRole('button', { name: 'Загрузить', exact: true });
    const newVersionTab = page.getByRole('tab', { name: 'Новая версия' });
    await expect(upload.or(newVersionTab).first()).toBeVisible();
    if (await upload.isVisible()) await upload.click();
    else await newVersionTab.click();
    await page.locator('input[type="file"]').setInputFiles({ name: `report-${info.project.name}.pdf`, mimeType: 'application/pdf', buffer: PDF });
    await expect(page.getByRole('button', { name: SEND_REPORT })).toBeEnabled();
    await shot(page, info, '06-report-form');
    await page.getByRole('button', { name: SEND_REPORT }).click();
    await expect(page.getByText(/Версия 1 передана преподавателю|На проверке/).first()).toBeVisible();
    await shot(page, info, '07-report-sent');
    await expectCleanConsole(page, console, [/status of 404/]);
});

test('profile: about text and avatar', async ({ page }, info) => {
    const console = await guard(page);
    await login(page, me.email);
    await page.goto('/profile');
    await expect(page.getByRole('heading', { name: me.fullName })).toBeVisible();
    await page.getByRole('button', { name: 'Редактировать' }).click();
    const modal = page.getByRole('dialog', { name: 'Редактирование профиля' });
    await modal.getByLabel('Файл фото профиля').setInputFiles({ name: 'avatar.png', mimeType: 'image/png', buffer: png64() });
    await expect(page.getByText('Фото обновлено')).toBeVisible();
    const about = `Проверка профиля в ${info.project.name}`;
    await modal.getByLabel('О себе').fill(about);
    await shot(page, info, '08-profile-edit', { fullPage: false });
    await modal.getByRole('button', { name: 'Сохранить' }).click();
    await expect(page.getByText('Профиль сохранён')).toBeVisible();
    await expect(page.getByText(about)).toBeVisible();
    await shot(page, info, '09-profile');
    await expectCleanConsole(page, console);
});

test('forum list', async ({ page }, info) => {
    const console = await guard(page);
    await login(page, me.email);
    await page.goto('/forum');
    await expect(page.getByRole('link', { name: 'Новая тема' })).toBeVisible();
    await shot(page, info, '10-forum');
    await expectCleanConsole(page, console);
});

test('teacher: report review', async ({ page }, info) => {
    const console = await guard(page);
    const teacherApi = await apiAs(seed.teacher.email, TEST_PASSWORD);
    const list = await ok<{ items: { reportId: string; studentId: string }[] }>(
        teacherApi.get('/public/api/v1/teacher/reports', { params: { laboratoryId: seed.labs.cross, pageSize: 50 } }), 'очередь');
    await teacherApi.dispose();
    const report = list.items.find(item => item.studentId === me.id);
    expect(report, 'отчёт студента проекта в очереди').toBeTruthy();

    await login(page, seed.teacher.email);
    await page.goto(`/teacher/reports/${report!.reportId}`);
    if (await isTouch(page)) {
        // CB-23: проверка отчётов на телефоне и планшете не адаптирована — показывается экран «только ПК»
        await expect(page.getByText(/компьютер|ПК/i).first()).toBeVisible();
        await shot(page, info, '11-teacher-review-desktop-only');
        await page.goto('/analytics');
        await expect(page.getByLabel('Группа')).toBeVisible();
        await shot(page, info, '13-teacher-analytics');
        await expectCleanConsole(page, console);
        return;
    }
    await expect(page.locator('.trp-student-name')).toHaveText(me.fullName);
    await expect(page.locator('iframe, object, embed').first()).toBeVisible();
    await shot(page, info, '11-teacher-review', { fullPage: false });
    await page.getByRole('spinbutton').fill('9');
    await page.getByLabel('Комментарий').fill('Принято.');
    await page.getByRole('button', { name: 'Принять отчёт' }).click();
    await expect(page.getByText('Проверка сохранена')).toBeVisible();
    await shot(page, info, '12-teacher-review-accepted', { fullPage: false });
    await page.goto('/analytics');
    await page.getByLabel('Группа').selectOption({ label: seed.group.name });
    await expect(page.getByRole('heading', { name: 'Распределение баллов' })).toBeVisible();
    await shot(page, info, '13-teacher-analytics');
    await expectCleanConsole(page, console);
});

test('404 page', async ({ page }, info) => {
    const console = await guard(page);
    await page.goto('/no-such-page');
    await expect(page.getByRole('heading', { name: /404/ })).toBeVisible();
    await shot(page, info, '14-error-404');
    await expectCleanConsole(page, console);
});
