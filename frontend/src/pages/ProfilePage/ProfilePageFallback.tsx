import { Icon } from '../../components/Icon';
import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import { PROFILE_TEXT as T, ROLE_LABEL, getInitials } from './profileText';
// Стили профиля — в основном CSS: заглушка чанка рисует ту же раскладку, что страница при загрузке данных
import './ProfilePage.css';

/**
 * Заглушка на время загрузки чанка профиля — первый кадр самой страницы: шапка с именем из сессии
 * и неактивной кнопкой, карточки со скелетонами той же высоты. Без действий.
 */
export default function ProfilePageFallback() {
    const role = localStorage.getItem('user_role') || 'student';
    const isStudent = role === 'student';
    const displayName = localStorage.getItem('user_name') || T.fallbackName;

    return (
        <div className="profile-page">
            <section className="profile-hero" aria-label={T.pageLabel}>
                <div className="profile-hero__cover" />
                <div className="profile-hero__body">
                    <div className="profile-avatar profile-avatar--lg"><span aria-hidden="true">{getInitials(displayName)}</span></div>
                    <div className="profile-hero__info">
                        <h2 className="profile-hero__name">{displayName}</h2>
                        <div className="profile-hero__chips">
                            <span className="profile-chip profile-chip--role">{ROLE_LABEL[role] ?? role}</span>
                            <Skeleton width={190} height={26} className="profile-chip-skeleton" />
                        </div>
                    </div>
                    <button type="button" className="profile-btn profile-btn--primary profile-hero__edit" disabled>
                        <Icon name="edit" size={15} /> {T.edit}
                    </button>
                </div>
            </section>

            <div className="profile-grid">
                <div className="profile-main">
                    {isStudent && <section className="profile-card">
                        <div className="profile-card__head"><h3 className="profile-card__title">{T.statsTitle}</h3></div>
                        <SkeletonRegion className="profile-stats" label={T.statsLoading}>
                            {[0, 1, 2, 3].map(i => <div key={i} className="profile-stat"><Skeleton height={86} /></div>)}
                        </SkeletonRegion>
                    </section>}
                    {isStudent && <section className="profile-card">
                        <div className="profile-card__head">
                            <h3 className="profile-card__title">{T.recentTitle}</h3>
                            <span className="profile-btn profile-btn--text profile-btn--link" aria-hidden="true">
                                {T.allProgress} <Icon name="chevronRight" size={14} />
                            </span>
                        </div>
                        <SkeletonRegion label={T.recentLoading}><Skeleton height={44} /><Skeleton height={44} /></SkeletonRegion>
                    </section>}
                    <section className="profile-card">
                        <div className="profile-card__head"><h3 className="profile-card__title">{T.aboutTitle}</h3></div>
                        <SkeletonRegion label={T.profileLoading}><Skeleton height={14} /><Skeleton width="70%" height={14} /></SkeletonRegion>
                    </section>
                </div>
                <aside className="profile-side">
                    <section className="profile-card">
                        <h3 className="profile-card__title">{T.contactsTitle}</h3>
                        <SkeletonRegion label={T.contactsLoading}>
                                    {/* Три строки контактов в их собственной колонке: высота карточки не меняется после ответа */}
                                    <div className="profile-contacts">{[0, 1, 2].map(i => <Skeleton key={i} height={35.5} />)}</div>
                                </SkeletonRegion>
                    </section>
                    <section className="profile-card">
                        <h3 className="profile-card__title">{T.securityTitle}</h3>
                        <div className="profile-security">
                            <div className="profile-security__row">
                                <Icon name="shield" size={16} />
                                <span>{T.password}</span>
                                <span className="profile-btn profile-btn--text" aria-hidden="true">{T.changePassword}</span>
                            </div>
                        </div>
                    </section>
                </aside>
            </div>
        </div>
    );
}
