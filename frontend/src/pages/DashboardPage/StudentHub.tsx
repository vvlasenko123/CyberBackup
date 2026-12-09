import { Link } from 'react-router-dom';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import { useApiResource, type ApiResource } from '../../hooks/useApiResource';
import type { Paged } from './hubData';
import { plural } from '../../features/labs/labStatus';
import {
    buildNextSteps, greeting, NEXT_LIMIT, nextTitle, upcomingDeadlines,
    type HubGradebookLab, type HubLab, type HubQuestion,
} from '../../features/dashboard/nextSteps';
import '../../components/HeroPanel/HeroPanel.css';
import './DashboardHub.css';
import { serverNow } from '../../utils/serverClock';
import { LinkifiedText } from '../../components/LinkifiedText/LinkifiedText';

const TEXT = {
    loading: 'Собираем ваши дела',
    errorTitle: 'Дальше',
    sub: 'Сначала то, что ждёт исправления, потом ближайший срок. Всё остальное — в разделе «Лабораторные».',
    doneTitle: 'Срочных дел нет',
    doneSub: 'Правок, сроков на этой неделе и новых ответов нет. Следующую работу можно начать в «Лабораторных».',
    doneAction: 'Открыть лабораторные',
    more: (count: number) => `Ещё ${count} ${plural(count, ['дело', 'дела', 'дел'])} — в «Лабораторных»`,
    labsError: 'Не удалось загрузить ваши работы. Проверьте соединение и попробуйте снова.',
    questionsError: 'Не удалось проверить ответы на вопросы.',
    retry: 'Повторить',
    deadlinesTitle: 'Ближайшие сроки',
    deadlinesEmpty: 'Сроков впереди нет',
    deadlinesLink: 'Все сроки в календаре',
    days: (days: number) => days <= 0 ? 'сегодня' : `${days} ${plural(days, ['день', 'дня', 'дней'])}`,
    progressTitle: 'Мой прогресс',
    progressError: 'Не удалось загрузить прогресс. Проверьте соединение и попробуйте снова.',
    of: (max: number) => `из ${max} ${plural(max, ['балла', 'баллов', 'баллов'])}`,
    accepted: (done: number, total: number) => `Выполнено ${done} из ${total} ${plural(total, ['работы', 'работ', 'работ'])}`,
    rank: (rank: number) => `${rank}-е место в группе`,
} as const;

const HUB_QUESTIONS_URL = '/public/api/v1/questions/my?page=1&pageSize=20';
const HUB_GRADEBOOK_URL = '/public/api/v1/gradebook/my';

interface Gradebook { laboratories: HubGradebookLab[] }
interface Progress { completedLaboratories: number; totalLaboratories: number; earnedPoints: number; progressPercent: number }
interface Leaderboard { currentUserRank: number }

const dayDate = new Intl.DateTimeFormat('ru-RU', { weekday: 'short', day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });

function NextStepsSkeleton() {
    return <SkeletonRegion label={TEXT.loading}>
        <div className="hero-panel dash-hub">
            <p className="hero-panel__kicker"><Skeleton text width={160} /></p>
            <h2 className="hero-panel__title"><Skeleton text width={260} /></h2>
            <p className="hero-panel__sub"><Skeleton text width="70%" /></p>
            <div className="dash-next">
                {Array.from({ length: NEXT_LIMIT }, (_, index) => (
                    <div key={index} className="hero-panel__glass dash-next__card">
                        <Skeleton width={110} height={24} />
                        <Skeleton width="70%" height={20} />
                        <Skeleton width="90%" height={14} />
                        <Skeleton width={180} height={40} />
                    </div>
                ))}
            </div>
        </div>
    </SkeletonRegion>;
}

/** «Геройский» блок главной студента: что сделать сейчас. */
export function StudentNextSteps({ labs }: { labs: ApiResource<Paged<HubLab>> }) {
    const questions = useApiResource<Paged<HubQuestion>>(HUB_QUESTIONS_URL, TEXT.questionsError);
    // Комментарий к правкам — из ведомости; без неё карточка просто без цитаты
    const gradebook = useApiResource<Gradebook>(HUB_GRADEBOOK_URL, '');
    const name = localStorage.getItem('user_name');
    const now = serverNow();

    if (labs.loading && !labs.data) return <NextStepsSkeleton />;

    if (!labs.data) {
        return <section className="hero-panel dash-hub" aria-labelledby="dash-hub-title">
            <p className="hero-panel__kicker">{greeting(now, name)}</p>
            <h2 className="hero-panel__title" id="dash-hub-title">{TEXT.errorTitle}</h2>
            <ErrorBanner className="dash-hub__error" error={labs.error} onRetry={labs.reload} />
        </section>;
    }

    const steps = buildNextSteps(labs.data.items ?? [], questions.data?.items ?? [], gradebook.data?.laboratories ?? [], now);
    const visible = steps.slice(0, NEXT_LIMIT);
    const rest = steps.length - visible.length;

    return (
        <section className="hero-panel dash-hub" aria-labelledby="dash-hub-title">
            <p className="hero-panel__kicker">{greeting(now, name)}</p>
            <h2 className="hero-panel__title" id="dash-hub-title">{steps.length ? nextTitle(steps.length) : TEXT.doneTitle}</h2>
            <p className="hero-panel__sub">{steps.length ? TEXT.sub : TEXT.doneSub}</p>
            {visible.length > 0 ? (
                <ol className="dash-next">
                    {visible.map((step, index) => (
                        <li key={step.key} className={`hero-panel__glass dash-next__card dash-next__card--${step.kind}`}>
                            <div className="dash-next__head">
                                <span className={`dash-next__badge dash-next__badge--${step.kind}`}>{step.badge}</span>
                                {step.meta && <span className="dash-next__meta">{step.meta}</span>}
                            </div>
                            <h3 className="dash-next__title">{step.title}</h3>
                            <LinkifiedText as="p" className="dash-next__detail" text={step.detail} />
                            <Link to={step.to} className={index === 0 ? 'hero-panel__primary dash-next__action' : 'hero-panel__secondary dash-next__action'}>
                                {step.action}
                            </Link>
                        </li>
                    ))}
                </ol>
            ) : (
                <Link to="/labs" className="hero-panel__primary dash-hub__done">{TEXT.doneAction}</Link>
            )}
            {rest > 0 && <Link to="/labs" className="dash-hub__more">{TEXT.more(rest)}</Link>}
            {questions.error && (
                <p className="dash-hub__note" role="status">
                    {TEXT.questionsError}{' '}
                    <button type="button" className="dash-hub__retry" onClick={questions.reload}>{TEXT.retry}</button>
                </p>
            )}
        </section>
    );
}

/** Колонка справа: ближайшие сроки и прогресс. */
export function StudentAside({ labs }: { labs: ApiResource<Paged<HubLab>> }) {
    const progress = useApiResource<Progress>('/public/api/v1/laboratories/progress/my', TEXT.progressError);
    const leaderboard = useApiResource<Leaderboard>('/public/api/v1/laboratories/progress/leaderboard', '');
    const deadlines = upcomingDeadlines(labs.data?.items ?? []);
    const maxPoints = (labs.data?.items ?? []).reduce((sum, lab) => sum + lab.maxPoints, 0);

    return (
        <aside className="dash-aside">
            <section className="dash-card" aria-labelledby="dash-deadlines-title">
                <h2 className="dash-card__title" id="dash-deadlines-title">{TEXT.deadlinesTitle}</h2>
                {labs.loading && !labs.data ? (
                    <SkeletonRegion label={TEXT.loading}>
                        {Array.from({ length: 3 }, (_, index) => (
                            <div key={index} className="dash-deadline"><span className="dash-deadline__body"><Skeleton width="70%" height={16} /><Skeleton width="45%" height={12} /></span><Skeleton width={48} height={26} /></div>
                        ))}
                    </SkeletonRegion>
                ) : deadlines.length === 0 ? (
                    <p className="dash-card__empty">{labs.error ? TEXT.labsError : TEXT.deadlinesEmpty}</p>
                ) : (
                    <ul className="dash-deadlines">
                        {deadlines.map(item => (
                            <li key={item.id}>
                                <Link className="dash-deadline" to={`/labs/${item.id}`}>
                                    <span className="dash-deadline__body">
                                        <span className="dash-deadline__title">{item.title}</span>
                                        <time className="dash-deadline__date" dateTime={item.deadlineAtUtc}>{dayDate.format(new Date(item.deadlineAtUtc))}</time>
                                    </span>
                                    <span className={`dash-deadline__chip${item.days <= 3 ? ' dash-deadline__chip--soon' : ''}`}>{TEXT.days(item.days)}</span>
                                </Link>
                            </li>
                        ))}
                    </ul>
                )}
                <Link className="dash-card__link" to="/calendar">{TEXT.deadlinesLink}</Link>
            </section>

            <section className="dash-card" aria-labelledby="dash-progress-title">
                <h2 className="dash-card__title" id="dash-progress-title">{TEXT.progressTitle}</h2>
                {progress.loading ? (
                    <SkeletonRegion label={TEXT.loading}>
                        <div className="dash-score"><Skeleton width={70} height={32} /><Skeleton width={110} height={16} /></div>
                        <Skeleton height={8} />
                        <p className="dash-card__caption"><Skeleton text width="80%" /></p>
                    </SkeletonRegion>
                ) : progress.data ? (
                    <>
                        <p className="dash-score">
                            <span className="dash-score__value">{progress.data.earnedPoints}</span>
                            {maxPoints > 0 && <span className="dash-score__of">{TEXT.of(maxPoints)}</span>}
                        </p>
                        <div className="dash-bar" role="progressbar" aria-label={TEXT.progressTitle}
                            aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.round(progress.data.progressPercent)}>
                            <span style={{ width: `${Math.min(100, Math.max(0, progress.data.progressPercent))}%` }} />
                        </div>
                        <p className="dash-card__caption">
                            {TEXT.accepted(progress.data.completedLaboratories, progress.data.totalLaboratories)}
                            {leaderboard.data && leaderboard.data.currentUserRank > 0 && <> · {TEXT.rank(leaderboard.data.currentUserRank)}</>}
                        </p>
                    </>
                ) : (
                    <ErrorBanner error={progress.error} onRetry={progress.reload} />
                )}
            </section>
        </aside>
    );
}
