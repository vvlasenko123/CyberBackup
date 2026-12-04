import React, { useCallback, useEffect, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import { Icon, type IconName } from '../../components/Icon';
import axiosInstance from '../../utils/axiosInstance';
import {
    DEMO_FALLBACK,
    DEMO_LEADERBOARD,
    DEMO_PROGRESS,
    formatPhone,
    loadMyProfile,
    primeAvatar,
    type Profile,
} from '../../features/profile/profileApi';
import { useAvatarUrl } from '../../features/profile/useAvatarUrl';
import { ProfileEditModal } from './ProfileEditModal';
import { PROFILE_TEXT as T, ROLE_LABEL, getInitials } from './profileText';
import './ProfilePage.css';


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

interface GetGroupLeaderboardResponse {
    currentUserRank: number;
    items: { studentId: string }[];
}

interface GetMyGradebookResponse {
    student?: { groupName?: string | null };
}

const STATUS_META: Record<StudentLaboratoryStatus, { label: string; cls: string }> = {
    [StudentLaboratoryStatus.NotStarted]: { label: 'Не начата', cls: 'muted' },
    [StudentLaboratoryStatus.InProgress]: { label: 'В работе', cls: 'blue' },
    [StudentLaboratoryStatus.PendingReview]: { label: 'На проверке', cls: 'orange' },
    [StudentLaboratoryStatus.Accepted]: { label: 'Принята', cls: 'green' },
    [StudentLaboratoryStatus.RevisionRequired]: { label: 'На доработке', cls: 'red' },
};


const formatSince = (iso?: string) => {
    if (!iso) return null;
    // .NET отдаёт до 7 знаков дробной части секунд; спецификация Date допускает 3, старые Safari строже
    const d = new Date(iso.replace(/(\.\d{3})\d+/, '$1'));
    if (!Number.isFinite(d.getTime())) return null;
    // «с октября 2026 г.»: родительный падеж месяца Intl даёт только в формате с днём, день убираем
    const parts = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric' }).formatToParts(d);
    const dayIndex = parts.findIndex(part => part.type === 'day');
    return parts.filter((_, index) => index !== dayIndex && index !== dayIndex + 1).map(part => part.value).join('');
};


const StatTile: React.FC<{ icon: IconName; label: string; value: React.ReactNode; hint?: React.ReactNode; accent?: string }> = ({
    icon, label, value, hint, accent = 'blue',
}) => (
    <div className={`profile-stat profile-stat--${accent}`}>
        <div className="profile-stat__icon" aria-hidden="true"><Icon name={icon} size={18} /></div>
        <div className="profile-stat__label">{label}</div>
        <div className="profile-stat__value">{value}</div>
        {hint && <div className="profile-stat__hint">{hint}</div>}
    </div>
);


const ContactRow: React.FC<{ icon: IconName; label: string; value: string; href?: string; external?: boolean }> = ({
    icon, label, value, href, external,
}) => (
    <div className="profile-contact">
        <div className="profile-contact__icon" aria-hidden="true"><Icon name={icon} size={16} /></div>
        <div className="profile-contact__body">
            <div className="profile-contact__label">{label}</div>
            {value
                ? href
                    ? <a className="profile-contact__value" href={href} {...(external ? { target: '_blank', rel: 'noopener noreferrer' } : {})}>{value}</a>
                    : <div className="profile-contact__value">{value}</div>
                : <div className="profile-contact__value profile-contact__value--empty">{T.notSet}</div>}
        </div>
    </div>
);

type LoadState = 'loading' | 'ready' | 'error';


const ProfilePage: React.FC = () => {
    const navigate = useNavigate();
    const role = localStorage.getItem('user_role') || 'student';
    const isStudent = role === 'student';
    const storedName = localStorage.getItem('user_name') || '';

    const [profile, setProfile] = useState<Profile | null>(null);
    const [loadState, setLoadState] = useState<LoadState>('loading');
    const [reloadKey, setReloadKey] = useState(0);
    const [progress, setProgress] = useState<GetMyProgressResponse | null>(null);
    const [leaderboard, setLeaderboard] = useState<GetGroupLeaderboardResponse | null>(null);
    const [groupName, setGroupName] = useState('');
    const [loadingStats, setLoadingStats] = useState(isStudent);
    const [editing, setEditing] = useState(false);
    const [toast, setToast] = useState('');
    const [demo, setDemo] = useState(false);
    const editButtonRef = useRef<HTMLButtonElement>(null);

    useEffect(() => {
        const controller = new AbortController();
        loadMyProfile(controller.signal)
            .then(loaded => {
                if (controller.signal.aborted) return;
                setProfile(loaded);
                setLoadState('ready');
            })
            .catch(() => {
                if (!controller.signal.aborted) setLoadState('error');
            });
        return () => controller.abort();
    }, [reloadKey]);

    useEffect(() => {
        if (!isStudent) return;
        let cancelled = false;
        Promise.allSettled([
            axiosInstance.get<GetMyProgressResponse>('/public/api/v1/laboratories/progress/my'),
            axiosInstance.get<GetGroupLeaderboardResponse>('/public/api/v1/laboratories/progress/leaderboard'),
            axiosInstance.get<GetMyGradebookResponse>('/public/api/v1/gradebook/my'),
        ]).then(([p, l, g]) => {
            if (cancelled) return;
            if (p.status === 'fulfilled') setProgress(p.value.data);
            if (l.status === 'fulfilled') setLeaderboard(l.value.data);
            if (g.status === 'fulfilled') setGroupName(g.value.data.student?.groupName?.trim() ?? '');
            if (DEMO_FALLBACK && p.status === 'rejected') {
                setProgress(DEMO_PROGRESS as unknown as GetMyProgressResponse);
                setLeaderboard(DEMO_LEADERBOARD);
                setDemo(true);
            }
            setLoadingStats(false);
        });
        return () => { cancelled = true; };
    }, [isStudent]);

    useEffect(() => {
        if (!toast) return;
        const timer = setTimeout(() => setToast(''), 3000);
        return () => clearTimeout(timer);
    }, [toast]);

    const avatarUrl = useAvatarUrl(profile?.id, profile?.avatarUpdatedAt);

    const handleSaved = useCallback((saved: Profile) => {
        setProfile(prev => (prev ? { ...saved, avatarUpdatedAt: prev.avatarUpdatedAt } : saved));
        setEditing(false);
        setToast(T.saved);
    }, []);

    const handleAvatarChanged = useCallback((avatarUpdatedAt: string | null, file?: File) => {
        setProfile(prev => {
            if (!prev) return prev;
            if (avatarUpdatedAt && file) primeAvatar(prev.id, avatarUpdatedAt, file);
            return { ...prev, avatarUpdatedAt };
        });
    }, []);

    const closeEditor = useCallback(() => setEditing(false), []);
    const openEditor = () => {
        if (profile) setEditing(true);
    };

    const displayName = profile?.fullName || storedName || T.fallbackName;
    const initials = getInitials(displayName);
    const since = formatSince(profile?.createdAt);
    const groupSize = leaderboard?.items.length ?? 0;
    const recentLabs = progress?.laboratories.slice(0, 5) ?? [];
    const phone = formatPhone(profile?.phone ?? null);
    const telegram = profile?.telegram ?? '';

    return (
        <div className="profile-page">
            <section className="profile-hero" aria-label={T.pageLabel}>
                <div className="profile-hero__cover" />
                <div className="profile-hero__body">
                    <div className="profile-avatar profile-avatar--lg">
                        {avatarUrl ? <img src={avatarUrl} alt={T.avatarAlt(displayName)} width={112} height={112} decoding="async" /> : <span aria-hidden="true">{initials}</span>}
                    </div>

                    <div className="profile-hero__info">
                        <h2 className="profile-hero__name">{displayName}</h2>
                        <div className="profile-hero__chips">
                            <span className="profile-chip profile-chip--role">{ROLE_LABEL[role] ?? role}</span>
                            {isStudent && groupName && (
                                <span className="profile-chip">
                                    <Icon name="users" size={13} /> {groupName}
                                </span>
                            )}
                            {since && <span className="profile-chip profile-chip--muted">{T.since(since)}</span>}
                            {/* Место под чип «На платформе с …», чтобы шапка не прыгала после загрузки */}
                            {loadState === 'loading' && <Skeleton width={190} height={26} className="profile-chip-skeleton" />}
                        </div>
                    </div>

                    <button
                        ref={editButtonRef}
                        type="button"
                        className="profile-btn profile-btn--primary profile-hero__edit"
                        onClick={openEditor}
                        disabled={loadState !== 'ready'}
                    >
                        <Icon name="edit" size={15} /> {T.edit}
                    </button>
                </div>
            </section>

            {loadState === 'error' && (
                <div className="profile-alert" role="alert">
                    <Icon name="alertCircle" size={18} />
                    <div className="profile-alert__text">
                        <strong>{T.loadErrorTitle}</strong>
                        <span>{T.loadErrorHint}</span>
                    </div>
                    <button
                        type="button"
                        className="profile-btn profile-btn--ghost"
                        onClick={() => { setLoadState('loading'); setReloadKey(key => key + 1); }}
                    >
                        {T.retry}
                    </button>
                </div>
            )}

            <div className="profile-grid">
                <div className="profile-main">
                    {isStudent && (
                        <section className="profile-card" aria-labelledby="profile-stats-title">
                            <div className="profile-card__head">
                                <h3 id="profile-stats-title" className="profile-card__title">{T.statsTitle}</h3>
                                {demo && (
                                    <span className="profile-chip profile-chip--demo" title={T.demoHint}>
                                        {T.demoChip}
                                    </span>
                                )}
                            </div>
                            {loadingStats ? (
                                <SkeletonRegion className="profile-stats" label={T.statsLoading}>
                                    {[0, 1, 2, 3].map(i => (
                                        <div key={i} className="profile-stat"><Skeleton height={86} /></div>
                                    ))}
                                </SkeletonRegion>
                            ) : (
                                <div className="profile-stats">
                                    <StatTile
                                        icon="trending"
                                        label={T.points}
                                        value={progress ? progress.earnedPoints : '—'}
                                        hint={progress ? T.outOf(progress.totalPoints) : T.noData}
                                    />
                                    <StatTile
                                        icon="checkCircle"
                                        accent="green"
                                        label={T.labs}
                                        value={progress ? `${progress.completedLaboratories}/${progress.totalLaboratories}` : '—'}
                                        hint={T.labsDone}
                                    />
                                    <StatTile
                                        icon="flag"
                                        accent="violet"
                                        label={T.rank}
                                        value={leaderboard && leaderboard.currentUserRank > 0 ? `#${leaderboard.currentUserRank}` : '—'}
                                        hint={groupSize ? T.outOf(groupSize) : T.rankUnavailable}
                                    />
                                    <StatTile
                                        icon="clock"
                                        accent="orange"
                                        label={T.courseProgress}
                                        value={progress ? `${progress.progressPercent}%` : '—'}
                                        hint={
                                            <span
                                                className="profile-stat__bar"
                                                role="progressbar"
                                                aria-label={T.courseProgress}
                                                aria-valuemin={0}
                                                aria-valuemax={100}
                                                aria-valuenow={Math.min(progress?.progressPercent ?? 0, 100)}
                                            >
                                                <span style={{ transform: `scaleX(${Math.min(progress?.progressPercent ?? 0, 100) / 100})` }} />
                                            </span>
                                        }
                                    />
                                </div>
                            )}
                        </section>
                    )}

                    {isStudent && (
                        <section className="profile-card" aria-labelledby="profile-labs-title">
                            <div className="profile-card__head">
                                <h3 id="profile-labs-title" className="profile-card__title">{T.recentTitle}</h3>
                                <button type="button" className="profile-btn profile-btn--text profile-btn--link" onClick={() => navigate('/progress')}>
                                    {T.allProgress} <Icon name="chevronRight" size={14} />
                                </button>
                            </div>
                            {loadingStats ? (
                                <SkeletonRegion label={T.recentLoading}><Skeleton height={44} /><Skeleton height={44} /></SkeletonRegion>
                            ) : recentLabs.length === 0 ? (
                                <div className="profile-empty">{T.noLabs}</div>
                            ) : (
                                <ul className="profile-labs">
                                    {recentLabs.map(lab => {
                                        const meta = STATUS_META[lab.status] ?? STATUS_META[StudentLaboratoryStatus.NotStarted];
                                        return (
                                            <li key={lab.laboratoryId}>
                                                <button type="button" className="profile-lab" onClick={() => navigate(`/labs/${lab.laboratoryId}`)}>
                                                    <span className="profile-lab__title">{lab.title}</span>
                                                    <span className="profile-lab__points">{lab.earnedPoints}/{lab.maxPoints}</span>
                                                    <span className={`profile-status profile-status--${meta.cls}`}>{meta.label}</span>
                                                </button>
                                            </li>
                                        );
                                    })}
                                </ul>
                            )}
                        </section>
                    )}

                    {loadState !== 'error' && (
                        <section className="profile-card" aria-labelledby="profile-about-title">
                            <div className="profile-card__head">
                                <h3 id="profile-about-title" className="profile-card__title">{T.aboutTitle}</h3>
                            </div>
                            {loadState === 'loading' || !profile ? (
                                <SkeletonRegion label={T.profileLoading}><Skeleton height={14} /><Skeleton width="70%" height={14} /></SkeletonRegion>
                            ) : profile.about ? (
                                <p className="profile-about">{profile.about}</p>
                            ) : (
                                <button type="button" className="profile-empty profile-empty--action" onClick={openEditor}>
                                    <Icon name="plus" size={15} /> {T.aboutEmpty}
                                </button>
                            )}
                        </section>
                    )}
                </div>

                <aside className="profile-side">
                    {loadState !== 'error' && (
                        <section className="profile-card" aria-labelledby="profile-contacts-title">
                            <h3 id="profile-contacts-title" className="profile-card__title">{T.contactsTitle}</h3>
                            {loadState === 'loading' || !profile ? (
                                <SkeletonRegion label={T.contactsLoading}>
                                    {/* Три строки контактов в их собственной колонке: высота карточки не меняется после ответа */}
                                    <div className="profile-contacts">{[0, 1, 2].map(i => <Skeleton key={i} height={35.5} />)}</div>
                                </SkeletonRegion>
                            ) : (
                                <div className="profile-contacts">
                                    <ContactRow icon="inbox" label={T.email} value={profile.email} href={profile.email ? `mailto:${profile.email}` : undefined} />
                                    <ContactRow
                                        icon="messageSquare"
                                        label={T.telegram}
                                        value={telegram ? `@${telegram}` : ''}
                                        href={telegram ? `https://t.me/${encodeURIComponent(telegram)}` : undefined}
                                        external
                                    />
                                    <ContactRow
                                        icon="user"
                                        label={T.phone}
                                        value={phone}
                                        href={profile.phone ? `tel:${profile.phone}` : undefined}
                                    />
                                </div>
                            )}
                        </section>
                    )}

                    <section className="profile-card" aria-labelledby="profile-security-title">
                        <h3 id="profile-security-title" className="profile-card__title">{T.securityTitle}</h3>
                        <div className="profile-security">
                            <div className="profile-security__row">
                                <Icon name="shield" size={16} />
                                <span>{T.password}</span>
                                <button type="button" className="profile-btn profile-btn--text" onClick={() => navigate('/change-password')}>
                                    {T.changePassword}
                                </button>
                            </div>
                        </div>
                    </section>
                </aside>
            </div>

            {editing && profile && (
                <ProfileEditModal
                    profile={profile}
                    initials={initials}
                    avatarUrl={avatarUrl}
                    onClose={closeEditor}
                    onSaved={handleSaved}
                    onAvatarChanged={handleAvatarChanged}
                />
            )}

            <div className="profile-toast-region" aria-live="polite">
                {toast && (
                    <div className="profile-toast" role="status">
                        <Icon name="check" size={16} /> {toast}
                    </div>
                )}
            </div>
        </div>
    );
};

export default ProfilePage;
