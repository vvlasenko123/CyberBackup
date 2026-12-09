import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { labQuestionsPath } from '../../features/questions/labQuestions';
import CopyButton from '../../components/CopyButton/CopyButton';
import { describeDeadline, plural, type StudentLabStatus } from '../../features/labs/labStatus';
import FlagSubmission from './FlagSubmission';
import StandKeyCard from './StandKeyCard';
import { LAB_MOBILE_TEXT, parseCredentials, revisionCommentOf } from './labDetailText';
import type { FlagLock } from './flagAttempts';
import type { MobileHint, MobileLab } from './StudentLabMobile';
import '../../components/HeroPanel/HeroPanel.css';
import LabManualCard from '../../features/labManual/LabManualCard';
import { studentManualUrl } from '../../features/labManual/labManual';
import { serverNow } from '../../utils/serverClock';
import { LinkifiedText } from '../../components/LinkifiedText/LinkifiedText';

/** Карточка работы студента на компьютере (редизайн, макет m05): шапка со сроком и лентой статусов, одна главная кнопка. */
const TEXT = {
    back: 'Лабораторные',
    difficulty: { 1: 'Лёгкая', 2: 'Средняя', 3: 'Сложная' } as Record<number, string>,
    points: (n: number) => `${n} ${plural(n, ['балл', 'балла', 'баллов'])}`,
    upload: 'Сдать отчёт',
    uploadFix: 'Загрузить исправленную версию',
    openReport: 'Открыть отчёт',
    fileHint: 'PDF или DOCX, до 10 МБ',
    reportHint: 'История версий и комментарий преподавателя',
    deadlinePassed: (date: string) => `Срок сдачи истёк ${date}. Напишите преподавателю.`,
    trackLabel: 'Ход работы',
    steps: { flag: 'Флаг', submit: 'Сдать отчёт', submitted: 'Отчёт сдан', review: 'На проверке', revision: 'Нужны правки', accepted: 'Принят' },
    legend: 'Легенда',
    task: 'Задание',
    goal: 'Цель',
    selectable: 'Текст можно выделять и копировать: к отчёту ведёт только кнопка.',
    hints: 'Подсказки',
    hintTitle: (n: number, title: string | null) => (title ? `Подсказка ${n} · «${title}»` : `Подсказка ${n}`),
    hintFree: 'Открыть',
    hintPaid: (n: number) => `Открыть за −${n} ${plural(n, ['балл', 'балла', 'баллов'])}`,
    penalty: (n: number) => `−${n} ${plural(n, ['балл', 'балла', 'баллов'])}`,
    hintPaidNote: 'Цена видна до открытия. Перед открытием спросим подтверждение.',
    hintOpened: (penalty: number) => penalty > 0 ? `Открыта · −${penalty}` : 'Открыта · бесплатно',
    opening: 'Открываем…',
    stand: 'Учебный стенд',
    flag: 'Сдача флага',
    question: 'Вопрос по работе',
    questionHint: 'Вопрос уйдёт преподавателю с названием этой работы.',
    ask: 'Задать вопрос',
    myQuestions: 'Мои вопросы по этой работе',
} as const;

const deadlineDate = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' });

type StepState = 'done' | 'current' | 'warning' | 'todo';

function workStatus(lab: MobileLab): StudentLabStatus {
    if (lab.flagAlreadySubmitted || lab.reportStatus === 4) return 3;
    if (lab.reportStatus === 1 || lab.reportStatus === 2) return 2;
    if (lab.reportStatus === 3) return 4;
    return 0;
}

/** Лента «Флаг → Отчёт сдан → На проверке → Принят»; при правках третий шаг — «Нужны правки». */
function trackOf(lab: Pick<MobileLab, 'hasFlag' | 'flagAlreadySubmitted' | 'reportStatus'>): { key: string; label: string; state: StepState }[] {
    const status = lab.reportStatus;
    const steps: { key: string; label: string; state: StepState }[] = [];
    if (lab.hasFlag) steps.push({ key: 'flag', label: TEXT.steps.flag, state: lab.flagAlreadySubmitted ? 'done' : 'current' });
    // До сдачи шаг — задача «Сдать отчёт», а не свершившееся «Отчёт сдан» (проверка на стенде 09.12)
    steps.push({ key: 'submitted', label: status >= 1 ? TEXT.steps.submitted : TEXT.steps.submit, state: status >= 1 ? 'done' : lab.hasFlag && !lab.flagAlreadySubmitted ? 'todo' : 'current' });
    steps.push(status === 3
        ? { key: 'review', label: TEXT.steps.revision, state: 'warning' }
        : { key: 'review', label: TEXT.steps.review, state: status === 4 ? 'done' : status === 1 || status === 2 ? 'current' : 'todo' });
    steps.push({ key: 'accepted', label: TEXT.steps.accepted, state: status === 4 ? 'done' : 'todo' });
    return steps;
}

type Props = {
    lab: MobileLab;
    hints: MobileHint[];
    flagLock: FlagLock | null;
    openingHintId: string | null;
    hintError: string | null;
    onRequestHint: (hint: MobileHint) => void;
    onFlagAccepted: (earnedPoints: number) => void;
};

export default function StudentLabDesktop({ lab, hints, flagLock, openingHintId, hintError, onRequestHint, onFlagAccepted }: Props) {
    const navigate = useNavigate();
    const [now] = useState(serverNow);
    const deadline = describeDeadline(lab.deadlineAtUtc, workStatus(lab), now);
    const deadlinePassed = Boolean(lab.deadlineAtUtc && new Date(lab.deadlineAtUtc).getTime() < now.getTime());
    const credentials = lab.credentials ? parseCredentials(lab.credentials) : null;
    const sortedHints = hints.slice().sort((a, b) => a.orderNumber - b.orderNumber);
    const hasReport = lab.reportStatus >= 1;
    // Одна главная кнопка по состоянию: сдать, загрузить исправление или открыть отчёт
    // После срока новую версию не принять: кнопка ведёт к отчёту и комментарию, а не к форме, которая получит отказ
    const actionLabel = lab.reportStatus === 3 && !deadlinePassed && lab.allowReportUpload ? TEXT.uploadFix
        : hasReport ? TEXT.openReport : TEXT.upload;
    const uploadBlocked = !hasReport && deadlinePassed;
    const revisionComment = revisionCommentOf(lab);
    const openReport = () => navigate(`/labs/${lab.id}/report`, { state: { labTitle: lab.title, deadlineAtUtc: lab.deadlineAtUtc } });

    return (
        <div className="lab-detail-page lab-d">
            <nav className="lab-detail-breadcrumb" aria-label="Навигация">
                <button className="lab-detail-breadcrumb-link" onClick={() => navigate('/labs')}>{TEXT.back}</button>
                <span className="lab-detail-breadcrumb-sep" aria-hidden="true">/</span>
                <span className="lab-detail-breadcrumb-current" aria-current="page">{lab.title}</span>
            </nav>

            <section className="hero-panel lab-d-hero" aria-labelledby="lab-d-title">
                <div className="lab-d-hero__top">
                    <div className="lab-d-hero__copy">
                        {lab.block && <p className="hero-panel__kicker">{lab.block}</p>}
                        <h2 className="hero-panel__title" id="lab-d-title">{lab.title}</h2>
                        <ul className="lab-d-chips">
                            {deadline && (
                                <li className={`lab-d-chip lab-d-chip--${deadline.tone}`}>
                                    <time dateTime={deadline.dateTime}>{deadline.label}</time>
                                </li>
                            )}
                            <li className="lab-d-chip">{TEXT.difficulty[lab.difficulty] ?? TEXT.difficulty[1]}</li>
                            <li className="lab-d-chip">{TEXT.points(lab.maxPoints)}</li>
                        </ul>
                    </div>
                    {/* Отчёт на проверке, принятый или возвращённый без пересдачи тоже открывается: там история и комментарий */}
                    {(lab.allowReportUpload || hasReport) && (
                        <div className="lab-d-hero__action">
                            <button type="button" className="hero-panel__primary lab-d-hero__button" onClick={openReport} disabled={uploadBlocked}>
                                {actionLabel}
                            </button>
                            <span className="lab-d-hero__hint">
                                {deadlinePassed && lab.deadlineAtUtc && (uploadBlocked || lab.reportStatus === 3)
                                    ? TEXT.deadlinePassed(deadlineDate.format(new Date(lab.deadlineAtUtc)))
                                    : actionLabel === TEXT.openReport ? TEXT.reportHint : TEXT.fileHint}
                            </span>
                        </div>
                    )}
                </div>
                <ol className="lab-d-track" aria-label={TEXT.trackLabel}>
                    {trackOf(lab).map((step, index) => (
                        <li key={step.key} className={`lab-d-track__step lab-d-track__step--${step.state}`}
                            aria-current={step.state === 'current' || step.state === 'warning' ? 'step' : undefined}>
                            <span className="lab-d-track__num" aria-hidden="true">{step.state === 'done' ? '✓' : index + 1}</span>
                            {step.label}
                        </li>
                    ))}
                </ol>
            </section>

            <div className="lab-detail-content">
                <div className="lab-detail-main">
                    {revisionComment && (
                        <section className="lab-d-card lab-d-card--revision" aria-labelledby="lab-d-revision">
                            <h3 className="lab-d-card__title" id="lab-d-revision">{LAB_MOBILE_TEXT.teacherComment}</h3>
                            <LinkifiedText as="p" className="lab-d-card__text" text={`«${revisionComment}»`} />
                        </section>
                    )}
                    {lab.narrative && (
                        <section className="lab-d-card lab-d-card--legend" aria-labelledby="lab-d-legend">
                            <h3 className="lab-d-card__title" id="lab-d-legend">{TEXT.legend}</h3>
                            <p className="lab-d-card__text">{lab.narrative}</p>
                        </section>
                    )}

                    {(lab.description || lab.goal) && (
                        <section className="lab-d-card" aria-labelledby="lab-d-task">
                            <h3 className="lab-d-card__title" id="lab-d-task">{TEXT.task}</h3>
                            {lab.description && <LinkifiedText as="p" className="lab-d-card__text lab-detail-task-description" text={lab.description} />}
                            {lab.goal && <p className="lab-d-card__text"><strong>{TEXT.goal}:</strong> <LinkifiedText as="span" text={lab.goal} /></p>}
                            <p className="lab-d-card__note">{TEXT.selectable}</p>
                        </section>
                    )}

                    {lab.manual && <LabManualCard manual={lab.manual} url={studentManualUrl(lab.id)} className="lab-d-card"
                        titleClassName="lab-d-card__title" />}

                    {sortedHints.length > 0 && (
                        <section className="lab-d-card" aria-labelledby="lab-d-hints">
                            <h3 className="lab-d-card__title" id="lab-d-hints">{TEXT.hints}</h3>
                            {hintError && <p className="lab-detail-hint-error" role="alert">{hintError}</p>}
                            <ul className="lab-d-hints">
                                {sortedHints.map(hint => (
                                    <li key={hint.id} className="lab-d-hint">
                                        <div className="lab-d-hint__body">
                                            <span className="lab-d-hint__title">{TEXT.hintTitle(hint.orderNumber, hint.title)}</span>
                                            {hint.isOpened
                                                ? <span className="lab-d-hint__text">{hint.text}</span>
                                                : hint.penaltyPoints > 0 && <>
                                                    <span className="lab-d-chip lab-d-chip--warning">{TEXT.penalty(hint.penaltyPoints)}</span>
                                                    <span className="lab-d-hint__note">{TEXT.hintPaidNote}</span>
                                                </>}
                                        </div>
                                        {hint.isOpened ? (
                                            <span className="lab-d-chip lab-d-chip--success">{TEXT.hintOpened(hint.penaltyPoints)}</span>
                                        ) : (
                                            <button type="button" className="lab-d-hint__open" onClick={() => onRequestHint(hint)}
                                                disabled={openingHintId === hint.id}
                                                aria-label={`${TEXT.hintTitle(hint.orderNumber, hint.title)}: ${hint.penaltyPoints > 0 ? TEXT.hintPaid(hint.penaltyPoints) : TEXT.hintFree}`}>
                                                {openingHintId === hint.id ? TEXT.opening : hint.penaltyPoints > 0 ? TEXT.hintPaid(hint.penaltyPoints) : TEXT.hintFree}
                                            </button>
                                        )}
                                    </li>
                                ))}
                            </ul>
                        </section>
                    )}
                </div>

                <aside className="lab-detail-sidebar">
                    {(lab.environmentUrl || lab.credentials) && (
                        <section className="lab-detail-sidebar-card" aria-labelledby="lab-d-stand">
                            <h3 className="lab-d-card__title" id="lab-d-stand">{TEXT.stand}</h3>
                            {lab.environmentUrl && (
                                <div className="lab-d-copy">
                                    <span className="lab-d-copy__label">{LAB_MOBILE_TEXT.standUrl}:</span>
                                    <a className="lab-d-copy__value" href={lab.environmentUrl} title={lab.environmentUrl} target="_blank" rel="noopener noreferrer">{lab.environmentUrl}</a>
                                    <CopyButton value={lab.environmentUrl} label={LAB_MOBILE_TEXT.standUrl.toLowerCase()} />
                                </div>
                            )}
                            {lab.credentials && <span className="lab-d-copy__label">{LAB_MOBILE_TEXT.credentials}:</span>}
                            {credentials ? (
                                <div className="lab-d-copy-pair">
                                    <div className="lab-d-copy" title={LAB_MOBILE_TEXT.login}>
                                        <span className="lab-d-copy__value">{credentials.login}</span>
                                        <CopyButton value={credentials.login} label={LAB_MOBILE_TEXT.login.toLowerCase()} />
                                    </div>
                                    <div className="lab-d-copy" title={LAB_MOBILE_TEXT.password}>
                                        <span className="lab-d-copy__value">{credentials.password}</span>
                                        <CopyButton value={credentials.password} label={LAB_MOBILE_TEXT.password.toLowerCase()} />
                                    </div>
                                </div>
                            ) : lab.credentials && (
                                <div className="lab-d-copy">
                                    <span className="lab-d-copy__value">{lab.credentials}</span>
                                    <CopyButton value={lab.credentials} label={LAB_MOBILE_TEXT.credentials.toLowerCase()} />
                                </div>
                            )}
                        </section>
                    )}

                    {lab.hasFlag && lab.flagMode === 1 && <StandKeyCard standKey={lab.standKey ?? null} flagTemplate={lab.flagTemplate ?? null} />}

                    {lab.hasFlag && (
                        <section className="lab-detail-sidebar-card lab-detail-flag" aria-labelledby="lab-detail-flag-title">
                            <h3 className="lab-d-card__title" id="lab-detail-flag-title">{TEXT.flag}</h3>
                            <FlagSubmission key={lab.id} labId={lab.id} alreadySubmitted={lab.flagAlreadySubmitted} earnedPoints={lab.earnedPoints}
                                initialAttempts={lab.flagAttempts ?? null} initialLock={flagLock} onAccepted={onFlagAccepted} />
                        </section>
                    )}

                    <section className="lab-detail-sidebar-card" aria-labelledby="lab-d-question">
                        <h3 className="lab-d-card__title" id="lab-d-question">{TEXT.question}</h3>
                        <p className="lab-d-card__note">{TEXT.questionHint}</p>
                        <button type="button" className="lab-detail-btn-outline lab-d-ask"
                            onClick={() => navigate(`/questions/new?labId=${encodeURIComponent(lab.id)}`)}>{TEXT.ask}</button>
                        <Link className="lab-d-questions-link" to={labQuestionsPath(lab.id)} state={{ labTitle: lab.title }}>{TEXT.myQuestions}</Link>
                    </section>
                </aside>
            </div>
        </div>
    );
}
