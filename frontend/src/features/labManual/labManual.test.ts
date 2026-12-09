import { expect, it } from 'vitest';
import { http, HttpResponse } from 'msw';
import { API, server } from '../../test/mocks/server';
import { applyManualChange, MANUAL_MAX_BYTES, manualFileError, MANUAL_TEXT } from './labManual';

const pdf = (size = 4, name = 'Методичка.pdf') => new File([new Uint8Array(size)], name, { type: 'application/pdf' });

it('accepts PDF and DOCX and rejects other, empty and oversized files before sending', () => {
    expect(manualFileError(pdf())).toBeNull();
    expect(manualFileError(pdf(4, 'guide.DOCX'))).toBeNull();
    expect(manualFileError(pdf(4, 'screens.png'))).toBe(MANUAL_TEXT.wrongType);
    expect(manualFileError(pdf(4, 'guide.doc'))).toBe(MANUAL_TEXT.wrongType);
    expect(manualFileError(pdf(0))).toBe(MANUAL_TEXT.empty);
    expect(manualFileError({ name: 'big.pdf', size: MANUAL_MAX_BYTES + 1 } as File)).toBe(MANUAL_TEXT.tooLarge);
});

it('keeps without a request, uploads a replacement as multipart and deletes on remove', async () => {
    const calls: string[] = [];
    let uploaded: string | undefined;
    server.use(
        http.put(`${API}/public/api/v1/teacher/laboratories/lab-1/manual`, async ({ request }) => {
            calls.push('PUT');
            uploaded = ((await request.formData()).get('file') as File).name;
            return HttpResponse.json({ id: 'm1', fileName: uploaded, contentType: 'application/pdf', sizeBytes: 4 });
        }),
        http.delete(`${API}/public/api/v1/teacher/laboratories/lab-1/manual`, () => { calls.push('DELETE'); return new HttpResponse(null, { status: 204 }); }),
    );

    await applyManualChange('lab-1', { kind: 'keep' });
    await applyManualChange('lab-1', { kind: 'replace', file: pdf() });
    await applyManualChange('lab-1', { kind: 'remove' });

    expect(calls).toEqual(['PUT', 'DELETE']);
    expect(uploaded).toBe('Методичка.pdf');
});
