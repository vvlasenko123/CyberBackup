import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, expect, it, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import { API, server } from '../../test/mocks/server';
import { AttachmentCard } from './AttachmentCard';

// Ленивый чанк просмотрщика грузится заранее: в полном параллельном прогоне первая загрузка модуля бывает дольше таймаута findBy
beforeAll(async () => { await import('../ReportPreview/ReportViewer'); });

const file = (fileName: string, sizeBytes = 2.1 * 1024 * 1024) => ({ id: 'a1', fileName, contentType: 'application/octet-stream', sizeBytes });

beforeEach(() => {
    HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', ''); };
});

it('shows the type, name and size and previews a PDF through the attachment route', async () => {
    server.use(http.get(`${API}/att`, () => new HttpResponse('%PDF-1.7')));
    vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:att');
    vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => { });
    const { container } = render(<AttachmentCard file={file('Методичка.pdf')} url="/att" />);
    expect(container.querySelector('.file-type-icon--pdf')).toHaveTextContent('PDF');
    expect(screen.getByText('2,1 МБ')).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole('button', { name: 'Предпросмотр' }));
    const dialog = await screen.findByRole('dialog', { name: 'Методичка.pdf' });
    expect(await within(dialog).findByTitle('Предпросмотр: Методичка.pdf')).toHaveAttribute('src', 'blob:att#toolbar=0&navpanes=0');
});

it('downloads under the original name and reports a refused download', async () => {
    let calls = 0;
    server.use(http.get(`${API}/att`, () => ++calls === 1
        ? HttpResponse.json({ code: 'question.attachment_not_found', message: 'Вложение не найдено' }, { status: 404 })
        : new HttpResponse('GIF89a')));
    vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:gif');
    vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => { });
    let saved = '';
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) { saved = this.download; });
    render(<AttachmentCard file={file('Схема.gif', 300)} url="/att" />);
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Скачать Схема.gif' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Вложение не найдено');
    await user.click(screen.getByRole('button', { name: 'Скачать Схема.gif' }));
    await waitFor(() => expect(saved).toBe('Схема.gif'));
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
});

it('offers only download for a format without preview', () => {
    render(<AttachmentCard file={file('notes.txt', 12)} url="/att" />);
    expect(screen.queryByRole('button', { name: 'Предпросмотр' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Скачать notes.txt' })).toBeInTheDocument();
});
