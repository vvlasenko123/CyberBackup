import { useEffect, useId, useRef, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { Icon } from '../../components/Icon';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import {
    FORUM_LIMITS, getLaboratoryOptions, getTopics,
    type ForumLaboratoryOption, type ForumStatusFilter, type ForumTopicListItem,
} from '../../features/forum/forumApi';
import { FORUM_TEXT, formatForumDate } from './forumCopy';
import { ForumLabFilterPlaceholder, ForumListSkeleton, RoleBadge } from './ForumParts';
import './ForumPage.css';

const STATUSES: ForumStatusFilter[] = ['All', 'Open', 'Solved'];
const SEARCH_DEBOUNCE_MS = 350;

type Loaded = { key: string; items: ForumTopicListItem[]; total: number; page: number };

const parseStatus = (value: string | null): ForumStatusFilter =>
    value === 'Open' || value === 'Solved' ? value : 'All';

export default function ForumPage() {
    const navigate = useNavigate();
    const [params, setParams] = useSearchParams();
    const q = (params.get('q') ?? '').slice(0, FORUM_LIMITS.searchMax);
    const lab = params.get('lab') ?? '';
    const status = parseStatus(params.get('status'));
    const mine = params.get('mine') === '1';
    const key = `${q}|${lab}|${status}|${mine}`;
    const filtered = Boolean(q || lab || mine || status !== 'All');

    const [searchInput, setSearchInput] = useState(q);
    const [loaded, setLoaded] = useState<Loaded | null>(null);
    const [failure, setFailure] = useState<{ key: string; info: ApiErrorInfo } | null>(null);
    const [reloadToken, setReloadToken] = useState(0);
    const [loadingMore, setLoadingMore] = useState(false);
    const [moreError, setMoreError] = useState<ApiErrorInfo | null>(null);
    const moreRef = useRef<AbortController | null>(null);
    const [labs, setLabs] = useState<ForumLaboratoryOption[] | null>(null);
    const [labsFailed, setLabsFailed] = useState(false);
    const searchId = useId();
    const labId = useId();

    const updateParam = (name: string, value: string | null) => {
        setParams(prev => {
            const next = new URLSearchParams(prev);
            if (value) next.set(name, value); else next.delete(name);
            return next;
        }, { replace: true });
    };

    // Поиск уходит на сервер после паузы в наборе; смена фильтра отменяет прежний запрос
    useEffect(() => {
        const trimmed = searchInput.trim();
        if (trimmed === q) return;
        const timer = window.setTimeout(() => updateParam('q', trimmed || null), SEARCH_DEBOUNCE_MS);
        return () => window.clearTimeout(timer);
        // eslint-disable-next-line react-hooks/exhaustive-deps -- updateParam стабилен по смыслу: пишет в URL
    }, [searchInput, q]);

    useEffect(() => {
        const controller = new AbortController();
        moreRef.current?.abort();
        getTopics({ search: q, laboratoryId: lab, status, mine }, controller.signal)
            .then(data => {
                setLoaded({ key, items: data.items, total: data.totalCount, page: 1 });
                setFailure(null);
                setMoreError(null);
                setLoadingMore(false);
            })
            .catch(error => {
                const info = parseApiError(error, { fallback: FORUM_TEXT.listError });
                if (!info.isCancelled) setFailure({ key, info });
            });
        return () => controller.abort();
    }, [key, q, lab, status, mine, reloadToken]);

    useEffect(() => {
        const controller = new AbortController();
        getLaboratoryOptions(controller.signal)
            .then(setLabs)
            .catch(error => { if (!parseApiError(error).isCancelled) setLabsFailed(true); });
        return () => controller.abort();
    }, []);

    useEffect(() => () => moreRef.current?.abort(), []);

    const current = loaded?.key === key ? loaded : null;
    const error = failure?.key === key ? failure.info : null;
    const loading = !current && !error;

    const retry = () => {
        setFailure(null);
        setReloadToken(t => t + 1);
    };

    const loadMore = () => {
        if (!current || loadingMore) return;
        const controller = new AbortController();
        moreRef.current = controller;
        setLoadingMore(true);
        setMoreError(null);
        getTopics({ search: q, laboratoryId: lab, status, mine, page: current.page + 1 }, controller.signal)
            .then(data => setLoaded(prev => prev && prev.key === key
                ? { ...prev, items: [...prev.items, ...data.items.filter(t => !prev.items.some(x => x.id === t.id))], total: data.totalCount, page: prev.page + 1 }
                : prev))
            .catch(err => {
                const info = parseApiError(err, { fallback: FORUM_TEXT.moreError });
                if (!info.isCancelled) setMoreError(info);
            })
            .finally(() => { if (!controller.signal.aborted) setLoadingMore(false); });
    };

    const resetFilters = () => {
        setSearchInput('');
        setParams(new URLSearchParams(), { replace: true });
    };

    return (
        <div className="forum-page">
            <div className="forum-head">
                <p className="forum-head__lead">{FORUM_TEXT.lead}</p>
                <Link to="/forum/new" className="forum-btn forum-btn--primary">
                    <Icon name="plus" size={16} /> {FORUM_TEXT.newTopic}
                </Link>
            </div>

            <div className="forum-toolbar" role="search">
                <div className="forum-search">
                    <label htmlFor={searchId} className="forum-visually-hidden">{FORUM_TEXT.searchLabel}</label>
                    <Icon name="search" size={16} />
                    <input
                        id={searchId}
                        type="search"
                        className="forum-input forum-search__input"
                        placeholder={FORUM_TEXT.searchPlaceholder}
                        maxLength={FORUM_LIMITS.searchMax}
                        value={searchInput}
                        onChange={event => setSearchInput(event.target.value)}
                    />
                </div>
                {/* Пока список работ грузится, его место занято — фильтры не перескакивают на другую строку */}
                {labs === null && !labsFailed && <ForumLabFilterPlaceholder />}
                {labs && labs.length > 0 && (
                    <div className="forum-filter">
                        <label htmlFor={labId} className="forum-visually-hidden">{FORUM_TEXT.labFilterLabel}</label>
                        <select id={labId} className="forum-input forum-select" value={lab}
                            onChange={event => updateParam('lab', event.target.value || null)}>
                            <option value="">{FORUM_TEXT.allLabs}</option>
                            {labs.map(option => <option key={option.id} value={option.id}>{option.title}</option>)}
                        </select>
                    </div>
                )}
                <div className="forum-chips" role="group" aria-label={FORUM_TEXT.statusLabel}>
                    {STATUSES.map(value => (
                        <button key={value} type="button" className="forum-chip" aria-pressed={status === value}
                            onClick={() => updateParam('status', value === 'All' ? null : value)}>
                            {FORUM_TEXT.statuses[value]}
                        </button>
                    ))}
                    <button type="button" className="forum-chip" aria-pressed={mine}
                        onClick={() => updateParam('mine', mine ? null : '1')}>
                        {FORUM_TEXT.mine}
                    </button>
                </div>
            </div>
            {labsFailed && <p className="forum-note">{FORUM_TEXT.labsUnavailable}</p>}

            {loading ? (
                <ForumListSkeleton rows={Math.min(loaded?.items.length || 5, 5)} withToolbar={false} />
            ) : error ? (
                <ErrorBanner error={error} onRetry={retry} />
            ) : current && current.items.length === 0 ? (
                filtered ? (
                    <div className="forum-empty">
                        <h2 className="forum-empty__title">{FORUM_TEXT.emptyFilteredTitle}</h2>
                        <p className="forum-empty__text">{FORUM_TEXT.emptyFilteredText}</p>
                        <button type="button" className="forum-btn forum-btn--secondary" onClick={resetFilters}>{FORUM_TEXT.resetFilters}</button>
                    </div>
                ) : (
                    <div className="forum-hero">
                        <h2 className="forum-hero__title">{FORUM_TEXT.emptyTitle}</h2>
                        <p className="forum-hero__text">{FORUM_TEXT.emptyText}</p>
                        <button type="button" className="forum-btn forum-btn--light" onClick={() => navigate('/forum/new')}>
                            <Icon name="plus" size={16} /> {FORUM_TEXT.newTopic}
                        </button>
                    </div>
                )
            ) : current ? (
                <>
                    <ul className="forum-list" aria-label="Темы форума">
                        {current.items.map(topic => (
                            <li key={topic.id} className={`forum-card${topic.isSolved ? ' forum-card--solved' : ''}${topic.isHidden ? ' forum-card--hidden' : ''}`}>
                                <div className="forum-card__top">
                                    <h3 className="forum-card__title">
                                        <Link to={`/forum/${topic.id}`} className="forum-card__link">{topic.title}</Link>
                                    </h3>
                                    <div className="forum-card__badges">
                                        {topic.isHidden && <span className="forum-badge forum-badge--hidden">{FORUM_TEXT.hidden}</span>}
                                        {topic.isSolved && <span className="forum-badge forum-badge--solved"><Icon name="check" size={12} /> {FORUM_TEXT.solved}</span>}
                                    </div>
                                </div>
                                {topic.excerpt && <p className="forum-card__excerpt">{topic.excerpt}</p>}
                                <div className="forum-card__meta">
                                    <span className="forum-meta__author">{topic.isMine ? 'Вы' : topic.authorFullName}</span>
                                    <RoleBadge role={topic.authorRole} />
                                    {topic.laboratoryTitle && <span className="forum-lab">{topic.laboratoryTitle}</span>}
                                    <span className="forum-meta__count"><Icon name="messageSquare" size={14} /> {FORUM_TEXT.replies(topic.replyCount)}</span>
                                    <time dateTime={topic.lastActivityAtUtc}>{formatForumDate(topic.lastActivityAtUtc)}</time>
                                </div>
                            </li>
                        ))}
                    </ul>
                    <ErrorBanner error={moreError} onRetry={loadMore} />
                    {current.items.length < current.total && (
                        <button type="button" className="forum-btn forum-btn--secondary forum-more" onClick={loadMore} disabled={loadingMore}>
                            {loadingMore ? FORUM_TEXT.moreLoading : FORUM_TEXT.more}
                        </button>
                    )}
                </>
            ) : null}
        </div>
    );
}
