import JSZip from 'jszip';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, expect, it, vi } from 'vitest';
import { http, HttpResponse } from 'msw';
import { API, server } from '../../test/mocks/server';
import { ReportPreview } from './ReportPreview';
import ReportViewer from './ReportViewer';

beforeEach(() => {
    HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', ''); };
});

it('fetches a PDF with authorization only on demand and releases it on close', async () => {
    let requests = 0;
    let authorization: string | null = null;
    localStorage.setItem('token', 'preview-token');
    localStorage.setItem('expiresAt', '2099-01-01T00:00:00Z');
    server.use(http.get(`${API}/preview`, ({ request }) => {
        requests++;
        authorization = request.headers.get('Authorization');
        return new HttpResponse('%PDF-1.4', { headers: { 'Content-Type': 'application/octet-stream' } });
    }));
    const create = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:preview');
    const revoke = vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => { });
    render(<ReportPreview url="/preview" filename="Отчёт.PDF" />);
    expect(requests).toBe(0);
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Предпросмотр' }));
    expect(await screen.findByTitle('Предпросмотр: Отчёт.PDF')).toHaveAttribute('src', 'blob:preview#toolbar=0&navpanes=0');
    expect(authorization).toBe('Bearer preview-token');
    expect(create.mock.calls[0][0]).toHaveProperty('type', 'application/pdf');
    expect(screen.getByText('Если документ отображается некорректно, скачайте оригинал.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Открыть в новой вкладке' })).toHaveAttribute('rel', 'noopener noreferrer');
    // Панель браузерного просмотрщика с blob-именем скрыта только во фрейме; отдельная вкладка открывает чистый адрес (UI-19)
    expect(screen.getByRole('link', { name: 'Открыть в новой вкладке' })).toHaveAttribute('href', 'blob:preview');
    expect(screen.getByRole('heading', { name: 'Отчёт.PDF' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Закрыть' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(revoke).toHaveBeenCalledWith('blob:preview');
    expect(screen.getByRole('button', { name: 'Предпросмотр' })).toHaveFocus();
});

it('reports an error and allows another attempt after reopening', async () => {
    let requests = 0;
    server.use(http.get(`${API}/preview`, () => { requests++; return new HttpResponse(null, { status: 500 }); }));
    render(<ReportPreview url="/preview" filename="report.pdf" />);
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Предпросмотр' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Не удалось открыть документ');
    await user.click(screen.getByRole('button', { name: 'Закрыть' }));
    await user.click(screen.getByRole('button', { name: 'Предпросмотр' }));
    await waitFor(() => expect(requests).toBe(2));
});

it('retries a failed read inside the viewer and offers the original for download', async () => {
    let requests = 0;
    const download = vi.fn();
    server.use(http.get(`${API}/preview`, () => ++requests === 1
        ? new HttpResponse(null, { status: 500 })
        : new HttpResponse('%PDF-1.4')));
    vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:retry');
    vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => { });
    render(<ReportViewer url="/preview" filename="report.pdf" layout="inline" onDownload={download} />);
    const user = userEvent.setup();
    expect(await screen.findByRole('alert')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Скачать оригинал' }));
    expect(download).toHaveBeenCalledOnce();
    await user.click(screen.getByRole('button', { name: 'Повторить' }));
    expect(await screen.findByTitle('Предпросмотр: report.pdf')).toHaveAttribute('src', 'blob:retry#toolbar=0&navpanes=0');
    expect(requests).toBe(2);
});

it('explains that a missing file is not available', async () => {
    server.use(http.get(`${API}/preview`, () => HttpResponse.json(
        { code: 'laboratory_report_version.not_found', message: 'Версия отчета не найдена' }, { status: 404 })));
    render(<ReportViewer url="/preview" filename="report.docx" layout="inline" />);
    expect(await screen.findByRole('alert')).toHaveTextContent('Файл не найден или недоступен');
});

it('ignores a slow previous version after switching to another one', async () => {
    server.use(http.get(`${API}/v1`, async () => {
        await new Promise(resolve => setTimeout(resolve, 150));
        return new HttpResponse('%PDF-1.4');
    }), http.get(`${API}/v2`, () => new HttpResponse('%PDF-1.4')));
    const create = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:v2');
    vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => { });
    const { rerender } = render(<ReportViewer url="/v1" filename="a.pdf" layout="inline" />);
    rerender(<ReportViewer url="/v2" filename="b.pdf" layout="inline" />);
    expect(await screen.findByTitle('Предпросмотр: b.pdf')).toHaveAttribute('src', 'blob:v2#toolbar=0&navpanes=0');
    await new Promise(resolve => setTimeout(resolve, 250));
    expect(screen.queryByTitle('Предпросмотр: a.pdf')).not.toBeInTheDocument();
    expect(create).toHaveBeenCalledOnce();
});

it('shows an image attachment as a lightbox and closes on Escape', async () => {
    server.use(http.get(`${API}/image`, () => new HttpResponse(new Uint8Array([137, 80, 78, 71]))));
    const create = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:image');
    vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => { });
    render(<ReportPreview url="/image" filename="Скрин.PNG" />);
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Предпросмотр' }));
    const image = await screen.findByRole('img', { name: 'Скрин.PNG' });
    expect(image).toHaveAttribute('src', 'blob:image');
    expect(create.mock.calls[0][0]).toHaveProperty('type', 'image/png');
    screen.getByRole('dialog').dispatchEvent(new Event('cancel', { cancelable: true }));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
});

it('explains unsupported DOC files without fetching them', async () => {
    const download = vi.fn();
    render(<ReportPreview url="/must-not-fetch" filename="report.doc" onDownload={download} />);
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Предпросмотр' }));
    expect(await screen.findByText(/Предпросмотр этого формата недоступен/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Скачать оригинал' }));
    expect(download).toHaveBeenCalledOnce();
});

it('renders DOCX text in an isolated frame without active document content', async () => {
    const zip = new JSZip();
    zip.file('[Content_Types].xml', '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>');
    zip.file('_rels/.rels', '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>');
    zip.file('word/document.xml', '<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>Выводы лабораторной</w:t></w:r></w:p></w:body></w:document>');
    const data = await zip.generateAsync({ type: 'arraybuffer' });
    server.use(http.get(`${API}/preview`, () => new HttpResponse(data)));
    render(<ReportPreview url="/preview" filename="report.docx" />);
    await userEvent.setup().click(screen.getByRole('button', { name: 'Предпросмотр' }));
    const frame = await screen.findByTitle('Предпросмотр: report.docx');
    expect(frame).toHaveAttribute('sandbox', '');
    expect(frame.getAttribute('srcdoc')).toContain('Выводы лабораторной');
    expect(frame.getAttribute('srcdoc')).toContain("default-src 'none'");
});
