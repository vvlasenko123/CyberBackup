import { Skeleton, SkeletonRegion, TableSkeleton } from '../../components/Skeleton/Skeleton';
import { useState, useEffect, useRef } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import axiosInstance from '../../utils/axiosInstance';
import { ConfirmDialog } from '../../components/Dialog/ConfirmDialog';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import './GroupsPage.css';

type GroupsPageResponse = {
    items: GroupListItem[];
    totalCount: number;
};

/** Группы грузятся страницами: список растёт кнопкой «Показать ещё» */
export const GROUPS_PAGE_SIZE = 30;

const TEXT = {
    loadError: 'Не удалось загрузить группы. Проверьте соединение и попробуйте ещё раз.',
    retry: 'Повторить',
    more: 'Показать ещё',
    loadingMore: 'Загрузка…',
    moreError: 'Не удалось загрузить следующие группы. Попробуйте ещё раз.',
    shown: (shown: number, total: number) => `Показано ${shown} из ${total}`,
};

function fetchGroupsPage(page: number, signal?: AbortSignal) {
    return axiosInstance
        .get<GroupsPageResponse>('/public/api/v1/admin/groups', { params: { page, pageSize: GROUPS_PAGE_SIZE }, signal })
        .then(res => res.data);
}

type GroupListItem = {
    id: string;
    name: string;
    studentCount: number;
    teacherCount: number;
    createdAt: string;
};

const GroupsPage = () => {
    const navigate = useNavigate();
    const [groups, setGroups] = useState<GroupListItem[]>([]);
    const [total, setTotal] = useState(0);
    const [loading, setLoading] = useState(true);
    const [loadError, setLoadError] = useState<string | null>(null);
    const [loadingMore, setLoadingMore] = useState(false);
    const [nextPage, setNextPage] = useState(2);
    const [reload, setReload] = useState(0);
    const [modalOpen, setModalOpen] = useState(false);
    const [newGroupName, setNewGroupName] = useState('');
    const [creating, setCreating] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const [renamingId, setRenamingId] = useState<string | null>(null);
    const [renameValue, setRenameValue] = useState('');
    const inputRef = useRef<HTMLInputElement>(null);

    // Первая страница; при создании группы и по «Повторить» список перечитывается с начала
    useEffect(() => {
        const controller = new AbortController();
        fetchGroupsPage(1, controller.signal)
            .then(data => {
                setGroups(data.items);
                setTotal(data.totalCount);
                setNextPage(2);
                setLoadError(null);
            })
            .catch(() => {
                if (!controller.signal.aborted) setLoadError(TEXT.loadError);
            })
            .finally(() => {
                if (!controller.signal.aborted) setLoading(false);
            });
        return () => controller.abort();
    }, [reload]);

    const retry = () => {
        setLoading(true);
        setReload(r => r + 1);
    };

    const loadMore = async () => {
        if (loadingMore) return;
        setLoadingMore(true);
        setError(null);
        try {
            const data = await fetchGroupsPage(nextPage);
            setGroups(prev => {
                const known = new Set(prev.map(g => g.id));
                return [...prev, ...data.items.filter(g => !known.has(g.id))];
            });
            setTotal(data.totalCount);
            setNextPage(p => p + 1);
        } catch {
            setError(TEXT.moreError);
        } finally {
            setLoadingMore(false);
        }
    };

    const openModal = () => {
        setNewGroupName('');
        setError(null);
        setModalOpen(true);
        setTimeout(() => inputRef.current?.focus(), 50);
    };

    const closeModal = () => {
        if (creating) return;
        setModalOpen(false);
        setNewGroupName('');
        setError(null);
    };

    const handleCreate = async () => {
        if (!newGroupName.trim() || creating) return;
        setCreating(true);
        setError(null);
        try {
            await axiosInstance.post('/public/api/v1/admin/groups', { name: newGroupName.trim() });
            setModalOpen(false);
            setNewGroupName('');
            setReload(r => r + 1);
        } catch {
            setError('Не удалось создать группу');
        } finally {
            setCreating(false);
        }
    };

    const startRename = (groupId: string, currentName: string) => {
        setRenamingId(groupId);
        setRenameValue(currentName);
    };

    const cancelRename = () => {
        setRenamingId(null);
        setRenameValue('');
    };

    const submitRename = async (groupId: string) => {
        const name = renameValue.trim();
        if (!name) return;
        try {
            await axiosInstance.put(`/public/api/v1/admin/groups/${groupId}`, { name });
            setGroups(prev => prev.map(g => (g.id === groupId ? { ...g, name } : g)));
            cancelRename();
        } catch (e: unknown) {
            const err = e as { response?: { data?: { message?: string } } };
            setError(err?.response?.data?.message || 'Не удалось переименовать группу');
        }
    };

    // Удаление — через общий Dialog вместо системного confirm() (А7)
    const [pendingDelete, setPendingDelete] = useState<{ id: string; name: string } | null>(null);
    const [deleting, setDeleting] = useState(false);
    const [deleteError, setDeleteError] = useState<ApiErrorInfo | null>(null);

    const handleDelete = (groupId: string, groupName: string) => {
        setDeleteError(null);
        setPendingDelete({ id: groupId, name: groupName });
    };

    const confirmDelete = async () => {
        if (!pendingDelete || deleting) return;
        setDeleting(true);
        setDeleteError(null);
        try {
            await axiosInstance.delete(`/public/api/v1/admin/groups/${pendingDelete.id}`);
            setGroups(prev => prev.filter(g => g.id !== pendingDelete.id));
            setTotal(t => Math.max(0, t - 1));
            setPendingDelete(null);
        } catch (err) {
            setDeleteError(parseApiError(err, { fallback: 'Не удалось удалить группу. Проверьте соединение и попробуйте снова.' }));
        } finally {
            setDeleting(false);
        }
    };

    if (loading) return <div className="groups-page">
        <SkeletonRegion><div className="groups-header"><Skeleton width={180} height={40} /></div></SkeletonRegion>
        <TableSkeleton columns={4} tableClassName="groups-table" cardClassName="groups-table-wrap" />
    </div>;

    return (
        <div className="groups-page">
            <div className="groups-header">
                <button className="groups-create-btn" onClick={openModal}>
                    + Создать группу
                </button>
            </div>

            {error && !modalOpen && <div className="groups-error" role="alert">{error}</div>}

            {loadError ? (
                <div className="groups-error" role="alert">
                    {loadError}{' '}
                    <button type="button" className="groups-rename-btn" onClick={retry}>{TEXT.retry}</button>
                </div>
            ) : groups.length === 0 ? (
                <div className="groups-empty">Групп ещё нет. Создайте первую группу.</div>
            ) : (
                <div className="groups-table-wrap">
                    <table className="groups-table">
                        <thead>
                            <tr>
                                <th className="groups-th--name">Название</th>
                                <th className="groups-th--count">Студентов</th>
                                <th className="groups-th--count">Преподавателей</th>
                                <th></th>
                            </tr>
                        </thead>
                        <tbody>
                            {groups.map(group => (
                                <tr
                                    key={group.id}
                                    className="groups-row"
                                    onClick={() => { if (renamingId !== group.id) navigate(`/groups/${group.id}`); }}
                                >
                                    <td className="groups-cell--name">
                                        {renamingId === group.id ? (
                                            <input
                                                className="groups-rename-input"
                                                autoFocus
                                                value={renameValue}
                                                onClick={e => e.stopPropagation()}
                                                onChange={e => setRenameValue(e.target.value)}
                                                onKeyDown={e => {
                                                    e.stopPropagation();
                                                    if (e.key === 'Enter') submitRename(group.id);
                                                    if (e.key === 'Escape') cancelRename();
                                                }}
                                            />
                                        ) : (
                                            <Link className="groups-name-link" to={`/groups/${group.id}`} onClick={e => e.stopPropagation()}>{group.name}</Link>
                                        )}
                                    </td>
                                    <td className="groups-cell--count">{group.studentCount}</td>
                                    <td className="groups-cell--count">{group.teacherCount}</td>
                                    <td>
                                        <div className="groups-row-actions">
                                            {renamingId === group.id ? (
                                                <>
                                                    <button
                                                        className="groups-rename-btn"
                                                        onClick={e => { e.stopPropagation(); submitRename(group.id); }}
                                                    >
                                                        Сохранить
                                                    </button>
                                                    <button
                                                        className="groups-rename-btn"
                                                        onClick={e => { e.stopPropagation(); cancelRename(); }}
                                                    >
                                                        Отмена
                                                    </button>
                                                </>
                                            ) : (
                                                <button
                                                    className="groups-rename-btn"
                                                    onClick={e => { e.stopPropagation(); startRename(group.id, group.name); }}
                                                >
                                                    Переименовать
                                                </button>
                                            )}
                                            <button
                                                className="groups-delete-btn"
                                                onClick={e => { e.stopPropagation(); handleDelete(group.id, group.name); }}
                                            >
                                                Удалить
                                            </button>
                                        </div>
                                    </td>
                                </tr>
                            ))}
                        </tbody>
                    </table>
                    {groups.length < total && (
                        <div className="groups-more">
                            <span className="groups-more__info">{TEXT.shown(groups.length, total)}</span>
                            <button
                                type="button"
                                className="groups-more__btn"
                                onClick={loadMore}
                                disabled={loadingMore}
                                aria-busy={loadingMore}
                            >
                                {loadingMore ? TEXT.loadingMore : TEXT.more}
                            </button>
                        </div>
                    )}
                </div>
            )}

            {modalOpen && (
                <div className="groups-modal-overlay" onClick={closeModal}>
                    <div className="groups-modal" role="dialog" aria-modal="true" aria-labelledby="groups-modal-title"
                        onClick={e => e.stopPropagation()}>
                        <h3 className="groups-modal-title" id="groups-modal-title">Новая группа</h3>
                        <input
                            ref={inputRef}
                            className="groups-modal-input"
                            type="text"
                            aria-label="Название группы"
                            placeholder="Например: РИ-111111"
                            value={newGroupName}
                            onChange={e => setNewGroupName(e.target.value)}
                            onKeyDown={e => {
                                if (e.key === 'Enter') handleCreate();
                                if (e.key === 'Escape') closeModal();
                            }}
                        />
                        {error && <div className="groups-modal-error">{error}</div>}
                        <div className="groups-modal-actions">
                            <button className="groups-modal-cancel" onClick={closeModal} disabled={creating}>
                                Отмена
                            </button>
                            <button
                                className="groups-modal-confirm"
                                onClick={handleCreate}
                                disabled={creating || !newGroupName.trim()}
                            >
                                {creating ? 'Создание...' : 'Создать'}
                            </button>
                        </div>
                    </div>
                </div>
            )}
            {pendingDelete && (
                <ConfirmDialog title="Удалить группу?" danger busy={deleting} error={deleteError}
                    description={`Группа «${pendingDelete.name}» будет удалена, студенты и преподаватели — откреплены от неё. Вернуть группу будет нельзя.`}
                    confirmLabel="Удалить" busyLabel="Удаляем…"
                    onConfirm={() => void confirmDelete()} onCancel={() => setPendingDelete(null)} />
            )}
        </div>
    );
};

export default GroupsPage;
