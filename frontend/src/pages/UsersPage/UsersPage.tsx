import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import React, { useState, useEffect, useRef } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import axiosInstance from '../../utils/axiosInstance';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { ConfirmDialog } from '../../components/Dialog/ConfirmDialog';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import CustomSelect from '../../components/CustomSelect/CustomSelect';
import { RowMenu } from '../../components/RowMenu/RowMenu';
import { requestPasswordReset } from '../../features/auth/recoveryApi';
import { fetchUsers, ROLE_FILTERS, type RoleCounts, type RoleFilter, type UserRow, type UsersListPage } from '../../features/users/usersApi';
import { UsersTableSkeleton } from './UsersSkeleton';
import './UsersPage.css';

type UserRoleStr = 'student' | 'teacher' | 'admin' | 'superadmin';

interface CreateForm {
    fullName: string;
    email: string;
    password: string;
    role: number;
}

interface GroupListItem {
    id: string;
    name: string;
}

const ROLE_LABELS: Record<number, string> = {
    0: 'Студент',
    1: 'Преподаватель',
    2: 'Администратор',
    3: 'Суперадмин',
};

const ROLE_CLASS: Record<number, UserRoleStr> = {
    0: 'student',
    1: 'teacher',
    2: 'admin',
    3: 'superadmin',
};

/** Страница пользователей с сервера (EXTRA-PERF): список больше не грузится целиком */
export const PAGE_SIZE = 15;
const SEARCH_DEBOUNCE_MS = 300;

/** Тексты экрана (макет m07). */
const TEXT = {
    title: 'Пользователи',
    loadError: 'Не удалось загрузить пользователей. Проверьте соединение и попробуйте ещё раз.',
    tabs: { all: 'Все', student: 'Студенты', teacher: 'Преподаватели', admin: 'Админы' } as Record<RoleFilter, string>,
    tabsLabel: 'Роль',
    import: 'Импорт студентов',
    add: 'Добавить пользователя',
    search: 'Имя или почта',
    allGroups: 'Все группы',
    groupLabel: 'Группа',
    columns: ['Пользователь', 'Роль', 'Группа', 'Статус', ''],
    blocked: 'Заблокирован',
    mustChange: 'Сменит пароль при входе',
    active: 'Активен',
    edit: 'Изменить',
    actions: (name: string) => `Действия: ${name}`,
    block: 'Заблокировать',
    unblock: 'Разблокировать',
    sendReset: 'Отправить ссылку для сброса пароля',
    remove: 'Удалить',
    emptyFiltered: 'Никого не нашли. Измените поиск или фильтры.',
    empty: 'Пользователей пока нет. Добавьте первого или импортируйте группу.',
    resetFilters: 'Сбросить фильтры',
    shown: (shown: number, total: number) => `Показано ${shown} из ${total}`,
    page: (page: number, pages: number) => `Страница ${page} из ${pages}`,
    prev: 'Предыдущая страница',
    next: 'Следующая страница',
    deleteTitle: 'Удалить пользователя?',
    /** Текст зависит от роли удаляемого: что именно удалит сервер (каскады в БД), см. DeleteUserService */
    deleteText: (name: string, role: number) => {
        const head = `Учётная запись «${name}» будет удалена, все её сессии закроются.`;
        const tail = 'Если человек просто ушёл, лучше заблокировать. Отменить удаление нельзя.';
        const middle = role === 0
            ? 'Отчёты, оценки и вопросы студента удалятся вместе с ней.'
            : role === 1
                ? 'Созданные им работы останутся без автора, а сам он исчезнет из своих групп. Его новости, события календаря, ответы на вопросы и сообщения на форуме удалятся. Проверенные им отчёты и оценки студентов сохранятся.'
                : 'Новости и события календаря, которые он создал, удалятся вместе с ней.';
        return `${head} ${middle} ${tail}`;
    },
    roleField: 'Роль',
    blockTitle: 'Заблокировать пользователя?',
    blockText: (name: string) => `«${name}» не сможет войти, открытые сессии закроются. Работы и оценки сохранятся, разблокировать можно в любой момент.`,
    unblockTitle: 'Разблокировать пользователя?',
    unblockText: (name: string) => `«${name}» снова сможет войти со своим паролем.`,
    resetTitle: 'Отправить ссылку для сброса пароля?',
    resetText: (email: string) => `Письмо со ссылкой придёт на ${email}. Ссылка действует 30 минут; если адрес не подтверждён, письмо не отправится.`,
    resetSent: (email: string) => `Ссылка для сброса пароля отправлена на ${email}`,
    actionFailed: {
        delete: 'Не удалось удалить пользователя. Проверьте соединение и попробуйте снова.',
        block: 'Не удалось заблокировать пользователя. Проверьте соединение и попробуйте снова.',
        unblock: 'Не удалось разблокировать пользователя. Проверьте соединение и попробуйте снова.',
        reset: 'Не удалось отправить ссылку. Проверьте соединение и попробуйте снова.',
    },
} as const;

type PendingAction = { kind: 'delete' | 'block' | 'unblock' | 'reset'; user: UserRow };

interface UsersResult {
    key: string;
    data: UsersListPage | null;
    error: ApiErrorInfo | null;
}

const roleOf = (value: string | null): RoleFilter =>
    (ROLE_FILTERS as string[]).includes(value ?? '') ? value as RoleFilter : 'all';

/** Роли, которые можно выдать из формы (суперадмин создаётся только сидом) */
const ROLE_OPTIONS = [0, 1, 2].map(value => ({ value: String(value), label: ROLE_LABELS[value] }));

const tabCount = (filter: RoleFilter, counts: RoleCounts | undefined) =>
    !counts ? null : filter === 'all' ? counts.student + counts.teacher + counts.admin : counts[filter];

const CopyButton: React.FC<{ text: string }> = ({ text }) => {
    const [copied, setCopied] = useState(false);

    const handleCopy = () => {
        navigator.clipboard.writeText(text).then(() => {
            setCopied(true);
            setTimeout(() => setCopied(false), 1500);
        });
    };

    return (
        <button
            className="users-copy-btn"
            onClick={handleCopy}
            title="Копировать пароль"
        >
            {copied ? '✓' : '⎘'}
        </button>
    );
};

export const UsersPage: React.FC = () => {
    // Фильтры и страница — в адресе: ссылкой можно поделиться, «Назад» возвращает к тому же списку
    const [searchParams, setSearchParams] = useSearchParams();
    const role = roleOf(searchParams.get('role'));
    const groupId = searchParams.get('group') ?? '';
    const query = searchParams.get('q') ?? '';
    const page = Math.max(1, Number(searchParams.get('page')) || 1);
    const [search, setSearch] = useState(query);
    const [reload, setReload] = useState(0);
    const [result, setResult] = useState<UsersResult | null>(null);

    const updateParams = (changes: Record<string, string | null>) => {
        const next = new URLSearchParams(searchParams);
        for (const [key, value] of Object.entries(changes)) {
            if (value) next.set(key, value); else next.delete(key);
        }
        setSearchParams(next, { replace: true });
    };

    const [showCreate, setShowCreate] = useState(false);
    const [form, setForm] = useState<CreateForm>({ fullName: '', email: '', password: '', role: 0 });
    const [creating, setCreating] = useState(false);
    const [createError, setCreateError] = useState<string | null>(null);

    const [editUser, setEditUser] = useState<UserRow | null>(null);
    const [editForm, setEditForm] = useState({ fullName: '', email: '', role: 0, isActive: true });
    const [editPassword, setEditPassword] = useState('');
    const [savingEdit, setSavingEdit] = useState(false);
    const [editError, setEditError] = useState<string | null>(null);
    const [editLoading, setEditLoading] = useState(false);
    const editRequest = useRef(0);

    const [groups, setGroups] = useState<GroupListItem[]>([]);
    const [groupsLoading, setGroupsLoading] = useState(true);

    const [pending, setPending] = useState<PendingAction | null>(null);
    const [acting, setActing] = useState(false);
    const [actionError, setActionError] = useState<ApiErrorInfo | null>(null);
    const [notice, setNotice] = useState<string | null>(null);

    // Поиск уходит на сервер после паузы в наборе и начинает список с первой страницы
    useEffect(() => {
        const next = search.trim();
        if (next === query) return;
        const timer = setTimeout(() => {
            const params = new URLSearchParams(searchParams);
            if (next) params.set('q', next); else params.delete('q');
            params.delete('page');
            setSearchParams(params, { replace: true });
        }, SEARCH_DEBOUNCE_MS);
        return () => clearTimeout(timer);
    }, [search, query, searchParams, setSearchParams]);

    // Страница с сервера; устаревший ответ (смена фильтра или страницы) отменяется
    const requestKey = `${page}|${role}|${groupId}|${query}|${reload}`;
    useEffect(() => {
        const controller = new AbortController();
        fetchUsers({ page, pageSize: PAGE_SIZE, role, groupId, search: query }, controller.signal)
            .then(data => setResult({ key: requestKey, data, error: null }))
            .catch((error: unknown) => {
                if (controller.signal.aborted) return;
                const info = parseApiError(error, { fallback: TEXT.loadError });
                setResult(prev => ({ key: requestKey, data: prev?.data ?? null, error: info }));
            });
        return () => controller.abort();
    }, [requestKey, page, role, groupId, query]);

    const loading = result?.key !== requestKey;
    const data = result?.data ?? null;
    const users = data?.items ?? [];
    const totalCount = data?.totalCount ?? 0;
    const error = loading ? null : result?.error ?? null;
    const refreshUsers = () => setReload(r => r + 1);
    const filtered = role !== 'all' || !!groupId || !!query;

    useEffect(() => {
        const controller = new AbortController();
        axiosInstance.get<GroupListItem[]>('/public/api/v1/admin/groups', { signal: controller.signal })
            .then(res => setGroups(res.data))
            .catch(() => { /* фильтр групп необязателен: без него список работает */ })
            .finally(() => { if (!controller.signal.aborted) setGroupsLoading(false); });
        return () => controller.abort();
    }, []);

    const totalPages = Math.max(1, Math.ceil(totalCount / PAGE_SIZE));
    const setPage = (next: number) => updateParams({ page: next > 1 ? String(next) : null });

    const handleCreate = async () => {
        if (!form.fullName.trim() || !form.email.trim() || !form.password.trim()) return;
        setCreating(true);
        setCreateError(null);
        try {
            await axiosInstance.post('/public/api/v1/user/create', {
                fullName: form.fullName.trim(),
                email: form.email.trim(),
                password: form.password.trim(),
                role: form.role,
            });
            setShowCreate(false);
            setForm({ fullName: '', email: '', password: '', role: 0 });
            refreshUsers();
        } catch (e: unknown) {
            const err = e as { response?: { data?: { message?: string } } };
            setCreateError(err?.response?.data?.message || 'Не удалось создать пользователя');
        } finally {
            setCreating(false);
        }
    };

    const openAction = (kind: PendingAction['kind'], user: UserRow) => {
        setActionError(null);
        setNotice(null);
        setPending({ kind, user });
    };

    // Опасные и заметные действия строки — только через подтверждение (А7)
    const confirmAction = async () => {
        if (!pending || acting) return;
        const { kind, user } = pending;
        setActing(true);
        setActionError(null);
        try {
            if (kind === 'delete') {
                await axiosInstance.delete(`/public/api/v1/user/delete/${user.id}`);
                if (users.length === 1 && page > 1) setPage(page - 1); else refreshUsers();
            } else if (kind === 'reset') {
                await requestPasswordReset(user.email);
                setNotice(TEXT.resetSent(user.email));
            } else {
                await axiosInstance.put(`/public/api/v1/user/update/${user.id}`, {
                    fullName: user.fullName,
                    email: user.email,
                    role: user.role,
                    isActive: kind === 'unblock',
                    password: null,
                    mustChangePassword: user.mustChangePassword,
                });
                refreshUsers();
            }
            setPending(null);
        } catch (err) {
            setActionError(parseApiError(err, { fallback: TEXT.actionFailed[kind] }));
        } finally {
            setActing(false);
        }
    };

    const openEdit = async (u: UserRow) => {
        const request = ++editRequest.current;
        setEditUser(u);
        setEditLoading(true);
        setEditError(null);
        setEditPassword('');
        try {
            const res = await axiosInstance.get(`/public/api/v1/user/get/${u.id}`);
            if (request !== editRequest.current) return;
            setEditForm({
                fullName: res.data.fullName,
                email: res.data.email,
                role: res.data.role,
                isActive: res.data.isActive ?? true,
            });
        } catch {
            if (request !== editRequest.current) return;
            setEditForm({ fullName: u.fullName, email: u.email, role: u.role, isActive: u.isActive ?? true });
        } finally {
            if (request === editRequest.current) setEditLoading(false);
        }
    };

    const generatePassword = () => {
        const chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789';
        const values = crypto.getRandomValues(new Uint32Array(12));
        setEditPassword(Array.from(values, value => chars[value % chars.length]).join(''));
    };

    const handleSaveEdit = async () => {
        if (!editUser) return;
        if (!editForm.fullName.trim() || !editForm.email.trim()) return;
        setSavingEdit(true);
        setEditError(null);
        try {
            await axiosInstance.put(`/public/api/v1/user/update/${editUser.id}`, {
                fullName: editForm.fullName.trim(),
                email: editForm.email.trim(),
                role: editForm.role,
                isActive: editForm.isActive,
                password: editPassword ? editPassword : null,
                mustChangePassword: editPassword ? true : false,
            });
            setEditUser(null);
            refreshUsers();
        } catch (e: unknown) {
            const err = e as { response?: { data?: { message?: string } } };
            setEditError(err?.response?.data?.message || 'Не удалось сохранить изменения');
        } finally {
            setSavingEdit(false);
        }
    };

    const dialog = pending && {
        delete: { title: TEXT.deleteTitle, text: TEXT.deleteText(pending.user.fullName, pending.user.role), confirm: TEXT.remove, busy: 'Удаляем…', danger: true },
        block: { title: TEXT.blockTitle, text: TEXT.blockText(pending.user.fullName), confirm: TEXT.block, busy: 'Блокируем…', danger: true },
        unblock: { title: TEXT.unblockTitle, text: TEXT.unblockText(pending.user.fullName), confirm: TEXT.unblock, busy: 'Сохраняем…', danger: false },
        reset: { title: TEXT.resetTitle, text: TEXT.resetText(pending.user.email), confirm: 'Отправить', busy: 'Отправляем…', danger: false },
    }[pending.kind];

    return (
        <div className="users-page">
            <div className="users-toolbar">
                <div className="users-tabs" role="group" aria-label={TEXT.tabsLabel}>
                    {ROLE_FILTERS.map(filter => {
                        const count = tabCount(filter, data?.roleCounts);
                        return (
                            <button key={filter} type="button" className="users-tab" aria-pressed={role === filter}
                                onClick={() => updateParams({ role: filter === 'all' ? null : filter, page: null })}>
                                {TEXT.tabs[filter]}
                                {count !== null && <span className="users-tab__count">{count}</span>}
                            </button>
                        );
                    })}
                </div>
                <div className="users-toolbar__actions">
                    <Link className="users-btn-secondary users-btn-link"
                        to={groupId ? `/users/import?group=${encodeURIComponent(groupId)}` : '/users/import'}>{TEXT.import}</Link>
                    <button type="button" className="users-btn-primary" onClick={() => setShowCreate(true)}>{TEXT.add}</button>
                </div>
            </div>

            <div className="users-filters">
                <label className="users-search-field">
                    <span className="users-sr-only">{TEXT.search}</span>
                    <input className="users-search" type="search" placeholder={TEXT.search} value={search}
                        onChange={e => setSearch(e.target.value)} />
                </label>
                <CustomSelect className="users-group-filter" aria-label={TEXT.groupLabel} loading={groupsLoading}
                    value={groupId} onChange={value => updateParams({ group: value || null, page: null })}
                    options={[{ value: '', label: TEXT.allGroups }, ...groups.map(g => ({ value: g.id, label: g.name }))]} />
            </div>

            {notice && <p className="users-notice" role="status">{notice}</p>}
            {error && <ErrorBanner className="users-error-banner" error={error} onRetry={refreshUsers} />}

            {loading ? (
                <UsersTableSkeleton rows={users.length || PAGE_SIZE} />
            ) : (
                <>
                    <div className="users-table-card users-table-card--menu">
                        <table className="users-table users-table--m07">
                            <thead>
                                <tr>{TEXT.columns.map((title, i) => <th key={i} scope="col">{title || <span className="users-sr-only">Действия</span>}</th>)}</tr>
                            </thead>
                            <tbody>
                                {users.map(u => (
                                    <tr key={u.id}>
                                        <td>
                                            <span className="users-person__name">{u.fullName}</span>
                                            <span className="users-person__email">{u.email}</span>
                                        </td>
                                        <td>
                                            <span className={`users-role-badge users-role-badge--${ROLE_CLASS[u.role] ?? 'student'}`}>
                                                {ROLE_LABELS[u.role] ?? 'Студент'}
                                            </span>
                                        </td>
                                        <td className="users-groups">{u.groupNames.length ? u.groupNames.join(', ') : '—'}</td>
                                        <td>
                                            {!u.isActive ? <span className="users-state users-state--blocked">{TEXT.blocked}</span>
                                                : u.mustChangePassword ? <span className="users-state users-state--pending">{TEXT.mustChange}</span>
                                                    : <span className="users-state">{TEXT.active}</span>}
                                        </td>
                                        <td>
                                            {u.role !== 3 && (
                                                <div className="users-row-actions">
                                                    <button type="button" className="users-btn-secondary" onClick={() => void openEdit(u)}
                                                        aria-label={`${TEXT.edit}: ${u.fullName}`}>{TEXT.edit}</button>
                                                    <RowMenu label={TEXT.actions(u.fullName)} items={[
                                                        u.isActive
                                                            ? { label: TEXT.block, onSelect: () => openAction('block', u) }
                                                            : { label: TEXT.unblock, onSelect: () => openAction('unblock', u) },
                                                        { label: TEXT.sendReset, onSelect: () => openAction('reset', u), disabled: !u.isActive },
                                                        { label: TEXT.remove, onSelect: () => openAction('delete', u), danger: true },
                                                    ]} />
                                                </div>
                                            )}
                                        </td>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                        {users.length === 0 && !error && (
                            <div className="users-empty">
                                <p>{filtered ? TEXT.emptyFiltered : TEXT.empty}</p>
                                {filtered && <button type="button" className="users-btn-secondary"
                                    onClick={() => { setSearch(''); setSearchParams(new URLSearchParams(), { replace: true }); }}>
                                    {TEXT.resetFilters}</button>}
                            </div>
                        )}
                    </div>

                    {totalCount > 0 && (
                        <div className="users-pagination">
                            <span className="users-pagination-info">{TEXT.shown(users.length, totalCount)}</span>
                            {totalPages > 1 && <div className="users-pagination-nav">
                                <button type="button" className="users-pagination-btn users-pagination-btn--arrow"
                                    onClick={() => setPage(page - 1)} disabled={page === 1} aria-label={TEXT.prev}>‹</button>
                                <span className="users-pagination-info">{TEXT.page(page, totalPages)}</span>
                                <button type="button" className="users-pagination-btn users-pagination-btn--arrow"
                                    onClick={() => setPage(page + 1)} disabled={page >= totalPages} aria-label={TEXT.next}>›</button>
                            </div>}
                        </div>
                    )}
                </>
            )}

            {showCreate && (
                <div className="users-modal-overlay" onClick={() => setShowCreate(false)}>
                    <div className="users-modal" onClick={e => e.stopPropagation()}>
                        <h3 className="users-modal__title">Создать пользователя</h3>
                        <div className="users-modal__field">
                            <label className="users-modal__label">ФИО *</label>
                            <input className="users-modal__input" value={form.fullName}
                                onChange={e => setForm(f => ({ ...f, fullName: e.target.value }))} />
                        </div>
                        <div className="users-modal__field">
                            <label className="users-modal__label">Email *</label>
                            <input className="users-modal__input" type="email" value={form.email}
                                onChange={e => setForm(f => ({ ...f, email: e.target.value }))} />
                        </div>
                        <div className="users-modal__field">
                            <label className="users-modal__label">Пароль *</label>
                            <input className="users-modal__input" type="password" value={form.password}
                                onChange={e => setForm(f => ({ ...f, password: e.target.value }))} />
                        </div>
                        <div className="users-modal__field">
                            <span className="users-modal__label" aria-hidden="true">{TEXT.roleField}</span>
                            <CustomSelect aria-label={TEXT.roleField} value={String(form.role)} options={ROLE_OPTIONS}
                                onChange={value => setForm(f => ({ ...f, role: Number(value) }))} />
                        </div>
                        {createError && <div className="users-modal__error">{createError}</div>}
                        <div className="users-modal__actions">
                            <button className="users-btn-secondary" onClick={() => setShowCreate(false)}>Отмена</button>
                            <button className="users-btn-primary" onClick={handleCreate} disabled={creating}>
                                {creating ? 'Создание...' : 'Создать'}
                            </button>
                        </div>
                    </div>
                </div>
            )}

            {editUser && (
                <div className="users-modal-overlay" onClick={() => setEditUser(null)}>
                    <div className="users-modal" onClick={e => e.stopPropagation()}>
                        <h3 className="users-modal__title">Редактировать пользователя</h3>
                        {editLoading ? <SkeletonRegion>
                            {Array.from({ length: 5 }, (_, i) => <div className="users-modal__field" key={i}>
                                <div className="users-modal__label"><Skeleton width={100} height={14} /></div>
                                <Skeleton height={38} />
                            </div>)}
                        </SkeletonRegion> : <>
                        <div className="users-modal__field">
                            <label className="users-modal__label">ФИО *</label>
                            <input className="users-modal__input" value={editForm.fullName}
                                onChange={e => setEditForm(f => ({ ...f, fullName: e.target.value }))} />
                        </div>
                        <div className="users-modal__field">
                            <label className="users-modal__label">Email *</label>
                            <input className="users-modal__input" type="email" value={editForm.email}
                                onChange={e => setEditForm(f => ({ ...f, email: e.target.value }))} />
                        </div>
                        <div className="users-modal__field">
                            <span className="users-modal__label" aria-hidden="true">{TEXT.roleField}</span>
                            <CustomSelect aria-label={TEXT.roleField} value={String(editForm.role)} options={ROLE_OPTIONS}
                                onChange={value => setEditForm(f => ({ ...f, role: Number(value) }))} />
                        </div>
                        <div className="users-modal__field">
                            <label className="users-modal__label">Аккаунт</label>
                            <label className="users-toggle">
                                <input
                                    type="checkbox"
                                    className="users-toggle__input"
                                    checked={editForm.isActive}
                                    onChange={e => setEditForm(f => ({ ...f, isActive: e.target.checked }))}
                                />
                                <span className="users-toggle__track">
                                    <span className="users-toggle__thumb" />
                                </span>
                                <span className="users-toggle__label">
                                    {editForm.isActive ? 'Активен' : 'Неактивен'}
                                </span>
                            </label>
                        </div>
                        <div className="users-modal__field">
                            <label className="users-modal__label">Сбросить пароль</label>
                            <div className="users-modal__password-row">
                                <input className="users-modal__input" type="text"
                                    placeholder="Оставьте пустым, чтобы не менять"
                                    value={editPassword} onChange={e => setEditPassword(e.target.value)} />
                                <button type="button" className="users-btn-secondary" onClick={generatePassword}>
                                    Сгенерировать
                                </button>
                                {editPassword && <CopyButton text={editPassword} />}
                            </div>
                            {editPassword && (
                                <small className="users-modal__hint">
                                    Передайте пароль пользователю — при следующем входе он обязан его сменить.
                                </small>
                            )}
                        </div>
                        {editError && <div className="users-modal__error">{editError}</div>}
                        </>}
                        <div className="users-modal__actions">
                            <button className="users-btn-secondary" onClick={() => setEditUser(null)}>Отмена</button>
                            <button className="users-btn-primary" onClick={handleSaveEdit} disabled={savingEdit || editLoading}>
                                {savingEdit ? 'Сохранение...' : 'Сохранить'}
                            </button>
                        </div>
                    </div>
                </div>
            )}

            {pending && dialog && (
                <ConfirmDialog title={dialog.title} danger={dialog.danger} busy={acting} error={actionError}
                    description={dialog.text} confirmLabel={dialog.confirm} busyLabel={dialog.busy}
                    onConfirm={() => void confirmAction()} onCancel={() => setPending(null)} />
            )}
        </div>
    );
};

export default UsersPage;
