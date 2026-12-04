/** Строка таблицы доступов после импорта */
export interface CredentialRow {
    fullName: string;
    email: string;
    password: string;
}

export const PRINT_TITLE = 'Доступы';
const PRINT_HEADERS = ['ФИО', 'Email', 'Пароль'] as const;

/**
 * Заполнить окно печати доступов и вызвать печать из родительского окна.
 * Значения из ответа импорта (ФИО из RTF-файла) попадают в документ только через textContent:
 * разметка в них не исполняется, а встроенный скрипт в окне не нужен (CSP запрещает inline-скрипты).
 */
export function printCredentials(target: Window, rows: readonly CredentialRow[]): void {
    const doc = target.document;
    doc.title = PRINT_TITLE;

    const table = doc.createElement('table');
    table.setAttribute('border', '1');
    table.setAttribute('cellpadding', '6');
    table.style.borderCollapse = 'collapse';

    const head = doc.createElement('tr');
    for (const title of PRINT_HEADERS) {
        const th = doc.createElement('th');
        th.textContent = title;
        head.appendChild(th);
    }
    table.appendChild(head);

    for (const row of rows) {
        const tr = doc.createElement('tr');
        for (const value of [row.fullName, row.email, row.password]) {
            const td = doc.createElement('td');
            td.textContent = value;
            tr.appendChild(td);
        }
        table.appendChild(tr);
    }

    doc.body.replaceChildren(table);
    target.focus();
    target.print();
}

/**
 * Ячейка CSV: кавычки удваиваются, а значение, которое табличный редактор принял бы за формулу
 * (=, +, -, @, табуляция, перевод строки в начале), предваряется апострофом
 */
export function csvCell(value: string): string {
    const safe = /^[=+\-@\t\r]/.test(value) ? `'${value}` : value;
    return `"${safe.replace(/"/g, '""')}"`;
}
