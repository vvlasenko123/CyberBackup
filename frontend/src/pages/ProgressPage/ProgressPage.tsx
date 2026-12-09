import {
    LeaderboardSkeleton, ProgressLabsSkeleton, ProgressOverallSkeleton, Skeleton, StatsSkeleton,
} from '../../components/Skeleton/Skeleton';
import React from 'react';
import { Link } from 'react-router-dom';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { useApiResource } from '../../hooks/useApiResource';
import './ProgressPage.css';


const StudentLaboratoryStatus = {
    NotStarted: 0,
    InProgress: 1,
    PendingReview: 2,
    Accepted: 3,
    RevisionRequired: 4,
} as const;
type StudentLaboratoryStatus = typeof StudentLaboratoryStatus[keyof typeof StudentLaboratoryStatus];


interface MyProgressLaboratoryDto {
    laboratoryId: string;
    title: string;
    status: StudentLaboratoryStatus;
    earnedPoints: number;
    maxPoints: number;
}

interface GetMyProgressResponse {
    totalLaboratories: number;
    completedLaboratories: number;
    earnedPoints: number;
    totalPoints: number;
    progressPercent: number;
    laboratories: MyProgressLaboratoryDto[];
}

interface LeaderboardItemDto {
    rank: number;
    studentId: string;
    fullName: string;
    earnedPoints: number;
    isCurrentUser: boolean;
}

interface GetGroupLeaderboardResponse {
    currentUserRank: number;
    items: LeaderboardItemDto[];
}

// ─── Helpers ──────────────────────────────────────────────────────────────────

type BarColor = 'blue' | 'green' | 'orange' | 'red' | 'gray';

const getLabBarColor = (status: StudentLaboratoryStatus): BarColor => {
    switch (status) {
        case StudentLaboratoryStatus.Accepted:        return 'green';
        case StudentLaboratoryStatus.PendingReview:   return 'orange';
        case StudentLaboratoryStatus.RevisionRequired: return 'red';
        case StudentLaboratoryStatus.InProgress:      return 'blue';
        default:                                       return 'gray';
    }
};

const getLabBarPercent = (lab: MyProgressLaboratoryDto): number => {
    if (lab.maxPoints === 0) return lab.status === StudentLaboratoryStatus.Accepted ? 100 : 0;
    return Math.min(Math.round((lab.earnedPoints / lab.maxPoints) * 100), 100);
};

// ─── Progress Page ────────────────────────────────────────────────────────────

const PROGRESS_TEXT = {
    progressError: 'Не удалось загрузить прогресс. Проверьте соединение и попробуйте снова.',
    leaderboardError: 'Не удалось загрузить рейтинг. Попробуйте снова.',
    noGroup: 'Вы ещё не добавлены в группу',
    labsTitle: 'Прогресс по лабораторным работам',
    leaderboardTitle: 'Рейтинг группы',
} as const;

// Прогресс и рейтинг грузятся независимо: каждый блок появляется по готовности, со своей ошибкой и повтором
const ProgressPage: React.FC = () => {
    const progressRequest = useApiResource<GetMyProgressResponse>('/public/api/v1/laboratories/progress/my', PROGRESS_TEXT.progressError);
    const leaderboardRequest = useApiResource<GetGroupLeaderboardResponse>('/public/api/v1/laboratories/progress/leaderboard', PROGRESS_TEXT.leaderboardError);
    const progress = progressRequest.data;
    const leaderboard = leaderboardRequest.data;
    const loadingLeaderboard = leaderboardRequest.loading;

    const leaderboardCard = (
        <div className="prog-leaderboard-card">
            <h3 className="prog-leaderboard-card__title">{PROGRESS_TEXT.leaderboardTitle}</h3>

            {loadingLeaderboard ? (
                <LeaderboardSkeleton variant="prog" />
            ) : leaderboardRequest.error ? (
                <ErrorBanner error={leaderboardRequest.error} onRetry={leaderboardRequest.reload} />
            ) : !leaderboard || leaderboard.items.length === 0 ? (
                <div className="prog-leaderboard-empty">{PROGRESS_TEXT.noGroup}</div>
            ) : (
                leaderboard.items.map(item => {
                    const isMe   = item.isCurrentUser;
                    const isTop3 = item.rank <= 3 && !isMe;

                    return (
                        <div
                            key={item.studentId}
                            className={`prog-leader-item${isMe ? ' prog-leader-item--me' : ''}`}
                        >
                            <span className={
                                `prog-leader-item__rank` +
                                (isMe   ? ' prog-leader-item__rank--me'   : '') +
                                (isTop3 ? ' prog-leader-item__rank--top3' : '')
                            }>
                                #{item.rank}
                            </span>
                            <span className={`prog-leader-item__name${isMe ? ' prog-leader-item__name--me' : ''}`}>
                                {isMe ? 'Вы' : item.fullName}
                            </span>
                            <span className={`prog-leader-item__points${isMe ? ' prog-leader-item__points--me' : ''}`}>
                                {item.earnedPoints}
                            </span>
                        </div>
                    );
                })
            )}
        </div>
    );

    return (
        <div className="prog-page">
            {progressRequest.loading ? (
                <>
                    <StatsSkeleton prefix="prog" />
                    <ProgressOverallSkeleton />
                    <div className="prog-columns">
                        <div className="prog-labs-card">
                            <h3 className="prog-labs-card__title">{PROGRESS_TEXT.labsTitle}</h3>
                            <ProgressLabsSkeleton />
                        </div>
                        {leaderboardCard}
                    </div>
                </>
            ) : !progress ? (
                <>
                    <ErrorBanner className="prog-error-banner" error={progressRequest.error} onRetry={progressRequest.reload} />
                    <div className="prog-columns prog-columns--single">{leaderboardCard}</div>
                </>
            ) : (
                <>
                    {/* ── Stat cards ── */}
                    <div className="prog-stats">
                        <div className="prog-stat-card">
                            <div className="prog-stat-card__label">Лаб выполнено</div>
                            <div className="prog-stat-card__value">
                                {progress.completedLaboratories}
                                <span style={{ fontSize: 20, color: 'rgba(255,255,255,0.4)', fontWeight: 500 }}>
                                    /{progress.totalLaboratories}
                                </span>
                            </div>
                        </div>

                        <div className="prog-stat-card">
                            <div className="prog-stat-card__label">Баллов набрано</div>
                            <div className="prog-stat-card__value prog-stat-card__value--blue">
                                {progress.earnedPoints}
                            </div>
                        </div>

                        <div className="prog-stat-card">
                            <div className="prog-stat-card__label">Место в рейтинге</div>
                            <div className="prog-stat-card__value prog-stat-card__value--orange">
                                {loadingLeaderboard
                                    ? <Skeleton width={60} height={35} />
                                    : leaderboard && leaderboard.currentUserRank > 0
                                        ? `#${leaderboard.currentUserRank}`
                                        : '—'
                                }
                            </div>
                        </div>
                    </div>

                    {/* ── Overall progress ── */}
                    <div className="prog-overall-card">
                        <div className="prog-overall-card__header">
                            <h3 className="prog-overall-card__title">Общий прогресс</h3>
                            <span className="prog-overall-card__percent">{progress.progressPercent}%</span>
                        </div>
                        <div className="prog-bar-track">
                            <div
                                className="prog-bar-fill"
                                style={{ width: `${progress.progressPercent}%` }}
                            />
                        </div>
                        <div className="prog-overall-card__subtitle">
                            {progress.completedLaboratories} из {progress.totalLaboratories} лабораторных выполнено
                        </div>
                    </div>

                    {/* ── Two-column layout ── */}
                    <div className="prog-columns">
                        {/* Labs progress panel */}
                        <div className="prog-labs-card">
                            <h3 className="prog-labs-card__title">{PROGRESS_TEXT.labsTitle}</h3>

                            {progress.laboratories.length === 0 ? (
                                <div className="prog-empty" style={{ padding: '20px 0' }}>
                                    Лабораторных работ нет
                                </div>
                            ) : (
                                progress.laboratories.map(lab => {
                                    const barPercent = getLabBarPercent(lab);
                                    const barColor   = getLabBarColor(lab.status);
                                    const hasPoints  = lab.earnedPoints > 0;

                                    return (
                                        <div key={lab.laboratoryId} className="prog-lab-item">
                                            <div className="prog-lab-item__header">
                                                <Link className="prog-lab-item__name prog-lab-item__link" to={`/labs/${lab.laboratoryId}`}>{lab.title}</Link>
                                                <span className={`prog-lab-item__points${hasPoints ? ' prog-lab-item__points--earned' : ''}`}>
                                                    {lab.earnedPoints} / {lab.maxPoints}
                                                </span>
                                            </div>
                                            <div className="prog-lab-bar-track">
                                                <div
                                                    className={`prog-bar-fill prog-bar-fill--${barColor}`}
                                                    style={{ width: `${barPercent}%` }}
                                                />
                                            </div>
                                        </div>
                                    );
                                })
                            )}
                        </div>

                        {leaderboardCard}
                    </div>
                </>
            )}
        </div>
    );
};

export default ProgressPage;
