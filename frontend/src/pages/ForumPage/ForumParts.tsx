import { useEffect, useId, useRef } from 'react';
import { Icon } from '../../components/Icon';
import { Skeleton, SkeletonLines, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import { Link } from 'react-router-dom';
import { FORUM_LIMITS, type AuthorRole } from '../../features/forum/forumApi';
import { FORUM_TEXT, roleLabel } from './forumCopy';
import './ForumPage.css';

export function RoleBadge({ role }: { role: AuthorRole }) {
    const label = roleLabel(role);
    return label ? <span className="forum-role">{label}</span> : null;
}

const FORUM_STATUS_KEYS = ['All', 'Open', 'Solved'] as const;

/** Поле выбора лабораторной, пока список работ грузится: занимает место настоящего, без действия. */
export function ForumLabFilterPlaceholder() {
    return <div className="forum-filter" aria-hidden="true">
        <span className="forum-input forum-select forum-control--skeleton">{FORUM_TEXT.allLabs}</span>
    </div>;
}

/** Шапка и панель фильтров до загрузки чанка: те же элементы и размеры, без действий. */
function ForumListChromeSkeleton() {
    return <>
        <div className="forum-head" aria-hidden="true">
            <p className="forum-head__lead">{FORUM_TEXT.lead}</p>
            <span className="forum-btn forum-btn--primary forum-control--skeleton">
                <Icon name="plus" size={16} /> {FORUM_TEXT.newTopic}
            </span>
        </div>
        <div className="forum-toolbar" aria-hidden="true">
            <div className="forum-search">
                <Icon name="search" size={16} />
                <span className="forum-input forum-search__input forum-control--skeleton">{FORUM_TEXT.searchPlaceholder}</span>
            </div>
            <ForumLabFilterPlaceholder />
            <div className="forum-chips">
                {FORUM_STATUS_KEYS.map(key => <span key={key} className="forum-chip forum-control--skeleton">{FORUM_TEXT.statuses[key]}</span>)}
                <span className="forum-chip forum-control--skeleton">{FORUM_TEXT.mine}</span>
            </div>
        </div>
    </>;
}

/** Скелетон списка: карточки тем; для заглушки чанка — ещё шапка и панель фильтров. */
export function ForumListSkeleton({ rows = 5, withToolbar = true }: { rows?: number; withToolbar?: boolean }) {
    return (
        <>
            {withToolbar && <ForumListChromeSkeleton />}
            <SkeletonRegion label={FORUM_TEXT.listLoading}>
                <div className="forum-list">
                    {Array.from({ length: rows }, (_, i) => (
                        // Строки текста в классах настоящей карточки: заголовок, отрывок, подпись
                        <div key={i} className="forum-card forum-card--skeleton">
                            <div className="forum-card__top">
                                <p className="forum-card__title"><Skeleton text width={`${70 - (i % 3) * 12}%`} /></p>
                            </div>
                            <p className="forum-card__excerpt"><Skeleton text width="92%" /></p>
                            <div className="forum-card__meta"><span><Skeleton text width={140} /></span><span><Skeleton text width={90} /></span></div>
                        </div>
                    ))}
                </div>
            </SkeletonRegion>
        </>
    );
}

/** Скелетон темы: шапка, текст, ответы и форма. */
export function ForumTopicSkeleton() {
    return (
        <div className="forum-page">
            <SkeletonRegion label="Загружаем тему">
                <Skeleton width={140} height={16} />
                <div className="forum-topic">
                    <Skeleton width="60%" height={28} />
                    <div className="forum-card__meta"><Skeleton width={160} height={14} /><Skeleton width={110} height={14} /></div>
                    <SkeletonLines count={4} />
                </div>
                <div className="forum-replies">
                    {Array.from({ length: 3 }, (_, i) => (
                        <div key={i} className="forum-reply">
                            <div className="forum-card__meta"><Skeleton width={150} height={14} /><Skeleton width={90} height={14} /></div>
                            <SkeletonLines count={2} />
                        </div>
                    ))}
                </div>
                <div className="forum-reply-form"><Skeleton height={120} /></div>
            </SkeletonRegion>
        </div>
    );
}

/** Форма новой темы до загрузки чанка: настоящая ссылка «Ко всем темам», те же подписи, поля и кнопки без действий. */
export function ForumCreateSkeleton() {
    return (
        <div className="forum-page">
            <Link to="/forum" className="forum-back"><Icon name="chevronLeft" size={14} /> {FORUM_TEXT.backToList}</Link>
            <SkeletonRegion className="forum-form forum-form--skeleton" label="Загружаем форму">
                <h2 className="forum-topic__title">{FORUM_TEXT.createTitle}</h2>
                <p className="forum-note">{FORUM_TEXT.publicNotice}</p>
                <div className="forum-field">
                    <span className="forum-label">{FORUM_TEXT.titleLabel}</span>
                    <span className="forum-input forum-control--skeleton">{FORUM_TEXT.titlePlaceholder}</span>
                    <div className="forum-form__row"><span /><span className="forum-counter">{FORUM_TEXT.counter(0, FORUM_LIMITS.titleMax)}</span></div>
                </div>
                <div className="forum-field">
                    <span className="forum-label">{FORUM_TEXT.labLabel}</span>
                    <span className="forum-input forum-select forum-control--skeleton">{FORUM_TEXT.noLab}</span>
                </div>
                <div className="forum-field">
                    <span className="forum-label">{FORUM_TEXT.bodyLabel}</span>
                    <span className="forum-input forum-textarea forum-control--skeleton forum-textarea--skeleton">{FORUM_TEXT.bodyPlaceholder}</span>
                    <div className="forum-form__row"><span /><span className="forum-counter">{FORUM_TEXT.counter(0, FORUM_LIMITS.bodyMax)}</span></div>
                </div>
                <div className="forum-form__actions">
                    <span className="forum-btn forum-btn--secondary forum-control--skeleton">{FORUM_TEXT.cancel}</span>
                    <span className="forum-btn forum-btn--primary forum-control--skeleton">{FORUM_TEXT.publish}</span>
                </div>
            </SkeletonRegion>
        </div>
    );
}

/** Подтверждение необратимого действия: фокус на «Отмена», Esc и клик по фону закрывают. */
export function ConfirmDialog({ title, text, confirmLabel, busy, onConfirm, onCancel }: {
    title: string;
    text: string;
    confirmLabel: string;
    busy?: boolean;
    onConfirm: () => void;
    onCancel: () => void;
}) {
    const titleId = useId();
    const textId = useId();
    const cancelRef = useRef<HTMLButtonElement>(null);

    useEffect(() => {
        const opener = document.activeElement as HTMLElement | null;
        cancelRef.current?.focus();
        return () => opener?.focus?.();
    }, []);

    useEffect(() => {
        const onKey = (event: KeyboardEvent) => { if (event.key === 'Escape' && !busy) onCancel(); };
        document.addEventListener('keydown', onKey);
        return () => document.removeEventListener('keydown', onKey);
    }, [busy, onCancel]);

    return (
        <div className="forum-dialog-backdrop" onClick={() => !busy && onCancel()}>
            <div className="forum-dialog" role="alertdialog" aria-modal="true" aria-labelledby={titleId}
                aria-describedby={textId} onClick={event => event.stopPropagation()}>
                <h2 id={titleId} className="forum-dialog__title">{title}</h2>
                <p id={textId} className="forum-dialog__text">{text}</p>
                <div className="forum-dialog__actions">
                    <button ref={cancelRef} type="button" className="forum-btn forum-btn--secondary" onClick={onCancel} disabled={busy}>
                        {FORUM_TEXT.cancel}
                    </button>
                    <button type="button" className="forum-btn forum-btn--danger" onClick={onConfirm} disabled={busy}>
                        {confirmLabel}
                    </button>
                </div>
            </div>
        </div>
    );
}
