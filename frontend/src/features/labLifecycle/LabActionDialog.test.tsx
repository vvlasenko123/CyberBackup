import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import { API, server } from '../../test/mocks/server';
import { setSession } from '../../test/helpers/session';
import LabActionDialog, { type LabAction } from './LabActionDialog';

const BASE = `${API}/public/api/v1/teacher/laboratories`;
const lab = { id: 'lab-1', title: 'Сети' };

function renderDialog(action: LabAction) {
    const props = { onClose: vi.fn(), onDone: vi.fn() };
    render(<LabActionDialog action={action} lab={lab} {...props} />);
    return props;
}

beforeEach(() => setSession('teacher'));

describe('LabActionDialog', () => {
    it('confirms archiving and focuses the safe choice first', async () => {
        server.use(http.post(`${BASE}/lab-1/archive`, () => HttpResponse.json({ id: 'lab-1', isArchived: true, archivedAtUtc: '2026-12-01T00:00:00Z' })));
        const props = renderDialog('archive');
        expect(screen.getByRole('alertdialog', { name: 'Отправить в архив?' })).toHaveTextContent('Отчёты, оценки и ведомость сохранятся');
        expect(screen.getByRole('button', { name: 'Отмена' })).toHaveFocus();
        await userEvent.setup().click(screen.getByRole('button', { name: 'В архив' }));
        await vi.waitFor(() => expect(props.onDone).toHaveBeenCalledWith('archived'));
    });

    it('restores a work from the archive', async () => {
        server.use(http.post(`${BASE}/lab-1/unarchive`, () => HttpResponse.json({ id: 'lab-1', isArchived: false, archivedAtUtc: null })));
        const props = renderDialog('unarchive');
        await userEvent.setup().click(screen.getByRole('button', { name: 'Вернуть' }));
        await vi.waitFor(() => expect(props.onDone).toHaveBeenCalledWith('unarchived'));
    });

    it.each([['deleted', 'deleted'], ['archived', 'archived']])('reports delete result %s', async (result, outcome) => {
        server.use(http.delete(`${BASE}/lab-1`, () => HttpResponse.json({ result, archivedAtUtc: null })));
        const props = renderDialog('delete');
        expect(screen.getByRole('alertdialog')).toHaveTextContent('останется в архиве');
        await userEvent.setup().click(screen.getByRole('button', { name: 'Удалить' }));
        await vi.waitFor(() => expect(props.onDone).toHaveBeenCalledWith(outcome));
    });

    it('keeps the dialog open with a human message when the work is gone', async () => {
        server.use(http.post(`${BASE}/lab-1/archive`, () => HttpResponse.json(
            { code: 'laboratory.not_found', message: 'Лабораторная работа не найдена', traceId: 'trace-9' }, { status: 404 })));
        const props = renderDialog('archive');
        await userEvent.setup().click(screen.getByRole('button', { name: 'В архив' }));
        const alert = await screen.findByRole('alert');
        expect(alert).toHaveTextContent('Лабораторная не найдена или недоступна');
        expect(alert).toHaveTextContent('trace-9');
        expect(props.onDone).not.toHaveBeenCalled();
        expect(screen.getByRole('button', { name: 'В архив' })).toBeEnabled();
    });
});
