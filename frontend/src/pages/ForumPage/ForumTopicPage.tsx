import { useCallback, useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { Icon } from '../../components/Icon';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { ForumText } from '../../features/forum/ForumText';
import {
    FORUM_LIMITS, acceptReply, createReply, deleteReply, deleteTopic, getReplies,
    getTopic, looksLikeFlag, setReplyHidden, setTopicHidden,
    type ForumReply, type ForumTopicDetail, type PagedResult,
} from '../../features/forum/forumApi';
import { FORUM_TEXT, drafts, formatForumDate, replyDraftKey } from './forumCopy';
import { ConfirmDialog, ForumTopicSkeleton, RoleBadge } from './ForumParts';
import './ForumPage.css';

type Replies = { items: ForumReply[]; total: number; page: number };
type Confirm = { kind: 'topic' | 'reply'; id: string };
const MAX_REFRESH_PAGES = 10;

async function fetchReplyPages(topicId: string, pages: number, signal?: AbortSignal): Promise<Replies> {
    const first = await getReplies(topicId, 1, signal);
    const last = Math.min(pages, Math.ceil(first.totalCount / FORUM_LIMITS.pageSize), MAX_REFRESH_PAGES);
    const rest: PagedResult<ForumReply>[] = await Promise.all(
        Array.from({ length: Math.max(0, last - 1) }, (_, i) => getReplies(topicId, i + 2, signal)));
    const items = [first, ...rest].flatMap(p => p.items);
    return { items: items.filter((r, i) => items.findIndex(x => x.id === r.id) === i), total: first.totalCount, page: Math.max(1, last) };
}

function ReplyBody({ reply, revealed, onToggle }: { reply: ForumReply; revealed: boolean; onToggle: () => void }) {
    if (reply.isHidden && reply.body === null) {
        return <p className="forum-placeholder"><Icon name="eyeOff" size={14} /> {FORUM_TEXT.hiddenReply}</p>;
    }
    if (reply.spoilerLocked || reply.body === null) {
        return <p className="forum-placeholder forum-placeholder--spoiler"><Icon name="eyeOff" size={14} /> {FORUM_TEXT.spoilerLocked}</p>;
    }
    if (reply.isSpoiler && !reply.isMine) {
        return (
            <div className="forum-spoiler">
                <button type="button" className="forum-btn forum-btn--ghost forum-btn--small" aria-expanded={revealed} onClick={onToggle}>
                    <Icon name={revealed ? 'eyeOff' : 'eye'} size={14} /> {revealed ? FORUM_TEXT.spoilerHide : FORUM_TEXT.spoilerShow}
                </button>
                {revealed && <ForumText text={reply.body} />}
            </div>
        );
    }
    return <ForumText text={reply.body} />;
}

function TopicView({ topicId }: { topicId: string }) {
    const navigate = useNavigate();
    const [topic, setTopic] = useState<ForumTopicDetail | null>(null);
    const [topicError, setTopicError] = useState<{ info: ApiErrorInfo; gone: boolean } | null>(null);
    const [replies, setReplies] = useState<Replies | null>(null);
    const [repliesError, setRepliesError] = useState<ApiErrorInfo | null>(null);
    const [loadingMore, setLoadingMore] = useState(false);
    const [reloadToken, setReloadToken] = useState(0);
    const [revealed, setRevealed] = useState<Set<string>>(() => new Set());
    const [busy, setBusy] = useState<string | null>(null);
    const [actionError, setActionError] = useState<ApiErrorInfo | null>(null);
    const [confirm, setConfirm] = useState<Confirm | null>(null);

    const draftKey = replyDraftKey(topicId);
    const [text, setText] = useState(() => drafts.read(draftKey));
    const [restored] = useState(() => drafts.read(draftKey).length > 0);
    const [isSpoiler, setIsSpoiler] = useState(false);
    const [sending, setSending] = useState(false);
    // Клиентская проверка — строкой у поля, ответ сервера — разобранной ошибкой с кодом обращения
    const [formError, setFormError] = useState<string | null>(null);
    const [sendError, setSendError] = useState<ApiErrorInfo | null>(null);
    const sendingRef = useRef(false);
    const controllerRef = useRef<AbortController | null>(null);
    const replyId = useId();
    const spoilerId = useId();
    const errorId = useId();

    useEffect(() => {
        const controller = new AbortController();
        controllerRef.current = controller;
        Promise.all([getTopic(topicId, controller.signal), getReplies(topicId, 1, controller.signal)])
            .then(([detail, page]) => {
                setTopic(detail);
                setReplies({ items: page.items, total: page.totalCount, page: 1 });
                setTopicError(null);
                setRepliesError(null);
            })
            .catch(error => {
                const info = parseApiError(error, { messages: { 'forum.topic_not_found': FORUM_TEXT.topicGone }, fallback: FORUM_TEXT.topicError });
                if (!info.isCancelled) setTopicError({ gone: info.status === 404, info });
            });
        return () => controller.abort();
    }, [topicId, reloadToken]);

    useEffect(() => { drafts.write(draftKey, text); }, [draftKey, text]);

    // После действия перечитываем тему и уже открытые страницы ответов (с новой последней, если всё было открыто)
    const refresh = useCallback(async (includeNew: boolean) => {
        const controller = controllerRef.current;
        const pages = includeNew && replies && replies.items.length >= replies.total ? MAX_REFRESH_PAGES : replies?.page ?? 1;
        const [detail, page] = await Promise.all([getTopic(topicId, controller?.signal), fetchReplyPages(topicId, pages, controller?.signal)]);
        setTopic(detail);
        setReplies(page);
    }, [replies, topicId]);

    const handleFailure = (error: unknown) => {
        const info = parseApiError(error, { fallback: FORUM_TEXT.actionError });
        if (info.isCancelled) return;
        setActionError(info);
        // Тему или ответ удалили, пока страница была открыта, — показываем актуальное состояние
        if (info.status === 404) {
            refresh(false).catch(e => {
                const gone = parseApiError(e, { messages: { 'forum.topic_not_found': FORUM_TEXT.topicGone } });
                if (gone.status === 404) setTopicError({ gone: true, info: gone });
            });
        }
    };

    const run = async (id: string, action: () => Promise<unknown>, after?: () => void) => {
        if (busy) return;
        setBusy(id);
        setActionError(null);
        try {
            await action();
            if (after) after(); else await refresh(false);
        } catch (error) {
            handleFailure(error);
        } finally {
            setBusy(null);
        }
    };

    const loadMore = () => {
        if (!replies || loadingMore) return;
        setLoadingMore(true);
        setRepliesError(null);
        getReplies(topicId, replies.page + 1, controllerRef.current?.signal)
            .then(page => setReplies(prev => prev ? {
                items: [...prev.items, ...page.items.filter(r => !prev.items.some(x => x.id === r.id))],
                total: page.totalCount,
                page: prev.page + 1,
            } : prev))
            .catch(error => {
                const info = parseApiError(error, { fallback: FORUM_TEXT.repliesError });
                if (!info.isCancelled) setRepliesError(info);
            })
            .finally(() => setLoadingMore(false));
    };

    const submit = async (event?: FormEvent) => {
        event?.preventDefault();
        if (sendingRef.current) return;
        const body = text.trim();
        if (!body) { setFormError(FORUM_TEXT.replyEmpty); return; }
        if (body.length > FORUM_LIMITS.bodyMax) { setFormError(FORUM_TEXT.counter(body.length, FORUM_LIMITS.bodyMax)); return; }
        sendingRef.current = true;
        setSending(true);
        setFormError(null);
        setSendError(null);
        try {
            await createReply(topicId, { body, isSpoiler: isSpoiler || looksLikeFlag(body) });
            setText('');
            setIsSpoiler(false);
            drafts.write(draftKey, '');
            await refresh(true).catch(() => setReloadToken(t => t + 1));
        } catch (error) {
            const info = parseApiError(error, { fallback: FORUM_TEXT.replyError });
            if (!info.isCancelled) setSendError(info);
        } finally {
            sendingRef.current = false;
            setSending(false);
        }
    };

    const onKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
        if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) void submit();
    };

    const confirmDelete = () => {
        if (!confirm) return;
        const target = confirm;
        void run(`${target.kind}:${target.id}`, () => target.kind === 'topic' ? deleteTopic(target.id) : deleteReply(target.id), target.kind === 'topic'
            ? () => navigate('/forum', { replace: true })
            : () => { void refresh(false).catch(handleFailure); })
            .finally(() => setConfirm(null));
    };

    if (topicError) {
        return (
            <div className="forum-page">
                <Link to="/forum" className="forum-back"><Icon name="chevronLeft" size={14} /> {FORUM_TEXT.backToList}</Link>
                <ErrorBanner error={topicError.info}
                    onRetry={topicError.gone ? undefined : () => { setTopicError(null); setReloadToken(t => t + 1); }} />
            </div>
        );
    }

    if (!topic || !replies) return <ForumTopicSkeleton />;

    const toggleSpoiler = (id: string) => setRevealed(prev => {
        const next = new Set(prev);
        if (next.has(id)) next.delete(id); else next.add(id);
        return next;
    });

    const replyActions = (reply: ForumReply) => {
        const actions = [];
        if (topic.canAccept && !reply.isHidden) {
            actions.push(reply.isAccepted
                ? <button key="unaccept" type="button" className="forum-btn forum-btn--ghost forum-btn--small" disabled={busy !== null}
                    onClick={() => run(`accept:${reply.id}`, () => acceptReply(topic.id, null))}>{FORUM_TEXT.unaccept}</button>
                : <button key="accept" type="button" className="forum-btn forum-btn--ghost forum-btn--small forum-btn--success" disabled={busy !== null}
                    onClick={() => run(`accept:${reply.id}`, () => acceptReply(topic.id, reply.id))}>
                    <Icon name="check" size={14} /> {FORUM_TEXT.accept}</button>);
        }
        if (topic.canModerate) {
            actions.push(<button key="hide" type="button" className="forum-btn forum-btn--ghost forum-btn--small" disabled={busy !== null}
                onClick={() => run(`hide:${reply.id}`, () => setReplyHidden(reply.id, !reply.isHidden))}>
                {reply.isHidden ? FORUM_TEXT.unhide : FORUM_TEXT.hide}</button>);
            actions.push(<button key="delete" type="button" className="forum-btn forum-btn--ghost forum-btn--small forum-btn--danger-text" disabled={busy !== null}
                onClick={() => setConfirm({ kind: 'reply', id: reply.id })}>{FORUM_TEXT.remove}</button>);
        }
        return actions.length ? <div className="forum-actions">{actions}</div> : null;
    };

    const accepted = topic.acceptedReply;

    return (
        <div className="forum-page">
            <Link to="/forum" className="forum-back"><Icon name="chevronLeft" size={14} /> {FORUM_TEXT.backToList}</Link>

            <article className={`forum-topic${topic.isHidden ? ' forum-topic--hidden' : ''}`} aria-labelledby="forum-topic-title">
                <div className="forum-card__top">
                    <h2 id="forum-topic-title" className="forum-topic__title">{topic.title}</h2>
                    <div className="forum-card__badges">
                        {topic.isHidden && <span className="forum-badge forum-badge--hidden">{FORUM_TEXT.hidden}</span>}
                        {topic.isSolved && <span className="forum-badge forum-badge--solved"><Icon name="check" size={12} /> {FORUM_TEXT.solved}</span>}
                    </div>
                </div>
                <div className="forum-card__meta">
                    <span className="forum-meta__author">{topic.isMine ? 'Вы' : topic.authorFullName}</span>
                    <RoleBadge role={topic.authorRole} />
                    {topic.laboratoryTitle && <span className="forum-lab">{topic.laboratoryTitle}</span>}
                    <time dateTime={topic.createdAtUtc}>{formatForumDate(topic.createdAtUtc)}</time>
                </div>
                <ForumText text={topic.body} className="forum-topic__body" />
                {topic.canModerate && (
                    <div className="forum-actions">
                        <button type="button" className="forum-btn forum-btn--ghost forum-btn--small" disabled={busy !== null}
                            onClick={() => run('hide-topic', () => setTopicHidden(topic.id, !topic.isHidden))}>
                            <Icon name={topic.isHidden ? 'eye' : 'eyeOff'} size={14} /> {topic.isHidden ? FORUM_TEXT.unhide : FORUM_TEXT.hide}
                        </button>
                        <button type="button" className="forum-btn forum-btn--ghost forum-btn--small forum-btn--danger-text" disabled={busy !== null}
                            onClick={() => setConfirm({ kind: 'topic', id: topic.id })}>{FORUM_TEXT.remove}</button>
                    </div>
                )}
            </article>

            {topic.isHidden && <p className="forum-note forum-note--warning">{FORUM_TEXT.hiddenTopicNotice}</p>}
            <ErrorBanner error={actionError} />

            {accepted && (
                <section className="forum-accepted" aria-label={FORUM_TEXT.acceptedTitle}>
                    <h3 className="forum-accepted__title"><Icon name="checkCircle" size={16} /> {FORUM_TEXT.acceptedTitle}</h3>
                    <div className="forum-card__meta">
                        <span className="forum-meta__author">{accepted.isMine ? 'Вы' : accepted.authorFullName}</span>
                        <RoleBadge role={accepted.authorRole} />
                    </div>
                    <ReplyBody reply={accepted} revealed={revealed.has(`accepted:${accepted.id}`)} onToggle={() => toggleSpoiler(`accepted:${accepted.id}`)} />
                </section>
            )}

            <section className="forum-replies" aria-labelledby="forum-replies-title">
                <h3 id="forum-replies-title" className="forum-section-title">
                    {FORUM_TEXT.repliesTitle} <span className="forum-section-title__count">{replies.total}</span>
                </h3>
                {replies.items.length === 0 ? (
                    <p className="forum-empty-inline">{FORUM_TEXT.noReplies}</p>
                ) : (
                    <ol className="forum-reply-list">
                        {replies.items.map(reply => (
                            <li key={reply.id} className={`forum-reply${reply.isAccepted ? ' forum-reply--accepted' : ''}${reply.isHidden ? ' forum-reply--hidden' : ''}`}>
                                <div className="forum-card__meta">
                                    <span className="forum-meta__author">{reply.isMine ? 'Вы' : reply.authorFullName}</span>
                                    <RoleBadge role={reply.authorRole} />
                                    {reply.isSpoiler && <span className="forum-badge forum-badge--spoiler">{FORUM_TEXT.spoilerBadge}</span>}
                                    {reply.isAccepted && <span className="forum-badge forum-badge--solved"><Icon name="check" size={12} /> {FORUM_TEXT.acceptedTitle}</span>}
                                    {reply.isHidden && <span className="forum-badge forum-badge--hidden">{FORUM_TEXT.hidden}</span>}
                                    <time dateTime={reply.createdAtUtc}>{formatForumDate(reply.createdAtUtc)}</time>
                                </div>
                                <ReplyBody reply={reply} revealed={revealed.has(reply.id)} onToggle={() => toggleSpoiler(reply.id)} />
                                {replyActions(reply)}
                            </li>
                        ))}
                    </ol>
                )}
                <ErrorBanner error={repliesError} onRetry={loadMore} />
                {replies.items.length < replies.total && (
                    <button type="button" className="forum-btn forum-btn--secondary forum-more" onClick={loadMore} disabled={loadingMore}>
                        {loadingMore ? FORUM_TEXT.moreLoading : FORUM_TEXT.moreReplies}
                    </button>
                )}
            </section>

            {topic.canReply && (
                <form className="forum-reply-form" onSubmit={submit} noValidate>
                    <label htmlFor={replyId} className="forum-label">{FORUM_TEXT.replyLabel}</label>
                    {restored && text && <p className="forum-hint">{FORUM_TEXT.draftRestored}</p>}
                    <textarea
                        id={replyId}
                        className="forum-input forum-textarea"
                        rows={5}
                        maxLength={FORUM_LIMITS.bodyMax}
                        placeholder={FORUM_TEXT.replyPlaceholder}
                        value={text}
                        aria-invalid={formError ? true : undefined}
                        aria-describedby={formError ? errorId : undefined}
                        onChange={event => { setText(event.target.value); if (formError) setFormError(null); }}
                        onKeyDown={onKeyDown}
                    />
                    <div className="forum-form__row">
                        <label htmlFor={spoilerId} className="forum-checkbox">
                            <input id={spoilerId} type="checkbox" checked={isSpoiler} onChange={event => setIsSpoiler(event.target.checked)} />
                            <span>{FORUM_TEXT.spoilerCheckbox}</span>
                        </label>
                        <span className="forum-counter" aria-live="polite">{FORUM_TEXT.counter(text.length, FORUM_LIMITS.bodyMax)}</span>
                    </div>
                    <p className="forum-hint">{FORUM_TEXT.spoilerHint}</p>
                    {formError && <p id={errorId} className="forum-field-error" role="alert">{formError}</p>}
                    <ErrorBanner error={sendError} />
                    <div className="forum-form__actions">
                        <button type="submit" className="forum-btn forum-btn--primary" disabled={sending}>
                            {sending ? FORUM_TEXT.sending : FORUM_TEXT.send}
                        </button>
                    </div>
                </form>
            )}

            {confirm && (
                <ConfirmDialog
                    title={confirm.kind === 'topic' ? FORUM_TEXT.confirmTitleTopic : FORUM_TEXT.confirmTitleReply}
                    text={confirm.kind === 'topic' ? FORUM_TEXT.confirmText : FORUM_TEXT.confirmReplyText}
                    confirmLabel={FORUM_TEXT.remove}
                    busy={busy !== null}
                    onConfirm={confirmDelete}
                    onCancel={() => setConfirm(null)}
                />
            )}
        </div>
    );
}

export default function ForumTopicPage() {
    const { topicId = '' } = useParams();
    return <TopicView key={topicId} topicId={topicId} />;
}
