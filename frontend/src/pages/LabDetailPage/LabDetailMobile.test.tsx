import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { beforeEach, describe, expect, it } from 'vitest';
import LabDetailPage from './LabDetailPage';
import { API, server } from '../../test/mocks/server';
import { renderPage } from '../../test/render';
import { setSession } from '../../test/helpers/session';
import { stubViewport } from '../../test/helpers/viewport';
import { labDetail } from '../../test/fixtures';

const DETAIL = `${API}/public/api/v1/laboratories/lab-1`;
const hints = [
    { id: 'free', orderNumber: 1, title: null, penaltyPoints: 0, isOpened: false, text: null },
    { id: 'paid', orderNumber: 2, title: 'Кавычка', penaltyPoints: 20, isOpened: false, text: null },
];
const lab = (over: object = {}) => ({
    ...labDetail, title: 'SQL Workshop', description: 'Найдите SQL-уязвимость в форме поиска.', narrative: 'Вы — специалист по безопасности.',
    goal: 'Извлечь флаг', environmentUrl: 'https://lab-1.neolab.local:8080', credentials: 'guest / s3cret', block: '1', maxPoints: 150,
    hints, ...over,
});

const open = () => renderPage(<LabDetailPage />, '/labs/:labId', '/labs/lab-1');

describe('LabDetailPage on a phone (CB-23)', () => {
    beforeEach(() => {
        setSession('student');
        stubViewport({ phone: true });
    });

    it('follows the mobile layout: back row, badges, task, legend and stand with copy buttons', async () => {
        server.use(http.get(DETAIL, () => HttpResponse.json(lab())));
        open();
        const back = await screen.findByRole('button', { name: 'Назад: Лабораторные' });
        expect(screen.getByRole('heading', { level: 1, name: 'SQL Workshop' })).toBeInTheDocument();
        expect(screen.getAllByRole('listitem').slice(0, 3).map(item => item.textContent)).toEqual(['Лёгкая', '150 баллов', 'Блок 1']);
        expect(screen.getByRole('heading', { name: 'Задание' })).toBeInTheDocument();
        expect(screen.getByText('Найдите SQL-уязвимость в форме поиска.')).toBeInTheDocument();
        expect(screen.getByRole('heading', { name: 'Легенда' })).toBeInTheDocument();
        const stand = screen.getByRole('region', { name: 'Учебный стенд' });
        expect(within(stand).getByRole('link', { name: 'https://lab-1.neolab.local:8080' })).toHaveAttribute('rel', 'noopener noreferrer');
        expect(within(stand).getByText('guest')).toBeInTheDocument();
        expect(within(stand).getByText('s3cret')).toBeInTheDocument();
        expect(within(stand).getAllByRole('button', { name: /Скопировать/ })).toHaveLength(3);
        // Описание на телефоне — текст, а не ссылка на отчёт (разбор концепции С4)
        expect(screen.queryByRole('link', { name: /Описание/ })).not.toBeInTheDocument();
        await userEvent.setup().click(back);
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/labs');
    });

    it('asks before opening a paid hint and opens a free one at once', async () => {
        const opened: string[] = [];
        server.use(
            http.get(DETAIL, () => HttpResponse.json(lab())),
            http.post(`${DETAIL}/hints/:hintId/open`, ({ params }) => {
                opened.push(String(params.hintId));
                return HttpResponse.json({ text: params.hintId === 'free' ? 'Посмотрите на форму' : 'Попробуйте кавычку', penaltyPoints: 0 });
            }),
        );
        open();
        const user = userEvent.setup();
        await user.click(await screen.findByRole('button', { name: /Открыть подсказку 1/ }));
        expect(await screen.findByText('Посмотрите на форму')).toBeInTheDocument();
        expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();

        const paid = screen.getByRole('button', { name: /Открыть подсказку 2/ });
        expect(paid).toHaveTextContent('−20 баллов');
        await user.click(paid);
        const dialog = screen.getByRole('alertdialog', { name: 'Открыть подсказку?' });
        expect(dialog).toHaveAccessibleDescription(/снимет 20 баллов/);
        expect(within(dialog).getByRole('button', { name: 'Не открывать' })).toHaveFocus();
        await user.click(within(dialog).getByRole('button', { name: 'Не открывать' }));
        expect(opened).toEqual(['free']);

        await user.click(screen.getByRole('button', { name: /Открыть подсказку 2/ }));
        await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Открыть за −20' }));
        expect(await screen.findByText('Попробуйте кавычку')).toBeInTheDocument();
        expect(opened).toEqual(['free', 'paid']);
        expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    });

    it('says when a hint could not be opened instead of failing silently', async () => {
        server.use(
            http.get(DETAIL, () => HttpResponse.json(lab())),
            http.post(`${DETAIL}/hints/free/open`, () => HttpResponse.error()),
        );
        open();
        await userEvent.setup().click(await screen.findByRole('button', { name: /Открыть подсказку 1/ }));
        const alerts = await screen.findAllByRole('alert');
        expect(alerts.find(alert => alert.classList.contains('lab-m-error'))?.textContent).toMatch(/\S/);
        expect(screen.getByRole('button', { name: /Открыть подсказку 1/ })).toBeEnabled();
    });

    it('pins the report action to the bottom and opens the report screen', async () => {
        server.use(http.get(DETAIL, () => HttpResponse.json(lab({ flagAlreadySubmitted: true, hasFlag: true, earnedPoints: 150 }))));
        open();
        const bar = await screen.findByTestId('mobile-action-bar');
        expect(bar).toHaveClass('m-actionbar');
        expect(screen.getByText('Флаг принят', { selector: '.lab-m-banner__title' })).toBeInTheDocument();
        expect(screen.getByText('150 баллов начислено', { selector: '.lab-m-banner__text' })).toBeInTheDocument();
        await userEvent.setup().click(within(bar).getByRole('button', { name: 'Загрузить отчёт' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/labs/lab-1/report');
    });

    it('leads from the phone work card to my questions about this work', async () => {
        server.use(http.get(DETAIL, () => HttpResponse.json(lab())));
        open();
        expect(await screen.findByRole('link', { name: 'Мои вопросы по этой работе' })).toHaveAttribute('href', '/questions?labId=lab-1');
    });

    it('quotes the teacher comment in the revision banner on the phone', async () => {
        server.use(http.get(DETAIL, () => HttpResponse.json(lab({ reportStatus: 3, report: { reportId: 'r1', status: 3, teacherComment: 'См. https://example.org/guide' } }))));
        open();
        const link = await screen.findByRole('link', { name: 'https://example.org/guide' });
        expect(link.closest('.lab-m-banner')).toHaveTextContent('Комментарий преподавателя');
        expect(screen.queryByText(/на странице отчёта/)).not.toBeInTheDocument();
    });

    it('offers the fixed version after a revision request and blocks upload after the deadline', async () => {
        server.use(http.get(DETAIL, () => HttpResponse.json(lab({ reportStatus: 3 }))));
        const { unmount } = open();
        expect(await screen.findByRole('button', { name: 'Загрузить исправленную версию' })).toBeEnabled();
        expect(screen.getByText('Нужны правки')).toBeInTheDocument();
        // Комментария на карточке нет — текст говорит, где он, а не просит «посмотреть» его здесь
        expect(screen.getByText(/Комментарий преподавателя — на странице отчёта/)).toBeInTheDocument();
        unmount();

        server.use(http.get(DETAIL, () => HttpResponse.json(lab({ deadlineAtUtc: '2020-03-01T20:59:00Z' }))));
        open();
        const bar = await screen.findByTestId('mobile-action-bar');
        expect(within(bar).getByRole('button', { name: 'Загрузить отчёт' })).toBeDisabled();
        expect(bar).toHaveTextContent(/Срок сдачи прошёл .* Напишите преподавателю/);
        expect(screen.getByText(/^Срок прошёл/)).toBeInTheDocument();
    });

    it('opens the report history when upload is closed and shows the personal stand key', async () => {
        server.use(http.get(DETAIL, () => HttpResponse.json(lab({
            allowReportUpload: false, reportStatus: 2, hasFlag: true, flagMode: 1, standKey: 'K3Y-42', flagTemplate: 'CTF{%s}',
        }))));
        open();
        expect(await screen.findByText('Отчёт на проверке')).toBeInTheDocument();
        expect(within(screen.getByRole('region', { name: 'Ключ стенда' })).getByText('K3Y-42')).toBeInTheDocument();
        expect(screen.getByLabelText('Флаг')).toBeInTheDocument();
        await userEvent.setup().click(screen.getByRole('button', { name: 'Открыть отчёт' }));
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/labs/lab-1/report');
    });
    it('opens the manual from the same card on a phone', async () => {
        server.use(http.get(DETAIL, () => HttpResponse.json(lab({ manual: { id: 'm1', fileName: 'Методичка.pdf', contentType: 'application/pdf', sizeBytes: 1024 } }))));
        open();
        const section = await screen.findByRole('region', { name: 'Методичка' });
        expect(within(section).getByRole('button', { name: 'Предпросмотр' })).toBeInTheDocument();
        expect(within(section).getByRole('button', { name: 'Скачать Методичка.pdf' })).toBeInTheDocument();
    });
    it('after the deadline a returned report opens from the pinned button instead of being disabled', async () => {
        server.use(http.get(DETAIL, () => HttpResponse.json(lab({ deadlineAtUtc: '2000-01-01T00:00:00Z', reportStatus: 3, allowReportUpload: true, report: { reportId: 'r1', status: 3 } }))));
        open();
        const button = await screen.findByRole('button', { name: 'Открыть отчёт' });
        expect(button).toBeEnabled();
        await userEvent.setup().click(button);
        expect(screen.getByLabelText('Current route')).toHaveTextContent('/labs/lab-1/report');
    });
});
