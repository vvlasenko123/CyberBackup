import { Link } from 'react-router-dom';
import { serverNow } from '../../utils/serverClock';
import './QuestionLabCard.css';

/** Работа, к которой привязан вопрос (С10, макет m15), и её состояние у автора вопроса. */
export type QuestionLaboratory = {
    id: string;
    title: string;
    block: string;
    deadlineAtUtc: string | null;
    hasFlag: boolean;
    flagSubmitted: boolean;
    reportId: string | null;
    reportStatus: number | null;
};

const TEXT = {
    title: 'Работа',
    openWork: 'Открыть работу',
    openReport: 'Открыть отчёт',
    deadline: (date: string) => `срок ${date}`,
    deadlinePassed: (date: string) => `срок прошёл ${date}`,
    noDeadline: 'без срока',
    flagDone: 'Флаг сдан',
    flagMissing: 'Флаг не сдан',
    reportNone: 'Отчёта нет',
    report: { 1: 'Отчёт на проверке', 2: 'Отчёт на проверке', 3: 'Отчёт на правках', 4: 'Отчёт принят' } as Record<number, string>,
    titleOnly: 'Работа указана названием',
} as const;

const shortDate = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short' });

function deadlineLabel(iso: string | null): { text: string; passed: boolean } {
    if (!iso) return { text: TEXT.noDeadline, passed: false };
    const date = new Date(iso);
    if (Number.isNaN(date.getTime())) return { text: TEXT.noDeadline, passed: false };
    const passed = date.getTime() < serverNow().getTime();
    return { text: (passed ? TEXT.deadlinePassed : TEXT.deadline)(shortDate.format(date)), passed };
}

type Props = {
    laboratory: QuestionLaboratory | null | undefined;
    /** Название из старых вопросов без привязки по идентификатору */
    fallbackTitle: string | null;
    isTeacher: boolean;
};

export function QuestionLabCard({ laboratory, fallbackTitle, isTeacher }: Props) {
    if (!laboratory) {
        if (!fallbackTitle) return null;
        return (
            <section className="qlab" aria-labelledby="qlab-title">
                <h2 className="qlab__kicker" id="qlab-title">{TEXT.title}</h2>
                <p className="qlab__name">{fallbackTitle}</p>
                <p className="qlab__meta">{TEXT.titleOnly}</p>
            </section>
        );
    }

    const deadline = deadlineLabel(laboratory.deadlineAtUtc);
    const reportText = laboratory.reportStatus && TEXT.report[laboratory.reportStatus] ? TEXT.report[laboratory.reportStatus] : TEXT.reportNone;
    return (
        <section className="qlab" aria-labelledby="qlab-title">
            <h2 className="qlab__kicker" id="qlab-title">{TEXT.title}</h2>
            <p className="qlab__name">{laboratory.title}</p>
            <p className={`qlab__meta${deadline.passed ? ' qlab__meta--passed' : ''}`}>
                {[laboratory.block, deadline.text].filter(Boolean).join(' · ')}
            </p>
            {isTeacher && (
                <ul className="qlab__chips" aria-label="Состояние работы у студента">
                    {laboratory.hasFlag && (
                        <li className={`qlab__chip ${laboratory.flagSubmitted ? 'qlab__chip--ok' : 'qlab__chip--muted'}`}>
                            {laboratory.flagSubmitted ? TEXT.flagDone : TEXT.flagMissing}
                        </li>
                    )}
                    <li className={`qlab__chip ${laboratory.reportStatus === 4 ? 'qlab__chip--ok' : laboratory.reportStatus ? 'qlab__chip--info' : 'qlab__chip--muted'}`}>
                        {reportText}
                    </li>
                </ul>
            )}
            <div className="qlab__actions">
                <Link className="qlab__btn" to={`/labs/${laboratory.id}`}>{TEXT.openWork}</Link>
                {isTeacher && laboratory.reportId && (
                    <Link className="qlab__btn" to={`/teacher/reports/${laboratory.reportId}`}>{TEXT.openReport}</Link>
                )}
            </div>
        </section>
    );
}
