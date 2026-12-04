/**
 * Ведомость (редизайн, макеты m09–m11): один статус на работу вместо пары «Завершена» + «Принят»,
 * объяснение допуска без пугающего красного и ячейки матрицы «студент × работа». Чистая логика без запросов.
 */
import { plural } from '../../features/labs/labStatus';

/** LaboratoryReportStatus: 0 не сдан, 1 отправлен, 2 на проверке, 3 нужны правки, 4 принят. */
export type ReportStatus = 0 | 1 | 2 | 3 | 4;
/** StudentLaboratoryStatus: 0 не начата, 1 в работе, 2 на проверке, 3 выполнена, 4 нужны правки. */
export type LabStatus = 0 | 1 | 2 | 3 | 4;
export type Tone = 'success' | 'info' | 'warning' | 'muted' | 'amber';

export interface MyGradebookLab {
    laboratoryId: string;
    title: string;
    laboratoryStatus: LabStatus;
    status: ReportStatus;
    points?: number | null;
    maxPoints: number;
    teacherComment?: string | null;
}

export interface MyGradebook {
    attendancePercent: number;
    isExamAllowed: boolean;
    hasAutomaticGrade: boolean;
    totalPoints: number;
    laboratories: MyGradebookLab[];
}

export const STATUS_TEXT = {
    accepted: 'Принят',
    flagDone: 'Флаг сдан',
    pending: 'На проверке',
    revision: 'Нужны правки',
    inProgress: 'В работе',
    notStarted: 'Не начата',
} as const;

/** Один статус работы для студента: отчёт важнее состояния работы. */
export function labStatusOf(lab: Pick<MyGradebookLab, 'laboratoryStatus' | 'status'>): { label: string; tone: Tone } {
    if (lab.status === 4) return { label: STATUS_TEXT.accepted, tone: 'success' };
    if (lab.status === 3) return { label: STATUS_TEXT.revision, tone: 'warning' };
    if (lab.status === 1 || lab.status === 2) return { label: STATUS_TEXT.pending, tone: 'info' };
    if (lab.laboratoryStatus === 3) return { label: STATUS_TEXT.flagDone, tone: 'success' };
    if (lab.laboratoryStatus === 1 || lab.laboratoryStatus === 2) return { label: STATUS_TEXT.inProgress, tone: 'info' };
    return { label: STATUS_TEXT.notStarted, tone: 'muted' };
}

export type StepState = 'done' | 'todo' | 'wait' | 'info';

export interface AdmissionStep {
    key: string;
    state: StepState;
    text: string;
    hint: string;
    to?: string;
}

export interface AdmissionPlan {
    allowed: boolean;
    title: string;
    sub: string;
    steps: AdmissionStep[];
}

const percent = new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 0 });
const works = (count: number) => `${count} ${plural(count, ['работе', 'работам', 'работам'])}`;
const reports = (count: number) => `${count} ${plural(count, ['отчёт', 'отчёта', 'отчётов'])}`;
const names = (labs: MyGradebookLab[]) => {
    const shown = labs.slice(0, 2).map(lab => lab.title).join(', ');
    return labs.length > 2 ? `${shown} и ещё ${labs.length - 2}` : shown;
};

export const ADMISSION_TEXT = {
    kicker: 'Допуск к зачёту',
    allowed: 'Допущен',
    undecided: 'Пока не решён',
    allowedSub: 'Преподаватель отметил допуск. Осталось сдать зачёт.',
    undecidedSub: 'Преподаватель отметит допуск в конце семестра. Вот что сейчас влияет на решение:',
    revision: (count: number) => `Исправить ${reports(count)}`,
    submit: (count: number) => `Сдать отчёты по ${works(count)}`,
    pending: (count: number) => `${reports(count)} ${plural(count, ['ждёт', 'ждут', 'ждут'])} проверки`,
    pendingHint: 'Решение за преподавателем — от вас ничего не нужно.',
    accepted: (accepted: number, total: number) => `Принято ${accepted} из ${reports(total)}`,
    allAccepted: 'Все отчёты приняты',
    attendance: (value: number) => `Посещаемость ${percent.format(value)}%`,
    attendanceHint: 'Учитывается при решении о допуске.',
} as const;

/**
 * Что влияет на допуск и что сделать сейчас. Правила допуска от заказчика пока нет, поэтому
 * без отметки преподавателя статус — серое «Пока не решён», а не красное «Нет»; шаги — то, что зависит от студента.
 */
export function admissionPlan(data: MyGradebook): AdmissionPlan {
    const labs = data.laboratories ?? [];
    const revision = labs.filter(lab => lab.status === 3);
    const pending = labs.filter(lab => lab.status === 1 || lab.status === 2);
    const accepted = labs.filter(lab => lab.status === 4);
    const notSubmitted = labs.filter(lab => lab.status === 0 && lab.laboratoryStatus !== 3);
    const steps: AdmissionStep[] = [];

    if (revision.length) {
        steps.push({ key: 'revision', state: 'todo', text: ADMISSION_TEXT.revision(revision.length), hint: names(revision), to: `/labs/${revision[0].laboratoryId}/report` });
    }
    if (notSubmitted.length) {
        steps.push({ key: 'submit', state: 'todo', text: ADMISSION_TEXT.submit(notSubmitted.length), hint: names(notSubmitted), to: '/labs' });
    }
    if (pending.length) {
        steps.push({ key: 'pending', state: 'wait', text: ADMISSION_TEXT.pending(pending.length), hint: ADMISSION_TEXT.pendingHint });
    }
    const reportable = labs.filter(lab => lab.laboratoryStatus !== 3 || lab.status !== 0);
    if (reportable.length) {
        const all = accepted.length === reportable.length;
        steps.push({
            key: 'accepted', state: all ? 'done' : 'info',
            text: all ? ADMISSION_TEXT.allAccepted : ADMISSION_TEXT.accepted(accepted.length, reportable.length), hint: '',
        });
    }
    steps.push({ key: 'attendance', state: 'info', text: ADMISSION_TEXT.attendance(data.attendancePercent), hint: ADMISSION_TEXT.attendanceHint });

    return {
        allowed: data.isExamAllowed,
        title: data.isExamAllowed ? ADMISSION_TEXT.allowed : ADMISSION_TEXT.undecided,
        sub: data.isExamAllowed ? ADMISSION_TEXT.allowedSub : ADMISSION_TEXT.undecidedSub,
        steps,
    };
}

/* ── Матрица преподавателя ── */

export interface MatrixLab { laboratoryId: string; title: string; maxPoints: number }
export interface MatrixCell { laboratoryId: string; reportId?: string | null; status: ReportStatus; points?: number | null; flagSubmitted: boolean }
export interface MatrixRow {
    studentId: string;
    fullName: string;
    groupName?: string | null;
    attendancePercent: number;
    lessonsAttended: number;
    totalLessons: number;
    isExamAllowed: boolean;
    hasAutomaticGrade: boolean;
    totalPoints: number;
    cells: MatrixCell[];
}
export interface MatrixResponse {
    laboratories: MatrixLab[];
    items: MatrixRow[];
    totalCount: number;
    page: number;
    pageSize: number;
    laboratoriesTruncated: boolean;
    maxColumns: number;
}

export type CellKind = 'accepted' | 'pending' | 'revision' | 'flag' | 'empty';

export const CELL_TEXT: Record<CellKind, string> = {
    accepted: 'Принят',
    pending: 'На проверке',
    revision: 'Нужны правки',
    flag: 'Сдан флаг, нет отчёта',
    empty: 'Не начата',
};

/** Что показать в ячейке: баллы принятого отчёта, «…» на проверке, «!» правки, «⚑» только флаг, «—» ничего. */
export function cellOf(cell: MatrixCell | undefined): { kind: CellKind; text: string; label: string } {
    if (!cell) return { kind: 'empty', text: '—', label: CELL_TEXT.empty };
    if (cell.status === 4) return { kind: 'accepted', text: cell.points != null ? String(cell.points) : '✓', label: CELL_TEXT.accepted };
    if (cell.status === 1 || cell.status === 2) return { kind: 'pending', text: '…', label: CELL_TEXT.pending };
    if (cell.status === 3) return { kind: 'revision', text: '!', label: CELL_TEXT.revision };
    if (cell.flagSubmitted) return { kind: 'flag', text: '⚑', label: CELL_TEXT.flag };
    return { kind: 'empty', text: '—', label: CELL_TEXT.empty };
}

/** Короткая подпись столбца: первое слово или аббревиатура (полное название — в подсказке и для чтения с экрана). */
export function shortTitle(title: string): string {
    const words = title.replace(/[«»"()]/g, '').split(/\s+/).filter(Boolean);
    if (words.length === 0) return title;
    if (words[0].length <= 10) return words[0];
    return `${words[0].slice(0, 9)}…`;
}

/** Отчёты одного столбца в порядке строк — очередь «Следующая работа» для экрана проверки. */
export function columnQueue(rows: MatrixRow[], laboratoryId: string): string[] {
    return rows.flatMap(row => row.cells.filter(cell => cell.laboratoryId === laboratoryId && cell.reportId).map(cell => cell.reportId!));
}
