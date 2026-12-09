import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { labQuestionsPath } from '../../features/questions/labQuestions';
import CopyButton from '../../components/CopyButton/CopyButton';
import { MobileActionBar, MobileBackBar } from '../../components/MobileUi/MobileUi';
import { Icon } from '../../components/Icon';
import { describeDeadline, type StudentLabStatus } from '../../features/labs/labStatus';
import FlagSubmission from './FlagSubmission';
import StandKeyCard from './StandKeyCard';
import { LAB_MOBILE_TEXT, parseCredentials } from './labDetailText';
import type { FlagAttempts, FlagLock } from './flagAttempts';
import '../../components/MobileUi/MobileUi.css';
import LabManualCard from '../../features/labManual/LabManualCard';
import { studentManualUrl, type LabManual } from '../../features/labManual/labManual';
import { serverNow } from '../../utils/serverClock';
import { LinkifiedText } from '../../components/LinkifiedText/LinkifiedText';
import { revisionCommentOf } from './labDetailText';

export type MobileHint = { id: string; orderNumber: number; title: string | null; penaltyPoints: number; isOpened: boolean; text: string | null };

export type MobileLab = {
    id: string;
    title: string;
    description: string;
    narrative: string;
    goal: string;
    environmentUrl: string | null;
    credentials: string | null;
    difficulty: 1 | 2 | 3;
    block: string;
    maxPoints: number;
    earnedPoints: number;
    hasFlag: boolean;
    flagAlreadySubmitted: boolean;
    flagMode?: 0 | 1;
    flagTemplate?: string | null;
    standKey?: string | null;
    reportStatus: number;
    allowReportUpload: boolean;
    deadlineAtUtc: string | null;
    flagAttempts?: FlagAttempts | null;
    /** Методичка к заданию; null — без методички */
    manual?: LabManual | null;
    /** Отчёт студента; teacherComment — последний комментарий преподавателя */
    report?: { teacherComment?: string | null } | null;
};

type Props = {
    lab: MobileLab;
    hints: MobileHint[];
    flagLock: FlagLock | null;
    openingHintId: string | null;
    hintError: string | null;
    onRequestHint: (hint: MobileHint) => void;
    onFlagAccepted: (earnedPoints: number) => void;
};

const DIFFICULTY: Record<number, { label: string; tone: string }> = {
    1: { label: 'Лёгкая', tone: 'success' },
    2: { label: 'Средняя', tone: 'warning' },
    3: { label: 'Сложная', tone: 'danger' },
};

const deadlineDate = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' });

/** Статус работы для подписи срока: та же шкала, что в списке (StudentLaboratoryStatus). */
function workStatus(lab: MobileLab): StudentLabStatus {
    if (lab.flagAlreadySubmitted || lab.reportStatus === 4) return 3;
    if (lab.reportStatus === 1 || lab.reportStatus === 2) return 2;
    if (lab.reportStatus === 3) return 4;
    return 1;
}

function ReportBanner({ lab }: { lab: MobileLab }) {
    if (lab.flagAlreadySubmitted) {
        return (
            <div className="lab-m-banner lab-m-banner--success" role="status">
                <Icon name="checkCircle" size={24} />
                <div><p className="lab-m-banner__title">{LAB_MOBILE_TEXT.flagAccepted}</p>
                    <p className="lab-m-banner__text">{LAB_MOBILE_TEXT.pointsEarned(lab.earnedPoints)}</p></div>
            </div>
        );
    }
    if (lab.reportStatus === 4) {
        return (
            <div className="lab-m-banner lab-m-banner--success" role="status">
                <Icon name="checkCircle" size={24} />
                <div><p className="lab-m-banner__title">{LAB_MOBILE_TEXT.reportAccepted}</p>
                    <p className="lab-m-banner__text">{LAB_MOBILE_TEXT.pointsEarned(lab.earnedPoints)}</p></div>
            </div>
        );
    }
    if (lab.reportStatus === 3) {
        const comment = revisionCommentOf(lab);
        return (
            <div className="lab-m-banner lab-m-banner--warning" role="status">
                <Icon name="alertCircle" size={24} />
                <div><p className="lab-m-banner__title">{LAB_MOBILE_TEXT.reportRevision}</p>
                    {comment ? (
                        <>
                            <p className="lab-m-banner__label">{LAB_MOBILE_TEXT.teacherComment}</p>
                            <LinkifiedText as="p" className="lab-m-banner__text lab-m-banner__quote" text={`«${comment}»`} />
                        </>
                    ) : <p className="lab-m-banner__text">{LAB_MOBILE_TEXT.reportRevisionHint}</p>}
                </div>
            </div>
        );
    }
    if (lab.reportStatus === 1 || lab.reportStatus === 2) {
        return (
            <div className="lab-m-banner lab-m-banner--info" role="status">
                <Icon name="clock" size={24} />
                <div><p className="lab-m-banner__title">{LAB_MOBILE_TEXT.reportPending}</p>
                    <p className="lab-m-banner__text">{LAB_MOBILE_TEXT.reportPendingHint}</p></div>
            </div>
        );
    }
    return null;
}

function CopyRow({ label, value }: { label: string; value: string }) {
    return (
        <div className="lab-m-copy-row">
            <span className="lab-m-copy-row__text"><span className="lab-m-copy-row__label">{label}</span> <code>{value}</code></span>
            <CopyButton value={value} label={label.toLowerCase()} />
        </div>
    );
}

/**
 * Карточка работы студента на телефоне (CB-23, макет 121): «Назад», бейджи, баннер результата, задание, легенда,
 * учебный стенд с копированием, ключ стенда (CB-18), подсказки со штрафом, флаг (CB-19) и закреплённая кнопка отчёта.
 */
export default function StudentLabMobile({ lab, hints, flagLock, openingHintId, hintError, onRequestHint, onFlagAccepted }: Props) {
    const navigate = useNavigate();
    const difficulty = DIFFICULTY[lab.difficulty] ?? DIFFICULTY[1];
    // Время открытия экрана: срок сравнивается с ним, а не пересчитывается на каждой перерисовке
    const [now] = useState(serverNow);
    const deadline = describeDeadline(lab.deadlineAtUtc, workStatus(lab), now);
    const deadlinePassed = Boolean(lab.deadlineAtUtc && new Date(lab.deadlineAtUtc).getTime() < now.getTime());
    const credentials = lab.credentials ? parseCredentials(lab.credentials) : null;
    const reportPath = `/labs/${lab.id}/report`;
    const openReport = () => navigate(reportPath, { state: { labTitle: lab.title, deadlineAtUtc: lab.deadlineAtUtc } });
    const hasReport = lab.reportStatus > 0;
    const sortedHints = hints.slice().sort((a, b) => a.orderNumber - b.orderNumber);

    return (
        <div className="lab-m">
            <MobileBackBar label={LAB_MOBILE_TEXT.back} onBack={() => navigate('/labs')} />

            <header className="lab-m-head">
                <h1 className="lab-m-title">{lab.title}</h1>
                <ul className="lab-m-badges">
                    <li className={`lab-m-badge lab-m-badge--${difficulty.tone}`}>{difficulty.label}</li>
                    <li className="lab-m-badge">{LAB_MOBILE_TEXT.points(lab.maxPoints)}</li>
                    {lab.block && <li className="lab-m-badge">{LAB_MOBILE_TEXT.block(lab.block)}</li>}
                    {deadline && (
                        <li className={`lab-m-badge lab-m-badge--${deadline.tone}`}>
                            <time dateTime={deadline.dateTime}>{deadline.label}</time>
                        </li>
                    )}
                </ul>
            </header>

            <ReportBanner lab={lab} />

            {(lab.description || lab.goal) && (
                <section className="lab-m-section" aria-labelledby="lab-m-task">
                    <h2 className="lab-m-h2" id="lab-m-task">{LAB_MOBILE_TEXT.task}</h2>
                    {lab.description && <LinkifiedText as="p" className="lab-m-text" text={lab.description} />}
                    {lab.goal && <p className="lab-m-text"><strong>{LAB_MOBILE_TEXT.goal}:</strong> <LinkifiedText as="span" text={lab.goal} /></p>}
                </section>
            )}

            {lab.manual && <LabManualCard manual={lab.manual} url={studentManualUrl(lab.id)} className="lab-m-card"
                titleClassName="lab-m-card__title" headingLevel="h2" />}

            {lab.narrative && (
                <section className="lab-m-card" aria-labelledby="lab-m-legend">
                    <h2 className="lab-m-card__title" id="lab-m-legend">{LAB_MOBILE_TEXT.legend}</h2>
                    <p className="lab-m-card__text">{lab.narrative}</p>
                </section>
            )}

            {(lab.environmentUrl || lab.credentials) && (
                <section className="lab-m-card" aria-labelledby="lab-m-stand">
                    <h2 className="lab-m-card__title" id="lab-m-stand">{LAB_MOBILE_TEXT.stand}</h2>
                    {lab.environmentUrl && (
                        <div className="lab-m-copy-row">
                            <a className="lab-m-link" href={lab.environmentUrl} target="_blank" rel="noopener noreferrer">{lab.environmentUrl}</a>
                            <CopyButton value={lab.environmentUrl} label={LAB_MOBILE_TEXT.standUrl.toLowerCase()} />
                        </div>
                    )}
                    {credentials ? (
                        <>
                            <CopyRow label={LAB_MOBILE_TEXT.login} value={credentials.login} />
                            <CopyRow label={LAB_MOBILE_TEXT.password} value={credentials.password} />
                        </>
                    ) : lab.credentials && <CopyRow label={LAB_MOBILE_TEXT.credentials} value={lab.credentials} />}
                </section>
            )}

            {lab.hasFlag && lab.flagMode === 1 && <StandKeyCard standKey={lab.standKey ?? null} flagTemplate={lab.flagTemplate ?? null} />}

            {sortedHints.length > 0 && (
                <section className="lab-m-section" aria-labelledby="lab-m-hints">
                    <h2 className="lab-m-h2" id="lab-m-hints">{LAB_MOBILE_TEXT.hints}</h2>
                    {hintError && <p className="lab-m-error" role="alert">{hintError}</p>}
                    <ul className="lab-m-hints">
                        {sortedHints.map(hint => (
                            <li key={hint.id}>
                                {hint.isOpened ? (
                                    <div className="lab-m-card lab-m-hint-open">
                                        <p className="lab-m-card__title">{LAB_MOBILE_TEXT.hintTitle(hint.orderNumber, hint.title)}</p>
                                        <p className="lab-m-card__text">{hint.text}</p>
                                    </div>
                                ) : (
                                    <button type="button" className="lab-m-hint" onClick={() => onRequestHint(hint)}
                                        disabled={openingHintId !== null}>
                                        <span>{openingHintId === hint.id ? LAB_MOBILE_TEXT.opening : LAB_MOBILE_TEXT.openHint(hint.orderNumber)}</span>
                                        <span className={`lab-m-hint__cost${hint.penaltyPoints > 0 ? ' lab-m-hint__cost--paid' : ''}`}>
                                            {hint.penaltyPoints > 0 ? LAB_MOBILE_TEXT.hintPenalty(hint.penaltyPoints) : LAB_MOBILE_TEXT.hintFree}
                                        </span>
                                    </button>
                                )}
                            </li>
                        ))}
                    </ul>
                </section>
            )}

            {/* Принятый флаг уже показан баннером сверху — форму сдачи не дублируем */}
            {lab.hasFlag && !lab.flagAlreadySubmitted && (
                <section className="lab-m-card lab-detail-flag" aria-labelledby="lab-m-flag">
                    <h2 className="lab-m-card__title" id="lab-m-flag">{LAB_MOBILE_TEXT.flag}</h2>
                    <FlagSubmission key={lab.id} labId={lab.id} alreadySubmitted={lab.flagAlreadySubmitted} earnedPoints={lab.earnedPoints}
                        initialAttempts={lab.flagAttempts ?? null} initialLock={flagLock} onAccepted={onFlagAccepted} />
                </section>
            )}

            <button type="button" className="m-btn m-btn--secondary"
                onClick={() => navigate(`/questions/new?labId=${encodeURIComponent(lab.id)}`)}>
                {LAB_MOBILE_TEXT.ask}
            </button>
            <Link className="lab-m-questions-link" to={labQuestionsPath(lab.id)} state={{ labTitle: lab.title }}>{LAB_MOBILE_TEXT.myQuestions}</Link>

            {lab.allowReportUpload ? (
                <MobileActionBar note={deadlinePassed && lab.deadlineAtUtc
                    ? LAB_MOBILE_TEXT.deadlinePassed(deadlineDate.format(new Date(lab.deadlineAtUtc))) : undefined}>
                    {/* После срока возвращённый отчёт всё равно открывается: там комментарий преподавателя и история */}
                    <button type="button" className="m-btn m-btn--primary" onClick={openReport} disabled={deadlinePassed && !hasReport}>
                        {deadlinePassed && hasReport ? LAB_MOBILE_TEXT.openReport
                            : lab.reportStatus === 3 ? LAB_MOBILE_TEXT.uploadFix : LAB_MOBILE_TEXT.upload}
                    </button>
                </MobileActionBar>
            ) : lab.reportStatus > 0 && (
                <MobileActionBar>
                    <button type="button" className="m-btn m-btn--primary" onClick={openReport}>{LAB_MOBILE_TEXT.openReport}</button>
                </MobileActionBar>
            )}
        </div>
    );
}
