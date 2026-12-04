import { expect, it } from 'vitest';
import { blobTypeOf, fileExtension, formatFileSize, previewKindOf } from './files';

it('detects preview kinds by extension', () => {
    expect(previewKindOf('Отчёт.PDF')).toBe('pdf');
    expect(previewKindOf('a.docx')).toBe('docx');
    expect(previewKindOf('a.jpeg')).toBe('image');
    expect(previewKindOf('a.doc')).toBeNull();
    expect(previewKindOf('README')).toBeNull();
    expect(fileExtension('archive.')).toBe('');
    expect(blobTypeOf('x.gif')).toBe('image/gif');
});

it('formats sizes in Russian', () => {
    expect(formatFileSize(512)).toBe('512 Б');
    expect(formatFileSize(1536)).toBe('1,5 КБ');
    expect(formatFileSize(2.1 * 1024 * 1024)).toBe('2,1 МБ');
});
