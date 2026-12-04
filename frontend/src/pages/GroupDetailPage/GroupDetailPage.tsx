import { useEffect, useState } from 'react';
import { Link, useParams, useSearchParams } from 'react-router-dom';
import axiosInstance from '../../utils/axiosInstance';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import MultiUserPicker from '../../components/MultiUserPicker/MultiUserPicker';
import type { PickerUser } from '../../components/MultiUserPicker/MultiUserPicker';
import { useApiResource } from '../../hooks/useApiResource';
import { GroupDetailSkeleton, GroupWorksSkeleton } from './GroupSkeleton';
import { GroupWorks, type GroupWork } from './GroupWorks';
import '../../components/HeroPanel/HeroPanel.css';
import './GroupDetailPage.css';

type GroupMember = {
    userId: string;
    fullName: string;
    email: string;
};

type GroupDetail = {
    id: string;
    name: string;
    createdAt: string;
    students: GroupMember[];
    teachers: GroupMember[];
};

type UserItem = {
    id: string;
    fullName: string;
    email: string;
    role: number; // 0=student, 1=teacher, 2=admin, 3=superadmin
};

type Tab = 'students' | 'works' | 'teachers';
const TABS: Tab[] = ['students', 'works', 'teachers'];
const ROLE_TEACHER = 1;

/** Тексты экрана группы (макет m13). */
const TEXT = {
    groups: 'Группы',
    loadError: 'Не удалось загрузить группу. Проверьте соединение и попробуйте снова.',
    notFound: 'Группа не найдена или удалена',
    toGroups: 'К списку групп',
    summary: (students: number, teachers: number, works: number | null) => [
        `${students} ${plural(students, ['студент', 'студента', 'студентов'])}`,
        `${teachers} ${plural(teachers, ['преподаватель', 'преподавателя', 'преподавателей'])}`,
        works === null ? null : `${works} ${plural(works, ['работа назначена', 'работы назначено', 'работ назначено'])}`,
    ].filter(Boolean).join(' · '),
    import: 'Импортировать в эту группу',
    assign: 'Назначить работу',
    tabs: { students: 'Студенты', works: 'Назначенные работы', teachers: 'Преподаватели' } as Record<Tab, string>,
    tabsLabel: 'Разделы группы',
    worksError: 'Не удалось загрузить работы группы.',
    noStudents: 'В группе пока нет студентов. Добавьте их справа или импортируйте список.',
    noTeachers: 'Группу пока никто не ведёт.',
    addStudents: 'Добавить студентов',
    addStudentsHint: 'Студент состоит в одной группе, поэтому в списке — только те, у кого группы ещё нет.',
    addTeachers: 'Добавить преподавателей',
    pickStudents: 'Выбрать студентов',
    pickTeachers: 'Выбрать преподавателей',
    noFreeStudents: 'Все студенты уже распределены по группам',
    noFreeTeachers: 'Нет доступных преподавателей',
    remove: (name: string) => `Убрать из группы: ${name}`,
    addFailed: 'Не удалось добавить. Проверьте соединение и попробуйте снова.',
    removeFailed: 'Не удалось убрать из группы. Попробуйте снова.',
} as const;

function plural(n: number, forms: [string, string, string]) {
    const mod10 = n % 10, mod100 = n % 100;
    if (mod10 === 1 && mod100 !== 11) return forms[0];
    if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return forms[1];
    return forms[2];
}

const initials = (name: string) => name.split(/\s+/).filter(Boolean).slice(0, 2).map(part => part[0]?.toUpperCase()).join('');
const byName = (a: GroupMember, b: GroupMember) => a.fullName.localeCompare(b.fullName, 'ru');

function MemberList({ members, empty, teacher, removingId, onRemove }: {
    members: GroupMember[]; empty: string; teacher?: boolean; removingId: string | null; onRemove: (id: string) => void;
}) {
    if (members.length === 0) return <p className="gdp-members-empty">{empty}</p>;
    return <ul className="gdp-members">
        {[...members].sort(byName).map(member => (
            <li key={member.userId} className="gdp-member-row">
                <span className={`gdp-member-avatar${teacher ? ' gdp-member-avatar--teacher' : ''}`} aria-hidden="true">{initials(member.fullName)}</span>
                <span className="gdp-member-info">
                    <span className="gdp-member-name">{member.fullName}</span>
                    <span className="gdp-member-email">{member.email}</span>
                </span>
                <button type="button" className="gdp-remove-btn" disabled={removingId === member.userId}
                    onClick={() => onRemove(member.userId)} aria-label={TEXT.remove(member.fullName)}>
                    <span aria-hidden="true">×</span>
                </button>
            </li>
        ))}
    </ul>;
}

const GroupDetailPage = () => {
    const { groupId = '' } = useParams<{ groupId: string }>();
    const [searchParams, setSearchParams] = useSearchParams();
    const tab: Tab = (TABS as string[]).includes(searchParams.get('tab') ?? '') ? searchParams.get('tab') as Tab : 'students';

    const [group, setGroup] = useState<GroupDetail | null>(null);
    const [allUsers, setAllUsers] = useState<UserItem[]>([]);
    const [ungroupedStudents, setUngroupedStudents] = useState<GroupMember[]>([]);
    const [loading, setLoading] = useState(true);
    const [loadError, setLoadError] = useState<ApiErrorInfo | null>(null);
    const [attempt, setAttempt] = useState(0);
    const [actionError, setActionError] = useState<ApiErrorInfo | null>(null);
    const [removingId, setRemovingId] = useState<string | null>(null);
    // Работы — отдельный блок: их сбой не прячет состав группы
    const works = useApiResource<GroupWork[]>(groupId ? `/public/api/v1/admin/groups/${groupId}/laboratories` : null, TEXT.worksError);

    useEffect(() => {
        const controller = new AbortController();
        const signal = controller.signal;
        Promise.all([
            axiosInstance.get<GroupDetail>(`/public/api/v1/admin/groups/${groupId}`, { signal }),
            axiosInstance.get<UserItem[]>('/public/api/v1/user/get-all', { signal }),
            axiosInstance.get<GroupMember[]>('/public/api/v1/admin/groups/ungrouped-students', { signal }),
        ]).then(([groupRes, usersRes, ungroupedRes]) => {
            setGroup(groupRes.data);
            setAllUsers(usersRes.data);
            setUngroupedStudents(ungroupedRes.data);
            setLoadError(null);
        }).catch(error => {
            const info = parseApiError(error, { fallback: TEXT.loadError });
            if (!info.isCancelled) setLoadError(info);
        }).finally(() => { if (!signal.aborted) setLoading(false); });
        return () => controller.abort();
    }, [groupId, attempt]);

    const refreshMembers = async () => {
        const [groupRes, ungroupedRes] = await Promise.all([
            axiosInstance.get<GroupDetail>(`/public/api/v1/admin/groups/${groupId}`),
            axiosInstance.get<GroupMember[]>('/public/api/v1/admin/groups/ungrouped-students'),
        ]);
        setGroup(groupRes.data);
        setUngroupedStudents(ungroupedRes.data);
    };

    const addMembers = async (kind: 'students' | 'teachers', userIds: string[]) => {
        setActionError(null);
        try {
            await axiosInstance.post(`/public/api/v1/admin/groups/${groupId}/${kind}/bulk`, { userIds });
            await refreshMembers();
            works.reload();
        } catch (error) {
            setActionError(parseApiError(error, { fallback: TEXT.addFailed }));
        }
    };

    const removeMember = async (kind: 'students' | 'teachers', userId: string) => {
        setRemovingId(userId);
        setActionError(null);
        try {
            await axiosInstance.delete(`/public/api/v1/admin/groups/${groupId}/${kind}/${userId}`);
            setGroup(prev => prev ? { ...prev, [kind]: prev[kind].filter(member => member.userId !== userId) } : prev);
            if (kind === 'students') {
                const ungrouped = await axiosInstance.get<GroupMember[]>('/public/api/v1/admin/groups/ungrouped-students');
                setUngroupedStudents(ungrouped.data);
            }
        } catch (error) {
            setActionError(parseApiError(error, { fallback: TEXT.removeFailed }));
        } finally {
            setRemovingId(null);
        }
    };

    if (loading) return <GroupDetailSkeleton />;
    if (!group) {
        const missing = loadError?.status === 404;
        return <div className="gdp-page">
            {missing
                ? <div className="gdp-empty" role="alert"><p>{TEXT.notFound}</p><Link className="gdp-btn" to="/groups">{TEXT.toGroups}</Link></div>
                : <ErrorBanner error={loadError ?? TEXT.loadError} onRetry={() => { setLoading(true); setAttempt(value => value + 1); }} />}
        </div>;
    }

    const memberTeacherIds = new Set(group.teachers.map(t => t.userId));
    // Студенты состоят максимум в одной группе — предлагаем только тех, кто без группы
    const studentCandidates: PickerUser[] = ungroupedStudents.map(s => ({ id: s.userId, fullName: s.fullName, email: s.email }));
    // Преподаватели могут вести несколько групп — предлагаем всех, кроме уже добавленных
    const teacherCandidates: PickerUser[] = allUsers
        .filter(u => u.role === ROLE_TEACHER && !memberTeacherIds.has(u.id))
        .map(u => ({ id: u.id, fullName: u.fullName, email: u.email }));
    const counts: Record<Tab, number | null> = {
        students: group.students.length,
        // Черновик ещё не назначен студентам: в шапке считаются только опубликованные работы
        works: works.data ? works.data.filter((work) => work.isPublished).length : null,
        teachers: group.teachers.length,
    };
    const selectTab = (next: Tab) => {
        const params = new URLSearchParams(searchParams);
        if (next === 'students') params.delete('tab'); else params.set('tab', next);
        setSearchParams(params, { replace: true });
    };
    const onTabKey = (event: React.KeyboardEvent, index: number) => {
        if (event.key !== 'ArrowRight' && event.key !== 'ArrowLeft') return;
        event.preventDefault();
        const next = TABS[(index + (event.key === 'ArrowRight' ? 1 : TABS.length - 1)) % TABS.length];
        selectTab(next);
        document.getElementById(`gdp-tab-${next}`)?.focus();
    };
    const importHref = `/users/import?group=${encodeURIComponent(group.id)}`;
    const assignHref = `/labs/create?group=${encodeURIComponent(group.id)}`;

    return (
        <div className="gdp-page">
            <nav className="gdp-breadcrumb" aria-label="Навигация">
                <Link className="gdp-breadcrumb-link" to="/groups">{TEXT.groups}</Link>
                <span className="gdp-breadcrumb-sep" aria-hidden="true">/</span>
                <span className="gdp-breadcrumb-current" aria-current="page">{group.name}</span>
            </nav>

            <section className="hero-panel gdp-hero" aria-labelledby="gdp-title">
                <div>
                    <h2 className="hero-panel__title gdp-hero__title" id="gdp-title">{group.name}</h2>
                    <p className="hero-panel__sub">{TEXT.summary(group.students.length, group.teachers.length, counts.works)}</p>
                </div>
                <div className="gdp-hero__actions">
                    <Link className="hero-panel__secondary gdp-hero__btn" to={importHref}>{TEXT.import}</Link>
                    <Link className="hero-panel__primary gdp-hero__btn" to={assignHref}>{TEXT.assign}</Link>
                </div>
            </section>

            <div className="gdp-tabs" role="tablist" aria-label={TEXT.tabsLabel}>
                {TABS.map((key, index) => (
                    <button key={key} type="button" role="tab" id={`gdp-tab-${key}`} aria-selected={tab === key}
                        aria-controls={`gdp-panel-${key}`} tabIndex={tab === key ? 0 : -1} className="gdp-tab"
                        onClick={() => selectTab(key)} onKeyDown={event => onTabKey(event, index)}>
                        {TEXT.tabs[key]}
                        {counts[key] !== null && <span className="gdp-tab__count">{counts[key]}</span>}
                    </button>
                ))}
            </div>

            <ErrorBanner error={actionError} />

            <div role="tabpanel" id={`gdp-panel-${tab}`} aria-labelledby={`gdp-tab-${tab}`}>
                {tab === 'works' ? (
                    <section className="gdp-section">
                        <ErrorBanner error={works.error} onRetry={works.reload} />
                        {works.loading && !works.data ? <GroupWorksSkeleton />
                            : works.data && <GroupWorks works={works.data} assignHref={assignHref} />}
                    </section>
                ) : (
                    <div className="gdp-layout">
                        <section className="gdp-section" aria-label={TEXT.tabs[tab]}>
                            {tab === 'students'
                                ? <MemberList members={group.students} empty={TEXT.noStudents} removingId={removingId}
                                    onRemove={id => void removeMember('students', id)} />
                                : <MemberList members={group.teachers} empty={TEXT.noTeachers} teacher removingId={removingId}
                                    onRemove={id => void removeMember('teachers', id)} />}
                        </section>
                        <section className="gdp-section gdp-add" aria-labelledby="gdp-add-title">
                            <h3 className="gdp-section-title" id="gdp-add-title">{tab === 'students' ? TEXT.addStudents : TEXT.addTeachers}</h3>
                            {/* Один способ добавления: список с поиском и множественным выбором */}
                            {tab === 'students' ? <>
                                <MultiUserPicker users={studentCandidates} onAdd={ids => addMembers('students', ids)} accent="student"
                                    triggerLabel={TEXT.pickStudents} emptyText={TEXT.noFreeStudents} />
                                <p className="gdp-hint">{TEXT.addStudentsHint}</p>
                            </> : (
                                <MultiUserPicker users={teacherCandidates} onAdd={ids => addMembers('teachers', ids)} accent="teacher"
                                    triggerLabel={TEXT.pickTeachers} emptyText={TEXT.noFreeTeachers} />
                            )}
                        </section>
                    </div>
                )}
            </div>
        </div>
    );
};

export default GroupDetailPage;
