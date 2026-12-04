import { Link } from 'react-router-dom';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import type { TeacherHubData } from './hubData';
import { plural } from '../../features/labs/labStatus';
import { weekDeadlines } from '../../features/dashboard/nextSteps';
import { REVIEW_PATH } from '../../features/review/reviewApi';
import { formatTimeAgo } from '../../utils/relativeTime';
import '../../components/HeroPanel/HeroPanel.css';
import './DashboardHub.css';
import { serverNow } from '../../utils/serverClock';

const TEXT = {
    loading: 'Загрузка сводки',
    title: (count: number) => count === 0
        ? 'Очередь проверки пуста'
        : `${count} ${plural(count, ['работа ждёт', 'работы ждут', 'работ ждут'])} проверки`,
    sub: (oldestAgo: string) => `Самая старая сдана ${oldestAgo}. Очередь открывается с неё, после решения — сразу следующая работа.`,
    subEmpty: 'Все сданные работы проверены. Новые отчёты появятся в разделе «Проверка».',
    open: 'Открыть очередь',
    summaryError: 'Не удалось посчитать работы в очереди. Проверьте соединение и попробуйте снова.',
    pendingStat: (long: number, days: number) => long > 0
        ? `ждут проверки, из них ${long} дольше ${days} ${plural(days, ['дня', 'дней', 'дней'])}`
        : 'ждут проверки',
    questionsStat: (count: number) => `${plural(count, ['новый вопрос', 'новых вопроса', 'новых вопросов'])} от студентов`,
    deadlinesStat: (count: number) => `${plural(count, ['срок', 'срока', 'сроков'])} сдачи на этой неделе`,
    acceptedStat: 'отчётов принято из сданных',
    questionsTitle: 'Новые вопросы',
    questionsAll: 'Все вопросы',
    questionsEmpty: 'Новых вопросов нет',
    questionsError: 'Не удалось загрузить вопросы. Попробуйте снова.',
    deadlinesTitle: 'Сроки на неделе',
    deadlinesEmpty: 'На этой неделе сроков нет',
    deadlinesError: 'Не удалось загрузить ваши работы. Попробуйте снова.',
    deadlinesLink: 'Все работы',
    inDays: (days: number) => days <= 0 ? 'сегодня' : `через ${days} ${plural(days, ['день', 'дня', 'дней'])}`,
    fallbackTitle: 'Проверка',
} as const;

const dayDate = new Intl.DateTimeFormat('ru-RU', { weekday: 'short', day: 'numeric', month: 'short' });
const percent = new Intl.NumberFormat('ru-RU', { style: 'percent', maximumFractionDigits: 0 });

const initialsOf = (name: string) => name.split(/\s+/).filter(Boolean).slice(0, 2).map(part => part[0]?.toUpperCase() ?? '').join('') || '?';

function HeroSkeleton() {
    return <SkeletonRegion label={TEXT.loading}>
        <div className="hero-panel dash-hub">
            <div className="dash-hub__row">
                <div><p className="hero-panel__kicker"><Skeleton text width={160} /></p><h2 className="hero-panel__title"><Skeleton text width={320} /></h2></div>
            </div>
            <p className="hero-panel__sub"><Skeleton text width="70%" /></p>
            <div className="dash-stats">
                {Array.from({ length: 4 }, (_, index) => <div key={index} className="hero-panel__glass dash-stat"><Skeleton width={48} height={30} /><Skeleton width="80%" height={14} /></div>)}
            </div>
        </div>
    </SkeletonRegion>;
}

const today = new Intl.DateTimeFormat('ru-RU', { weekday: 'long', day: 'numeric', month: 'long' });
const capitalize = (text: string) => text.charAt(0).toUpperCase() + text.slice(1);

/** «Геройский» блок главной преподавателя: сколько работ ждут, вопросы, сроки недели. */
export function TeacherHero({ summary, questions, labs }: TeacherHubData) {
    const now = serverNow();

    if (summary.loading && !summary.data) return <HeroSkeleton />;
    const data = summary.data;
    const week = weekDeadlines(labs.data?.items ?? [], now);

    return (
        <section className="hero-panel dash-hub" aria-labelledby="dash-hub-title">
            <div className="dash-hub__row">
                <div>
                    <p className="hero-panel__kicker">{capitalize(today.format(now))}</p>
                    <h2 className="hero-panel__title" id="dash-hub-title">{data ? TEXT.title(data.pending) : TEXT.fallbackTitle}</h2>
                </div>
                <Link to={REVIEW_PATH} className="hero-panel__primary dash-hub__cta">{TEXT.open}</Link>
            </div>
            {data ? (
                <p className="hero-panel__sub">
                    {data.pending > 0 && data.oldestPendingAtUtc ? TEXT.sub(formatTimeAgo(data.oldestPendingAtUtc, now)) : TEXT.subEmpty}
                </p>
            ) : <ErrorBanner className="dash-hub__error" error={summary.error} onRetry={summary.reload} />}
            <ul className="dash-stats">
                <li className="hero-panel__glass dash-stat">
                    <span className="dash-stat__value">{data?.pending ?? '—'}</span>
                    <span className="dash-stat__label">{TEXT.pendingStat(data?.pendingLong ?? 0, data?.longWaitDays ?? 5)}</span>
                </li>
                <li className="hero-panel__glass dash-stat">
                    <span className="dash-stat__value">{questions.data?.totalCount ?? '—'}</span>
                    <span className="dash-stat__label">{TEXT.questionsStat(questions.data?.totalCount ?? 0)}</span>
                </li>
                <li className="hero-panel__glass dash-stat">
                    <span className="dash-stat__value">{labs.data ? week.length : '—'}</span>
                    <span className="dash-stat__label">{TEXT.deadlinesStat(week.length)}</span>
                </li>
                <li className="hero-panel__glass dash-stat">
                    <span className="dash-stat__value">{data && data.total > 0 ? percent.format(data.accepted / data.total) : '—'}</span>
                    <span className="dash-stat__label">{TEXT.acceptedStat}</span>
                </li>
            </ul>
        </section>
    );
}

/** Новые (открытые) вопросы студентов — до пяти, от свежих. */
export function TeacherQuestions({ questions }: Pick<TeacherHubData, 'questions'>) {
    const now = serverNow();
    return (
        <section className="dash-card dash-card--wide" aria-labelledby="dash-questions-title">
            <div className="dash-card__head">
                <h2 className="dash-card__title" id="dash-questions-title">{TEXT.questionsTitle}</h2>
                <Link className="dash-card__link" to="/questions">{TEXT.questionsAll}</Link>
            </div>
            {questions.loading ? (
                <SkeletonRegion label={TEXT.loading}>
                    {Array.from({ length: 2 }, (_, index) => <div key={index} className="dash-question"><Skeleton width={36} height={36} /><span className="dash-question__body"><Skeleton width="50%" height={16} /><Skeleton width="80%" height={12} /></span></div>)}
                </SkeletonRegion>
            ) : questions.error ? (
                <ErrorBanner error={questions.error} onRetry={questions.reload} />
            ) : (questions.data?.items ?? []).length === 0 ? (
                <p className="dash-card__empty">{TEXT.questionsEmpty}</p>
            ) : (
                <ul className="dash-questions">
                    {questions.data!.items.map(question => (
                        <li key={question.id}>
                            <Link className="dash-question" to={`/questions/${question.id}`}>
                                <span className="dash-question__avatar" aria-hidden="true">{initialsOf(question.studentFullName)}</span>
                                <span className="dash-question__body">
                                    <span className="dash-question__who">
                                        {question.studentFullName}
                                        {question.groupName && <span className="dash-question__group"> · {question.groupName}</span>}
                                    </span>
                                    <span className="dash-question__text">{question.description}</span>
                                </span>
                                {question.laboratoryTitle && <span className="dash-question__lab">{question.laboratoryTitle}</span>}
                                <time className="dash-question__time" dateTime={question.createdAtUtc}>{formatTimeAgo(question.createdAtUtc, now)}</time>
                            </Link>
                        </li>
                    ))}
                </ul>
            )}
        </section>
    );
}

/** Сроки работ преподавателя на ближайшую неделю. */
export function TeacherWeek({ labs }: Pick<TeacherHubData, 'labs'>) {
    const week = weekDeadlines(labs.data?.items ?? []);
    return (
        <aside className="dash-aside">
            <section className="dash-card" aria-labelledby="dash-week-title">
                <h2 className="dash-card__title" id="dash-week-title">{TEXT.deadlinesTitle}</h2>
                {labs.loading ? (
                    <SkeletonRegion label={TEXT.loading}>
                        {Array.from({ length: 3 }, (_, index) => <div key={index} className="dash-deadline"><span className="dash-deadline__body"><Skeleton width="70%" height={16} /><Skeleton width="40%" height={12} /></span></div>)}
                    </SkeletonRegion>
                ) : labs.error ? (
                    <ErrorBanner error={labs.error} onRetry={labs.reload} />
                ) : week.length === 0 ? (
                    <p className="dash-card__empty">{TEXT.deadlinesEmpty}</p>
                ) : (
                    <ul className="dash-deadlines">
                        {week.map(lab => (
                            <li key={lab.id}>
                                <Link className="dash-deadline" to={`/labs/${lab.id}`}>
                                    <span className="dash-deadline__body">
                                        <span className="dash-deadline__title">{lab.title}</span>
                                        <time className="dash-deadline__date" dateTime={lab.deadlineAtUtc!}>{dayDate.format(new Date(lab.deadlineAtUtc!))}</time>
                                    </span>
                                    <span className={`dash-deadline__chip${lab.days <= 2 ? ' dash-deadline__chip--soon' : ''}`}>{TEXT.inDays(lab.days)}</span>
                                </Link>
                            </li>
                        ))}
                    </ul>
                )}
                <Link className="dash-card__link" to="/labs">{TEXT.deadlinesLink}</Link>
            </section>
        </aside>
    );
}
