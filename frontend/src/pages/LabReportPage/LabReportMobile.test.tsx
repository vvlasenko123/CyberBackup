import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { beforeEach, describe, expect, it } from 'vitest';
import LabReportPage from './LabReportPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';
import { stubViewport } from '../../test/helpers/viewport';

const endpoint = `${API}/public/api/v1/laboratories/lab-1`;
const version = (n: number, status: number, over: object = {}) => ({
    versionId: `v${n}`, versionNumber: n, originalFileName: `SQL_Workshop_v${n}.pdf`, fileSizeBytes: 2_516_582, status,
    points: null, teacherComment: null, createDateUtc: `2026-12-0${n}T10:00:00Z`, checkedByTeacherFullName: 'Ирина Смирнова',
    fileDownloadUrl: `/public/api/v1/laboratories/lab-1/reports/my/versions/${n}/file`, ...over,
});
const revisionReport = {
    reportId: 'r1', status: 3, points: null, teacherComment: null, allowResubmit: true,
    versions: [version(1, 3, { teacherComment: 'Не хватает вывода' }), version(2, 3, { teacherComment: 'Добавьте скриншоты команд и описание решения.' })],
};

const pdf = (name = 'SQL_Workshop_v3.pdf', size = 2_516_582) => {
    const file = new File(['%PDF-1.7'], name, { type: 'application/pdf' });
    Object.defineProperty(file, 'size', { value: size });
    return file;
};

function renderReport() {
    return renderPage(<LabReportPage />, '/labs/:labId/report', '/labs/lab-1/report');
}

describe('LabReportPage on a phone (CB-23)', () => {
    beforeEach(() => {
        setSession('student');
        stubViewport({ phone: true });
        server.use(http.get(endpoint, () => HttpResponse.json({ title: 'SQL Workshop' })));
    });

    it('opens the new version tab with the latest teacher comment and switches tabs from the keyboard', async () => {
        server.use(http.get(`${endpoint}/reports/my`, () => HttpResponse.json(revisionReport)));
        renderReport();
        expect(await screen.findByRole('heading', { level: 1, name: 'Сдача отчёта' })).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Назад: SQL Workshop' })).toBeInTheDocument();
        const tab = screen.getByRole('tab', { name: 'Новая версия' });
        expect(tab).toHaveAttribute('aria-selected', 'true');
        const panel = screen.getByRole('tabpanel', { name: 'Новая версия' });
        expect(panel).toHaveTextContent('Версия 2 · Нужны правки');
        expect(panel).toHaveTextContent('Добавьте скриншоты команд и описание решения.');
        expect(within(panel).getByText('PDF или DOCX · до 10 МБ')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Отправить отчёт' })).toBeDisabled();

        tab.focus();
        await userEvent.setup().keyboard('{ArrowRight}');
        expect(screen.getByRole('tab', { name: 'История версий' })).toHaveFocus();
        expect(screen.getByRole('tabpanel', { name: 'История версий' })).toBeInTheDocument();
    });

    it('checks the file before sending, shows the chosen file and keeps it after a failed upload', async () => {
        let attempts = 0;
        server.use(
            http.get(`${endpoint}/reports/my`, () => HttpResponse.json(revisionReport)),
            http.post(`${endpoint}/reports`, () => {
                attempts++;
                return HttpResponse.json({ code: 'server.internal_error', message: 'x', traceId: 'trace-9' }, { status: 500 });
            }),
        );
        const { container } = renderReport();
        const user = userEvent.setup({ applyAccept: false });
        await screen.findByRole('tab', { name: 'Новая версия' });
        const input = container.querySelector<HTMLInputElement>('input[type="file"]')!;

        await user.upload(input, new File(['x'], 'report.txt', { type: 'text/plain' }));
        expect(screen.getByRole('alert')).toHaveTextContent('Загрузите отчёт в формате PDF или DOCX.');
        await user.upload(input, pdf('big.pdf', 11 * 1024 * 1024));
        expect(screen.getByRole('alert')).toHaveTextContent('Файл больше 10 МБ');
        expect(attempts).toBe(0);

        await user.upload(input, pdf());
        expect(screen.getByText('SQL_Workshop_v3.pdf')).toBeInTheDocument();
        expect(screen.getByText('PDF · 2,4 МБ')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Заменить файл' })).toBeInTheDocument();

        await user.click(screen.getByRole('button', { name: 'Отправить отчёт' }));
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('trace-9');
        expect(within(alert).getByRole('button', { name: 'Повторить отправку' })).toBeInTheDocument();
        expect(screen.getByText('SQL_Workshop_v3.pdf')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Отправить отчёт' })).toBeEnabled();
        expect(attempts).toBe(1);
    });

    it('shows the "report sent" screen after a successful upload and leads back to the labs', async () => {
        let reads = 0;
        server.use(
            http.get(`${endpoint}/reports/my`, () => HttpResponse.json(++reads === 1 ? revisionReport : {
                ...revisionReport, status: 1, versions: [...revisionReport.versions, version(3, 1)],
            })),
            http.post(`${endpoint}/reports`, () => new HttpResponse(null, { status: 201 })),
        );
        const { container } = renderReport();
        const user = userEvent.setup();
        await screen.findByRole('tab', { name: 'Новая версия' });
        await user.upload(container.querySelector<HTMLInputElement>('input[type="file"]')!, pdf());
        await user.click(screen.getByRole('button', { name: 'Отправить отчёт' }));

        const heading = await screen.findByRole('heading', { name: 'Отчёт отправлен' });
        expect(heading).toHaveFocus();
        expect(screen.getByText('Версия 3 передана преподавателю. Результат появится после проверки.')).toBeInTheDocument();
        expect(screen.getByText('Версия 3 · PDF · 2,4 МБ')).toBeInTheDocument();
        expect(screen.getByText('Файл загружен')).toBeInTheDocument();

        await user.click(screen.getByRole('button', { name: 'История версий' }));
        const history = screen.getByRole('tabpanel', { name: 'История версий' });
        expect(within(history).getAllByRole('heading').map(h => h.textContent)).toEqual(['Версия 3', 'Версия 2', 'Версия 1']);
        expect(within(history).getAllByRole('listitem')[0]).toHaveTextContent('На проверке');

        await user.click(screen.getByRole('tab', { name: 'Новая версия' }));
        await user.click(screen.getByRole('tab', { name: 'История версий' }));
        expect(screen.getByRole('button', { name: 'Загрузить новую версию' })).toBeInTheDocument();
    });

    it('lists versions as cards with statuses, comments, preview and download', async () => {
        server.use(http.get(`${endpoint}/reports/my`, () => HttpResponse.json({
            reportId: 'r1', status: 4, points: 9, teacherComment: null, allowResubmit: false,
            versions: [version(1, 3, { teacherComment: 'Добавьте скриншоты' }), version(2, 4, { points: 9 })],
        })));
        renderReport();
        // Загрузка закрыта — экран открывается на истории, без кнопки новой версии
        const history = await screen.findByRole('tabpanel', { name: 'История версий' });
        expect(history).toHaveTextContent('Только ваши отчёты по работе «SQL Workshop»');
        const [latest, first] = within(history).getAllByRole('listitem');
        expect(latest).toHaveTextContent('Версия 2');
        expect(latest).toHaveTextContent('Принят');
        expect(latest).toHaveTextContent('Оценка: 9');
        expect(first).toHaveTextContent('Нужны правки');
        expect(first).toHaveTextContent('Добавьте скриншоты');
        expect(within(latest).getByRole('button', { name: 'Предпросмотр' })).toHaveAttribute('aria-haspopup', 'dialog');
        expect(within(latest).getByRole('button', { name: 'Скачать версию 2' })).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: 'Загрузить новую версию' })).not.toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('tab', { name: 'Новая версия' }));
        expect(screen.getByText(/Новую версию сейчас загрузить нельзя/)).toBeInTheDocument();
    });

    it('starts on the upload tab before the first version and explains the empty history', async () => {
        server.use(http.get(`${endpoint}/reports/my`, () => new HttpResponse(null, { status: 404 })));
        renderReport();
        expect(await screen.findByRole('tab', { name: 'Новая версия' })).toHaveAttribute('aria-selected', 'true');
        expect(screen.getByText('Добавьте файл отчёта')).toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('tab', { name: 'История версий' }));
        expect(screen.getByText('Отчёты ещё не загружались')).toBeInTheDocument();
    });
});
