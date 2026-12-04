import { describe, expect, it, vi } from 'vitest';
import { csvCell, printCredentials, PRINT_TITLE } from './printCredentials';

const XSS = '<img src=x onerror=alert(1)>';

function fakeWindow() {
    const doc = document.implementation.createHTMLDocument('');
    return { document: doc, focus: vi.fn(), print: vi.fn() } as unknown as Window & { print: ReturnType<typeof vi.fn> };
}

describe('printCredentials', () => {
    it('puts imported values as text, never as markup, and prints from the parent', () => {
        const target = fakeWindow();

        printCredentials(target, [{ fullName: XSS, email: '<b>a@urfu.ru</b>', password: '"><script>x()</script>' }]);

        const doc = target.document;
        expect(doc.title).toBe(PRINT_TITLE);
        expect(doc.querySelector('img')).toBeNull();
        expect(doc.querySelector('script')).toBeNull();
        expect(doc.querySelector('b')).toBeNull();
        const cells = [...doc.querySelectorAll('td')].map(x => x.textContent);
        expect(cells).toEqual([XSS, '<b>a@urfu.ru</b>', '"><script>x()</script>']);
        expect([...doc.querySelectorAll('th')].map(x => x.textContent)).toEqual(['ФИО', 'Email', 'Пароль']);
        expect(target.print).toHaveBeenCalledTimes(1);
    });
});

describe('csvCell', () => {
    it.each([
        ['Иванов Иван', '"Иванов Иван"'],
        ['Кавычки "внутри"', '"Кавычки ""внутри"""'],
        ['=HYPERLINK("http://evil")', '"\'=HYPERLINK(""http://evil"")"'],
        ['+79990000000', '"\'+79990000000"'],
        ['-1', '"\'-1"'],
        ['@SUM(A1)', '"\'@SUM(A1)"'],
    ])('escapes %s', (value, expected) => {
        expect(csvCell(value)).toBe(expected);
    });
});
