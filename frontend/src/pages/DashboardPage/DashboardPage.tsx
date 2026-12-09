import { ListSkeleton } from '../../components/Skeleton/Skeleton';
import React, { useState, useEffect, useRef, useCallback } from 'react';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { ConfirmDialog } from '../../components/Dialog/ConfirmDialog';
import CustomSelect from '../../components/CustomSelect/CustomSelect';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import axiosInstance from '../../utils/axiosInstance';
import { DEMO_FALLBACK, DEMO_POSTS } from '../../utils/demoData';
import { StudentAside, StudentNextSteps } from './StudentHub';
import { TeacherHero, TeacherQuestions, TeacherWeek } from './TeacherHub';
import { useStudentHubLabs, useTeacherHubData } from './hubData';
import { LinkifiedText } from '../../components/LinkifiedText/LinkifiedText';
import './DashboardPage.css';


const PostCategory = {
    Event: 0,
    Laboratory: 1,
    Information: 2,
} as const;
type PostCategory = typeof PostCategory[keyof typeof PostCategory];


interface PostItemDto {
    id: string;
    title: string;
    content: string;
    authorFullName: string;
    category: PostCategory;
    createdAtUtc: string;
    canDelete?: boolean;
}

interface PagedResult<T> {
    items: T[];
    totalCount: number;
    page: number;
    pageSize: number;
}

const CATEGORY_TABS = [
    { label: 'Все', value: null },
    { label: 'Лабораторные', value: PostCategory.Laboratory },
    { label: 'События', value: PostCategory.Event },
    { label: 'Информация', value: PostCategory.Information },
] as const;

const CATEGORY_META: Record<PostCategory, { badge: string; cls: string }> = {
    [PostCategory.Event]: { badge: 'СОБЫТИЕ', cls: 'event' },
    [PostCategory.Laboratory]: { badge: 'ЛАБА', cls: 'laboratory' },
    [PostCategory.Information]: { badge: 'ИНФО', cls: 'information' },
};

const PUBLISHED_FORMAT = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short' });

const formatDate = (iso: string): string => {
    const d = new Date(iso);
    return Number.isNaN(d.getTime()) ? '' : `Опубликовано: ${PUBLISHED_FORMAT.format(d)}`;
};


interface NewsFeedProps { isTeacher: boolean; }

const CATEGORY_OPTIONS = [
    { label: 'Событие', value: PostCategory.Event },
    { label: 'Лабораторная', value: PostCategory.Laboratory },
    { label: 'Информация', value: PostCategory.Information },
] as const;

const FEED_PAGE_SIZE = 20;

const FEED_TEXT = {
    loadError: 'Не удалось загрузить новости. Проверьте соединение и попробуйте снова.',
    moreError: 'Не удалось загрузить следующие новости. Попробуйте снова.',
    more: 'Показать ещё',
    moreLoading: 'Загружаем…',
    empty: 'Новостей нет',
    deleteConfirm: 'Удалить объявление?',
    deleteConfirmBody: (title: string) => `«${title}» исчезнет из ленты у всех. Вернуть его будет нельзя.`,
    deleteAction: 'Удалить',
    deleteBusy: 'Удаляем…',
    deleteLabel: 'Удалить объявление',
    deleteGone: 'Объявление уже удалено или вам недоступно — убрали его из списка.',
    deleteForbidden: 'Удалять объявление может только его автор или администратор.',
    deleteError: 'Не удалось удалить объявление. Проверьте соединение и попробуйте снова.',
    createError: 'Не удалось опубликовать объявление. Текст сохранён — попробуйте снова.',
} as const;

// Тексты ленты по кодам каталога ошибок (backend/docs/API_ERRORS.md), остальное — общий разбор CB-9
const DELETE_MESSAGES = { 'post.not_found': FEED_TEXT.deleteGone, 'access.forbidden': FEED_TEXT.deleteForbidden };

const NewsFeed: React.FC<NewsFeedProps> = ({ isTeacher }) => {
    const [activeCategory, setActiveCategory] = useState<PostCategory | null>(null);
    const [posts, setPosts] = useState<PostItemDto[]>([]);
    const [totalCount, setTotalCount] = useState(0);
    const [page, setPage] = useState(1);
    const [loading, setLoading] = useState(true);
    const [loadingMore, setLoadingMore] = useState(false);
    const [error, setError] = useState<ApiErrorInfo | null>(null);
    const [moreError, setMoreError] = useState<ApiErrorInfo | null>(null);
    const [actionError, setActionError] = useState<ApiErrorInfo | null>(null);
    const [deletingId, setDeletingId] = useState<string | null>(null);
    // Последний запрос ленты: смена вкладки отменяет предыдущий, поэтому побеждает ответ последней выбранной категории
    const requestRef = useRef<AbortController | null>(null);

    const [formOpen, setFormOpen] = useState(false);
    const [formTitle, setFormTitle] = useState('');
    const [formContent, setFormContent] = useState('');
    const [formCategory, setFormCategory] = useState<PostCategory>(PostCategory.Information);
    const [formSubmitting, setFormSubmitting] = useState(false);
    const [formError, setFormError] = useState<ApiErrorInfo | null>(null);
    const [demo, setDemo] = useState(false);

    // Только сеть: состояния загрузки выставляет вызывающий обработчик (или начальное состояние)
    const requestPosts = useCallback((category: PostCategory | null, nextPage: number) => {
        requestRef.current?.abort();
        const controller = new AbortController();
        requestRef.current = controller;
        const append = nextPage > 1;
        const params = new URLSearchParams({ page: String(nextPage), pageSize: String(FEED_PAGE_SIZE) });
        if (category !== null) params.append('category', String(category));
        axiosInstance
            .get<PagedResult<PostItemDto>>(`/public/api/v1/posts?${params.toString()}`, { signal: controller.signal })
            .then(res => {
                const items = res.data.items ?? [];
                setPosts(prev => append ? [...prev, ...items.filter(p => !prev.some(x => x.id === p.id))] : items);
                setTotalCount(res.data.totalCount ?? items.length);
                setPage(nextPage);
            })
            .catch(err => {
                const info = parseApiError(err, { fallback: append ? FEED_TEXT.moreError : FEED_TEXT.loadError });
                if (info.isCancelled) return;
                if (DEMO_FALLBACK && !append) {
                    setPosts(DEMO_POSTS.filter(p => category === null || p.category === category) as PostItemDto[]);
                    setDemo(true);
                    return;
                }
                if (append) setMoreError(info);
                else setError(info);
            })
            .finally(() => {
                if (controller.signal.aborted) return;
                if (append) setLoadingMore(false);
                else setLoading(false);
            });
    }, []);

    const fetchPosts = (category: PostCategory | null, nextPage = 1) => {
        if (nextPage > 1) {
            setLoadingMore(true);
            setMoreError(null);
        } else {
            setLoading(true);
            setLoadingMore(false);
            setError(null);
            setMoreError(null);
        }
        requestPosts(category, nextPage);
    };

    useEffect(() => {
        requestPosts(null, 1);
        return () => requestRef.current?.abort();
    }, [requestPosts]);

    const handleTab = (val: PostCategory | null) => {
        if (val === activeCategory && !error) return;
        setActiveCategory(val);
        setActionError(null);
        fetchPosts(val);
    };

    // Подтверждение — общий Dialog вместо системного confirm() (А7)
    const [confirmId, setConfirmId] = useState<string | null>(null);
    const confirmPost = posts.find(p => p.id === confirmId) ?? null;

    const handleDeletePost = async (postId: string) => {
        if (deletingId) return;
        setDeletingId(postId);
        setActionError(null);
        try {
            await axiosInstance.delete(`/public/api/v1/posts/${postId}`);
            setPosts(prev => prev.filter(p => p.id !== postId));
            setTotalCount(prev => Math.max(0, prev - 1));
        } catch (err) {
            const info = parseApiError(err, { messages: DELETE_MESSAGES, fallback: FEED_TEXT.deleteError });
            if (info.status === 404) setPosts(prev => prev.filter(p => p.id !== postId));
            setActionError(info);
        } finally {
            setDeletingId(null);
            setConfirmId(null);
        }
    };

    const handleCreatePost = async () => {
        if (!formTitle.trim() || !formContent.trim() || formSubmitting) return;
        setFormSubmitting(true);
        setFormError(null);
        try {
            await axiosInstance.post('/public/api/v1/posts', {
                title: formTitle.trim(),
                content: formContent.trim(),
                category: formCategory,
            });
            setFormOpen(false);
            setFormTitle('');
            setFormContent('');
            setFormCategory(PostCategory.Information);
            fetchPosts(activeCategory);
        } catch (err: unknown) {
            setFormError(parseApiError(err, { fallback: FEED_TEXT.createError }));
        } finally {
            setFormSubmitting(false);
        }
    };

    const hasMore = !demo && posts.length < totalCount;

    return (
        <div className="dash-feed">
            <div className="dash-feed-header">
                <h2 className="dash-title">
                    Новости и объявления
                    {demo && <span className="dash-demo-chip" title="Сервер недоступен — показан пример данных">Демо-данные</span>}
                </h2>
                {isTeacher && (
                    <button
                        className="dash-create-post-btn"
                        onClick={() => setFormOpen(v => !v)}
                    >
                        {formOpen ? 'Отмена' : '+ Объявление'}
                    </button>
                )}
            </div>

            {/* Teacher create-post form */}
            {isTeacher && formOpen && (
                <div className="dash-create-post-form">
                    <div className="dash-create-post-row">
                        <input
                            className="dash-create-post-input"
                            placeholder="Заголовок"
                            aria-label="Заголовок"
                            maxLength={255}
                            value={formTitle}
                            onChange={e => setFormTitle(e.target.value)}
                        />
                        <CustomSelect
                            className="dash-create-post-select"
                            aria-label="Категория"
                            value={String(formCategory)}
                            onChange={value => setFormCategory(Number(value) as PostCategory)}
                            options={CATEGORY_OPTIONS.map(o => ({ value: String(o.value), label: o.label }))}
                        />
                    </div>
                    <textarea
                        className="dash-create-post-textarea"
                        placeholder="Текст объявления..."
                        aria-label="Текст объявления"
                        maxLength={2000}
                        rows={3}
                        value={formContent}
                        onChange={e => setFormContent(e.target.value)}
                    />
                    <ErrorBanner className="dash-error-banner" error={formError} />
                    <button
                        className="dash-create-post-submit"
                        onClick={handleCreatePost}
                        disabled={formSubmitting || !formTitle.trim() || !formContent.trim()}
                    >
                        {formSubmitting ? 'Публикация...' : 'Опубликовать'}
                    </button>
                </div>
            )}

            {/* Filter tabs */}
            <div className="dash-tabs" role="group" aria-label="Категории новостей">
                {CATEGORY_TABS.map(tab => (
                    <button
                        key={String(tab.value)}
                        className={`dash-tab${activeCategory === tab.value ? ' dash-tab--active' : ''}`}
                        aria-pressed={activeCategory === tab.value}
                        onClick={() => handleTab(tab.value)}
                    >
                        {tab.label}
                    </button>
                ))}
            </div>

            <ErrorBanner className="dash-error-banner" error={actionError} />

            {loading ? (
                <ListSkeleton variant="post" rows={Math.min(posts.length, 5) || 3} itemClassName="dash-post" listClassName="dash-post-list" />
            ) : error ? (
                <ErrorBanner error={error} onRetry={() => fetchPosts(activeCategory)} />
            ) : posts.length === 0 ? (
                <div className="dash-empty">{FEED_TEXT.empty}</div>
            ) : (
                <>
                    <div className="dash-post-list">
                        {posts.map(post => {
                            const meta = CATEGORY_META[post.category] ?? CATEGORY_META[PostCategory.Information];
                            return (
                                <article
                                    key={post.id}
                                    className={`dash-post dash-post--${meta.cls}`}
                                >
                                    <div className="dash-post__header">
                                        <h3 className="dash-post__title">{post.title}</h3>
                                        <div className="dash-post__header-actions">
                                            <span className={`dash-post__badge dash-post__badge--${meta.cls}`}>
                                                {meta.badge}
                                            </span>
                                            {post.canDelete && (
                                                <button
                                                    type="button"
                                                    onClick={() => { setActionError(null); setConfirmId(post.id); }}
                                                    className="dash-post__delete-btn"
                                                    title="Удалить"
                                                    aria-label={FEED_TEXT.deleteLabel}
                                                    disabled={deletingId !== null}
                                                >×</button>
                                            )}
                                        </div>
                                    </div>
                                    <LinkifiedText as="p" text={post.content} className="dash-post__content" />
                                    <div className="dash-post__meta">
                                        {post.authorFullName} · {formatDate(post.createdAtUtc)}
                                    </div>
                                </article>
                            );
                        })}
                    </div>
                    <ErrorBanner className="dash-error-banner" error={moreError} onRetry={() => fetchPosts(activeCategory, page + 1)} />
                    {hasMore && (
                        <button
                            type="button"
                            className="dash-more-btn"
                            disabled={loadingMore}
                            onClick={() => fetchPosts(activeCategory, page + 1)}
                        >
                            {loadingMore ? FEED_TEXT.moreLoading : FEED_TEXT.more}
                        </button>
                    )}
                </>
            )}

            {confirmPost && (
                <ConfirmDialog title={FEED_TEXT.deleteConfirm} description={FEED_TEXT.deleteConfirmBody(confirmPost.title)}
                    confirmLabel={FEED_TEXT.deleteAction} busyLabel={FEED_TEXT.deleteBusy} danger busy={deletingId !== null}
                    onConfirm={() => void handleDeletePost(confirmPost.id)} onCancel={() => setConfirmId(null)} />
            )}
        </div>
    );
};


function StudentDashboard() {
    const labs = useStudentHubLabs();
    return (
        <div className="dash-page">
            <StudentNextSteps labs={labs} />
            <div className="dash-grid">
                <NewsFeed isTeacher={false} />
                <StudentAside labs={labs} />
            </div>
        </div>
    );
}

function TeacherDashboard() {
    const hub = useTeacherHubData();
    return (
        <div className="dash-page">
            <TeacherHero {...hub} />
            <div className="dash-grid">
                <div className="dash-main">
                    <TeacherQuestions questions={hub.questions} />
                    <NewsFeed isTeacher />
                </div>
                <TeacherWeek labs={hub.labs} />
            </div>
        </div>
    );
}

/** Главная (HUB-1): студенту — «Дальше», преподавателю — очередь проверки; новости — вторым планом. */
const DashboardPage: React.FC = () => {
    const role = localStorage.getItem('user_role') || 'student';
    if (role === 'admin' || role === 'superadmin') {
        return <div className="dash-page"><NewsFeed isTeacher /></div>;
    }
    return role === 'teacher' ? <TeacherDashboard /> : <StudentDashboard />;
};

export default DashboardPage;
