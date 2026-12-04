import { lazy, Suspense, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { ListSkeleton } from '../../components/Skeleton/Skeleton';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { COPY_LIMITS } from '../../features/labLifecycle/labLifecycleApi';
import type { CopySource } from '../../features/labLifecycle/CopyLabsDialog';
import type { LabAction, LabActionOutcome } from '../../features/labLifecycle/LabActionDialog';
import type { TeacherLabListItem, TeacherLabsState } from './useTeacherLabs';

const CopyLabsDialog = lazy(() => import('../../features/labLifecycle/CopyLabsDialog'));
const LabActionDialog = lazy(() => import('../../features/labLifecycle/LabActionDialog'));

const DIFFICULTY_LABEL: Record<number, string> = { 1: 'ЛЁГКАЯ', 2: 'СРЕДНЯЯ', 3: 'СЛОЖНАЯ' };
const DIFFICULTY_CLASS: Record<number, string> = { 1: 'easy', 2: 'medium', 3: 'hard' };

const dateFormat = new Intl.DateTimeFormat('ru-RU', { day: '2-digit', month: '2-digit', year: 'numeric' });
const formatDate = (iso: string) => dateFormat.format(new Date(iso));

const TEXT = {
    filter: 'Какие работы показать',
    active: 'Активные',
    archive: 'Архив',
    selectAll: 'Выбрать все',
    select: (title: string) => `Выбрать «${title}»`,
    selected: (count: number) => `Выбрано: ${count}`,
    tooMany: `За раз — не больше ${COPY_LIMITS.maxBulk} работ`,
    copySelected: 'Скопировать выбранные',
    clearSelection: 'Снять выбор',
    copy: 'Скопировать',
    toArchive: 'В архив',
    restore: 'Вернуть',
    remove: 'Удалить',
    published: 'Опубликована',
    draft: 'Черновик',
    archivedAt: (date: string) => `В архиве с ${date}`,
    copyMark: 'Копия',
    deadline: (date: string) => `Срок ${date}`,
    points: (value: number) => `${value} баллов`,
    flag: '🚩 Флаг',
    emptyActive: 'Лабораторных работ ещё нет. Создайте первую!',
    emptyArchive: 'В архиве пусто. Сюда попадают работы прошлых периодов — их отчёты и оценки сохраняются',
    more: 'Показать ещё',
    moreLoading: 'Загружаем…',
    notice: {
        archived: (title: string) => `«${title}» в архиве. Отчёты и оценки сохранены`,
        unarchived: (title: string) => `«${title}» возвращена из архива`,
        deleted: (title: string) => `«${title}» удалена`,
    } satisfies Record<LabActionOutcome, (title: string) => string>,
    dismiss: 'Скрыть',
} as const;

type DialogState =
    | { kind: 'copy'; sources: CopySource[] }
    | { kind: 'action'; action: LabAction; lab: TeacherLabListItem }
    | null;

const toSource = (lab: TeacherLabListItem): CopySource => ({
    id: lab.id, title: lab.title, deadlineAtUtc: lab.deadlineAtUtc ?? null, hasFlag: lab.hasFlag, flagMode: lab.flagMode,
});

export default function TeacherLabsPanel({ labs }: { labs: TeacherLabsState }) {
    const navigate = useNavigate();
    const [selected, setSelected] = useState<ReadonlySet<string>>(new Set());
    const [dialog, setDialog] = useState<DialogState>(null);
    const [notice, setNotice] = useState<string | null>(null);

    const items = labs.items ? [...labs.items].sort((a, b) => labs.archived ? 0 : a.sortOrder - b.sortOrder || a.title.localeCompare(b.title, 'ru')) : null;
    const chosen = items?.filter(lab => selected.has(lab.id)) ?? [];
    const allChosen = items !== null && items.length > 0 && chosen.length === items.length;
    const loading = items === null && (!labs.error || labs.refreshing);

    const switchView = (archived: boolean) => {
        if (archived === labs.archived) return;
        setSelected(new Set());
        setNotice(null);
        labs.setArchived(archived);
    };

    const toggle = (id: string, checked: boolean) => setSelected(prev => {
        const next = new Set(prev);
        if (checked) next.add(id); else next.delete(id);
        return next;
    });

    const onActionDone = (lab: TeacherLabListItem, outcome: LabActionOutcome) => {
        setDialog(null);
        setNotice(TEXT.notice[outcome](lab.title));
        setSelected(prev => { const next = new Set(prev); next.delete(lab.id); return next; });
        labs.reload();
    };

    return (
        <section className="labs-teacher-panel" aria-busy={labs.refreshing || undefined}>
            <div className="labs-teacher-filter">
                <div className="labs-teacher-segmented" role="group" aria-label={TEXT.filter}>
                    {([false, true] as const).map(archived => (
                        <button key={String(archived)} type="button" aria-pressed={labs.archived === archived}
                            className={`labs-teacher-segment${labs.archived === archived ? ' labs-teacher-segment--active' : ''}`}
                            onClick={() => switchView(archived)}>
                            {archived ? TEXT.archive : TEXT.active}
                        </button>
                    ))}
                </div>
                {items && items.length > 0 && (
                    <label className="labs-teacher-select-all">
                        <input type="checkbox" checked={allChosen}
                            onChange={event => setSelected(event.target.checked ? new Set(items.map(lab => lab.id)) : new Set())} />
                        {TEXT.selectAll}
                    </label>
                )}
            </div>

            {notice && (
                <div className="labs-teacher-notice" role="status">
                    <span>{notice}</span>
                    <button type="button" className="labs-teacher-notice-close" onClick={() => setNotice(null)}>{TEXT.dismiss}</button>
                </div>
            )}

            {labs.error && !labs.refreshing && <ErrorBanner error={labs.error} onRetry={labs.reload} />}

            {loading && <ListSkeleton rows={4} itemClassName="labs-teacher-lab-card" listClassName="labs-teacher-labs-list" />}

            {items && items.length === 0 && (
                <div className="labs-empty">{labs.archived ? TEXT.emptyArchive : TEXT.emptyActive}</div>
            )}

            {items && items.length > 0 && (
                <div className="labs-teacher-labs-list">
                    {items.map(lab => {
                        const titleId = `lab-card-title-${lab.id}`;
                        return (
                            <article key={lab.id} className={`labs-teacher-lab-card${lab.archivedAtUtc ? ' labs-teacher-lab-card--archived' : ''}`}>
                                <input type="checkbox" className="labs-teacher-lab-check" aria-label={TEXT.select(lab.title)}
                                    checked={selected.has(lab.id)} onChange={event => toggle(lab.id, event.target.checked)} />
                                <button type="button" className="labs-teacher-lab-open" onClick={() => navigate(`/labs/${lab.id}`)}>
                                    <span className="labs-teacher-lab-header">
                                        <span className="labs-teacher-lab-title" id={titleId}>{lab.title}</span>
                                        {lab.archivedAtUtc
                                            ? <span className="labs-teacher-lab-badge labs-teacher-lab-badge--archived">{TEXT.archivedAt(formatDate(lab.archivedAtUtc))}</span>
                                            : <span className={`labs-teacher-lab-badge labs-teacher-lab-badge--${lab.isPublished ? 'published' : 'draft'}`}>
                                                {lab.isPublished ? TEXT.published : TEXT.draft}
                                            </span>}
                                    </span>
                                    {lab.shortDescription && <span className="labs-teacher-lab-desc">{lab.shortDescription}</span>}
                                    <span className="labs-teacher-lab-meta">
                                        <span className={`labs-item-difficulty labs-item-difficulty--${DIFFICULTY_CLASS[lab.difficulty] ?? 'hard'}`}>
                                            {DIFFICULTY_LABEL[lab.difficulty]}
                                        </span>
                                        <span className="labs-teacher-lab-block">{lab.block}</span>
                                        <span className="labs-item-points">{TEXT.points(lab.maxPoints)}</span>
                                        {lab.deadlineAtUtc && <span className="labs-teacher-lab-deadline">{TEXT.deadline(formatDate(lab.deadlineAtUtc))}</span>}
                                        {lab.hasFlag && <span className="labs-teacher-lab-flag">{TEXT.flag}</span>}
                                        {lab.sourceLaboratoryId && <span className="labs-teacher-lab-copy">{TEXT.copyMark}</span>}
                                    </span>
                                </button>
                                <div className="labs-teacher-lab-actions">
                                    <button type="button" className="labs-teacher-action" aria-describedby={titleId}
                                        onClick={() => setDialog({ kind: 'copy', sources: [toSource(lab)] })}>{TEXT.copy}</button>
                                    {lab.archivedAtUtc ? <>
                                        <button type="button" className="labs-teacher-action" aria-describedby={titleId}
                                            onClick={() => setDialog({ kind: 'action', action: 'unarchive', lab })}>{TEXT.restore}</button>
                                        <button type="button" className="labs-teacher-action labs-teacher-action--danger" aria-describedby={titleId}
                                            onClick={() => setDialog({ kind: 'action', action: 'delete', lab })}>{TEXT.remove}</button>
                                    </> : (
                                        <button type="button" className="labs-teacher-action" aria-describedby={titleId}
                                            onClick={() => setDialog({ kind: 'action', action: 'archive', lab })}>{TEXT.toArchive}</button>
                                    )}
                                </div>
                            </article>
                        );
                    })}
                </div>
            )}

            {labs.hasMore && (
                <div className="labs-teacher-more">
                    {labs.moreError && <ErrorBanner error={labs.moreError} />}
                    <button type="button" className="labs-teacher-action" onClick={() => void labs.loadMore()} disabled={labs.loadingMore}>
                        {labs.loadingMore ? TEXT.moreLoading : TEXT.more}
                    </button>
                </div>
            )}

            {chosen.length > 0 && (
                <div className="labs-teacher-bulkbar" role="region" aria-label={TEXT.selected(chosen.length)}>
                    <span className="labs-teacher-bulkbar-count" aria-live="polite">{TEXT.selected(chosen.length)}</span>
                    {chosen.length > COPY_LIMITS.maxBulk && <span className="labs-teacher-bulkbar-hint">{TEXT.tooMany}</span>}
                    <button type="button" className="labs-teacher-action" onClick={() => setSelected(new Set())}>{TEXT.clearSelection}</button>
                    <button type="button" className="labs-teacher-action labs-teacher-action--primary" disabled={chosen.length > COPY_LIMITS.maxBulk}
                        onClick={() => setDialog({ kind: 'copy', sources: chosen.map(toSource) })}>{TEXT.copySelected}</button>
                </div>
            )}

            <Suspense fallback={null}>
                {dialog?.kind === 'copy' && (
                    <CopyLabsDialog sources={dialog.sources} onClose={() => setDialog(null)}
                        onCopied={() => { setSelected(new Set()); labs.reload(); }}
                        onOpenCopy={id => navigate(`/labs/${id}`)} />
                )}
                {dialog?.kind === 'action' && (
                    <LabActionDialog action={dialog.action} lab={dialog.lab} onClose={() => setDialog(null)}
                        onDone={outcome => onActionDone(dialog.lab, outcome)} />
                )}
            </Suspense>
        </section>
    );
}
