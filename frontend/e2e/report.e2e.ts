import { expect, test } from '@playwright/test';
import { mockApi, shell, signIn } from './support/api';

const lab = '/public/api/v1/laboratories/lab-1';
const pdf = Buffer.from('%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n%%EOF\n');

function version(number: number, status: number, comment: string | null = null) {
    return {
        versionId: `v${number}`, versionNumber: number, status, originalFileName: `report-v${number}.pdf`,
        fileSizeBytes: pdf.length, points: status === 4 ? 8 : null, teacherComment: comment,
        checkedByTeacherFullName: comment ? 'Анна Смирнова' : null, createDateUtc: '2026-11-20T09:00:00Z', fileDownloadUrl: null,
    };
}

test('student submits a report and sees the new version in the history', async ({ page }) => {
    const versions: ReturnType<typeof version>[] = [];
    let uploaded: { name?: string; size: number; contentType?: string } | null = null;
    await signIn(page, 'student');
    const api = await mockApi(page, {
        ...shell,
        [`GET ${lab}`]: () => ({ json: { id: 'lab-1', title: 'Основы сетей' } }),
        [`GET ${lab}/reports/my`]: () => versions.length === 0
            ? { status: 404, json: { code: 'laboratory_report.not_found', message: 'Отчет не найден', traceId: 'e2e' } }
            : { json: { reportId: 'r1', status: 1, points: null, teacherComment: null, allowResubmit: false, versions } },
        [`POST ${lab}/reports`]: request => {
            const body = request.postDataBuffer() ?? Buffer.alloc(0);
            uploaded = {
                name: /filename="([^"]+)"/.exec(body.toString('latin1'))?.[1],
                size: body.length,
                contentType: request.headers()['content-type'],
            };
            versions.push(version(1, 1));
            return { status: 201, json: { reportId: 'r1', versionId: 'v1', versionNumber: 1 } };
        },
    });

    await page.goto('/labs/lab-1/report');
    await expect(page.getByText('Отчёты ещё не загружались')).toBeVisible();
    await page.getByRole('button', { name: 'Загрузить' }).click();
    await expect(page.getByRole('button', { name: 'Отправить отчет' })).toBeDisabled();

    await page.locator('input[type="file"]').setInputFiles({ name: 'report.pdf', mimeType: 'application/pdf', buffer: pdf });
    await page.getByRole('button', { name: 'Отправить отчет' }).click();

    const row = page.getByRole('row').filter({ hasText: 'v1' });
    await expect(row).toBeVisible();
    await expect(row).toContainText('На проверке');
    expect(uploaded).toMatchObject({ name: 'report.pdf' });
    expect(uploaded!.contentType).toContain('multipart/form-data');
    expect(api.calls.filter(call => call.method() === 'POST')).toHaveLength(1);
    expect(api.unexpected).toEqual([]);
});

test('student sees the teacher comment on a report returned for revision', async ({ page }) => {
    await signIn(page, 'student');
    const api = await mockApi(page, {
        ...shell,
        [`GET ${lab}`]: () => ({ json: { id: 'lab-1', title: 'Основы сетей' } }),
        [`GET ${lab}/reports/my`]: () => ({
            json: { reportId: 'r1', status: 3, points: null, teacherComment: 'Добавьте выводы', allowResubmit: true,
                versions: [version(1, 3, 'Добавьте выводы')] },
        }),
    });

    await page.goto('/labs/lab-1/report');
    await page.getByRole('button', { name: 'Загрузить' }).click();

    await expect(page.getByText('Добавьте выводы')).toBeVisible();
    await expect(page.getByText('Версия 1 · Нужны правки')).toBeVisible();
    expect(api.unexpected).toEqual([]);
});

test('teacher accepts a report with points and a comment', async ({ page }) => {
    const report = {
        reportId: 'r1', laboratory: { id: 'lab-1', title: 'Основы сетей', maxPoints: 10 },
        student: { id: 's1', fullName: 'Иван Петров', groupName: 'РИ-1' },
        status: 1, points: null as number | null, teacherComment: null as string | null, allowResubmit: false,
        versions: [version(1, 1)],
    };
    let review: unknown;
    await signIn(page, 'teacher', 'Анна Смирнова');
    const api = await mockApi(page, {
        ...shell,
        'GET /public/api/v1/teacher/reports/r1': () => ({ json: report }),
        // Экран проверки сразу показывает последнюю версию во встроенном просмотрщике (CB-16)
        'GET /public/api/v1/teacher/reports/r1/versions/v1/file': () => ({ body: pdf.toString('latin1'), contentType: 'application/pdf' }),
        'POST /public/api/v1/teacher/reports/r1/review': request => {
            review = request.postDataJSON();
            Object.assign(report, { status: 4, points: 8, teacherComment: 'Хорошая работа' });
            return { status: 204, body: '' };
        },
    });

    await page.goto('/teacher/reports/r1');
    await expect(page.locator('.trp-student-name')).toHaveText('Иван Петров');
    await page.getByRole('button', { name: 'Принять отчёт' }).click();
    await expect(page.getByText('Укажите баллы для принятия отчёта')).toBeVisible();
    expect(review).toBeUndefined();

    await page.getByRole('spinbutton').fill('8');
    await page.getByRole('textbox').fill('Хорошая работа');
    await page.getByRole('button', { name: 'Принять отчёт' }).click();

    await expect(page.getByText('Проверка сохранена')).toBeVisible();
    expect(review).toEqual({ status: 4, points: 8, comment: 'Хорошая работа', allowResubmit: false });
    expect(api.unexpected).toEqual([]);
});
