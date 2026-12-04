import { useEffect, useMemo, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import axiosInstance from '../../utils/axiosInstance';
import { parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { ConfirmDialog } from '../../components/Dialog/ConfirmDialog';
import CustomSelect from '../../components/CustomSelect/CustomSelect';
import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import {
    credentialsCsv, downloadText, previewImport, runImport, type ImportPreview, type ImportResultRow, type PreviewStatus,
} from '../../features/users/usersApi';
import { printCredentials } from '../UsersPage/printCredentials';
import '../../components/HeroPanel/HeroPanel.css';
import './UsersImportPage.css';

/** Мастер импорта студентов (макет m08): файл → проверка → создание; до подтверждения ничего не создаётся. */
const TEXT = {
    back: 'Пользователи',
    title: 'Импорт студентов',
    titleInGroup: (group: string) => `Импорт студентов в группу ${group}`,
    steps: ['Загрузить файл', 'Проверить', 'Создать и пригласить'],
    stepUploadHint: 'RTF-список из деканата',
    stepCheckHint: (rows: number, errors: number) => `${rows} ${plural(rows, ['строка', 'строки', 'строк'])}, ${errors} с ошибками`,
    stepCreateHint: 'письма со ссылкой',
    stepDoneHint: (created: number) => `создано ${created}`,
    chooseFile: 'Выбрать RTF-файл',
    fileLabel: 'Файл со списком группы',
    formats: 'Формат: RTF из деканата (колонки «№», «Личный номер», «ФИО»). До 2000 строк за раз. Почта студента — личный номер@urfu.ru.',
    checking: 'Проверяем файл…',
    previewFailed: 'Не удалось проверить файл. Проверьте, что это RTF-список группы, и попробуйте ещё раз.',
    tableTitle: 'Что будет создано',
    filters: { all: 'Все', errors: 'С ошибками', ready: 'Готовы' },
    filtersLabel: 'Показать строки',
    columns: ['Строка', 'ФИО', 'Почта', 'Итог'],
    status: {
        ready: 'Будет создан',
        invalid: 'Ошибка в данных',
        duplicate: 'Повтор в файле',
        taken: 'Почта занята',
    } as Record<PreviewStatus, string>,
    takenBy: (name: string) => `Почта занята: ${name}`,
    noRows: 'Строк с таким итогом нет',
    summaryTitle: 'Итог проверки',
    willCreate: 'будут созданы',
    skipped: 'пропущены',
    group: 'Группа',
    noGroup: 'Без группы',
    invite: 'Каждому придёт письмо для подтверждения почты. Временный пароль покажем один раз после создания.',
    errorsNote: 'Строки с ошибками не создаются. Исправьте файл и загрузите снова или продолжите без них.',
    create: (n: number) => `Создать ${n} ${plural(n, ['студента', 'студентов', 'студентов'])}`,
    nothingToCreate: 'Создавать некого: все строки с ошибками',
    backToFile: 'Назад к файлу',
    confirmTitle: 'Создать студентов?',
    confirmText: (n: number, group: string | null) =>
        `${n} ${plural(n, ['учётная запись', 'учётные записи', 'учётных записей'])} появятся${group ? ` в группе ${group}` : ' без группы'}. Строки с ошибками будут пропущены.`,
    creating: 'Создаём…',
    importFailed: 'Не удалось создать студентов. Ничего не сохранено — попробуйте ещё раз.',
    doneTitle: (created: number, failed: number) => `Создано ${created}${failed ? `, не создано ${failed}` : ''}`,
    passwordsOnce: 'Временные пароли показаны один раз: скачайте или распечатайте их сейчас. При первом входе студент сменит пароль.',
    downloadCsv: 'Скачать CSV',
    print: 'Распечатать',
    doneColumns: ['ФИО', 'Почта', 'Временный пароль'],
    failedTitle: 'Не созданы',
    toUsers: 'К пользователям',
    another: 'Импортировать ещё файл',
} as const;

function plural(n: number, forms: [string, string, string]) {
    const mod10 = n % 10, mod100 = n % 100;
    if (mod10 === 1 && mod100 !== 11) return forms[0];
    if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return forms[1];
    return forms[2];
}

type Step = 'upload' | 'check' | 'done';
type RowFilter = keyof typeof TEXT.filters;
interface GroupItem { id: string; name: string }

export default function UsersImportPage() {
    const [searchParams] = useSearchParams();
    const [step, setStep] = useState<Step>('upload');
    const [file, setFile] = useState<File | null>(null);
    const [preview, setPreview] = useState<ImportPreview | null>(null);
    const [checking, setChecking] = useState(false);
    const [previewError, setPreviewError] = useState<ApiErrorInfo | null>(null);
    const [filter, setFilter] = useState<RowFilter>('all');
    const [groups, setGroups] = useState<GroupItem[]>([]);
    const [groupsLoading, setGroupsLoading] = useState(true);
    const [groupId, setGroupId] = useState(searchParams.get('group') ?? '');
    const [confirming, setConfirming] = useState(false);
    const [importing, setImporting] = useState(false);
    const [importError, setImportError] = useState<ApiErrorInfo | null>(null);
    const [result, setResult] = useState<ImportResultRow[] | null>(null);
    const fileInput = useRef<HTMLInputElement>(null);
    const heading = useRef<HTMLHeadingElement>(null);

    useEffect(() => {
        const controller = new AbortController();
        axiosInstance.get<GroupItem[]>('/public/api/v1/admin/groups', { signal: controller.signal })
            .then(response => setGroups(response.data))
            .catch(() => { /* без списка групп импорт идёт «без группы» */ })
            .finally(() => { if (!controller.signal.aborted) setGroupsLoading(false); });
        return () => controller.abort();
    }, []);

    // Смена шага объявляется переносом фокуса на заголовок шага
    useEffect(() => { heading.current?.focus(); }, [step]);

    const groupName = groups.find(group => group.id === groupId)?.name ?? null;
    const errors = preview ? preview.rows.filter(row => row.status !== 'ready').length : 0;
    const visibleRows = useMemo(() => (preview?.rows ?? []).filter(row =>
        filter === 'all' || (filter === 'ready' ? row.status === 'ready' : row.status !== 'ready')), [preview, filter]);

    const check = async (selected: File) => {
        setFile(selected);
        setChecking(true);
        setPreviewError(null);
        try {
            const data = await previewImport(selected);
            setPreview(data);
            setFilter(data.skipped > 0 ? 'errors' : 'all');
            setStep('check');
        } catch (err) {
            setPreviewError(parseApiError(err, { fallback: TEXT.previewFailed }));
        } finally {
            setChecking(false);
        }
    };

    const create = async () => {
        if (!file || importing) return;
        setImporting(true);
        setImportError(null);
        try {
            setResult(await runImport(file, groupId));
            setConfirming(false);
            setStep('done');
        } catch (err) {
            setImportError(parseApiError(err, { fallback: TEXT.importFailed }));
        } finally {
            setImporting(false);
        }
    };

    const restart = () => {
        setStep('upload');
        setFile(null);
        setPreview(null);
        setResult(null);
        setPreviewError(null);
    };

    const created = result?.filter(row => row.success) ?? [];
    const failed = result?.filter(row => !row.success) ?? [];
    const stepIndex = step === 'upload' ? 0 : step === 'check' ? 1 : 2;
    const stepHints = [
        file?.name ?? TEXT.stepUploadHint,
        preview ? TEXT.stepCheckHint(preview.rows.length, errors) : '',
        result ? TEXT.stepDoneHint(created.length) : TEXT.stepCreateHint,
    ];

    return (
        <div className="uimp-page">
            <Link className="uimp-back" to="/users">← {TEXT.back}</Link>

            <section className="hero-panel uimp-hero" aria-labelledby="uimp-title">
                <h1 className="hero-panel__title uimp-hero__title" id="uimp-title">
                    {groupName ? TEXT.titleInGroup(groupName) : TEXT.title}
                </h1>
                <ol className="uimp-steps">
                    {TEXT.steps.map((label, index) => (
                        <li key={label} className={`uimp-step${index < stepIndex || step === 'done' ? ' uimp-step--done' : ''}`}
                            aria-current={index === stepIndex && step !== 'done' ? 'step' : undefined}>
                            <span className="uimp-step__mark" aria-hidden="true">{index < stepIndex || step === 'done' ? '✓' : index + 1}</span>
                            <span>
                                <span className="uimp-step__label">{label}</span>
                                {stepHints[index] && <span className="uimp-step__hint">{stepHints[index]}</span>}
                            </span>
                        </li>
                    ))}
                </ol>
            </section>

            {step === 'upload' && (
                <section className="uimp-card uimp-upload" aria-labelledby="uimp-upload-title">
                    <h2 className="uimp-card__title" id="uimp-upload-title" ref={heading} tabIndex={-1}>{TEXT.steps[0]}</h2>
                    <input ref={fileInput} id="uimp-file" className="uimp-file-input" type="file" accept=".rtf,application/rtf,text/rtf"
                        aria-label={TEXT.fileLabel} disabled={checking}
                        onChange={event => { const selected = event.target.files?.[0]; event.target.value = ''; if (selected) void check(selected); }} />
                    <button type="button" className="uimp-btn uimp-btn--primary" disabled={checking}
                        onClick={() => fileInput.current?.click()}>
                        {checking ? TEXT.checking : TEXT.chooseFile}
                    </button>
                    <p className="uimp-muted">{TEXT.formats}</p>
                    {checking && <SkeletonRegion className="uimp-checking" label={TEXT.checking}>
                        {Array.from({ length: 4 }, (_, i) => <Skeleton key={i} height={18} />)}
                    </SkeletonRegion>}
                    <ErrorBanner error={previewError} onRetry={file ? () => void check(file) : undefined} />
                </section>
            )}

            {step === 'check' && preview && (
                <div className="uimp-check">
                    <section className="uimp-card" aria-labelledby="uimp-table-title">
                        <div className="uimp-card__head">
                            <h2 className="uimp-card__title" id="uimp-table-title" ref={heading} tabIndex={-1}>{TEXT.tableTitle}</h2>
                            <div className="uimp-filters" role="group" aria-label={TEXT.filtersLabel}>
                                {(Object.keys(TEXT.filters) as RowFilter[]).map(key => (
                                    <button key={key} type="button" className="uimp-filter" aria-pressed={filter === key} onClick={() => setFilter(key)}>
                                        {TEXT.filters[key]}
                                        <span className="uimp-filter__count">
                                            {key === 'all' ? preview.rows.length : key === 'ready' ? preview.ready : errors}
                                        </span>
                                    </button>
                                ))}
                            </div>
                        </div>
                        <div className="uimp-table-wrap">
                            <table className="uimp-table">
                                <thead><tr>{TEXT.columns.map(title => <th key={title} scope="col">{title}</th>)}</tr></thead>
                                <tbody>
                                    {visibleRows.map(row => (
                                        <tr key={row.row} className={row.status === 'ready' ? undefined : 'uimp-row--error'}>
                                            <td className="uimp-num">{row.row}</td>
                                            <td className="uimp-name">{row.fullName}</td>
                                            <td>{row.email}</td>
                                            <td>
                                                <span className={`uimp-status uimp-status--${row.status}`}>
                                                    {row.status === 'taken' && row.takenBy ? TEXT.takenBy(row.takenBy) : TEXT.status[row.status]}
                                                </span>
                                                {row.status === 'invalid' && row.message && <span className="uimp-reason">{row.message}</span>}
                                            </td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                            {visibleRows.length === 0 && <p className="uimp-muted uimp-empty">{TEXT.noRows}</p>}
                        </div>
                    </section>

                    <aside className="uimp-side" aria-label={TEXT.summaryTitle}>
                        <section className="uimp-card" aria-labelledby="uimp-summary-title">
                            <h2 className="uimp-card__title" id="uimp-summary-title">{TEXT.summaryTitle}</h2>
                            <dl className="uimp-totals">
                                <div><dt>{TEXT.willCreate}</dt><dd>{preview.ready}</dd></div>
                                <div><dt>{TEXT.skipped}</dt><dd>{preview.skipped}</dd></div>
                            </dl>
                            <span className="uimp-label" id="uimp-group-label">{TEXT.group}</span>
                            <CustomSelect aria-labelledby="uimp-group-label" loading={groupsLoading} value={groupId} onChange={setGroupId}
                                options={[{ value: '', label: TEXT.noGroup }, ...groups.map(group => ({ value: group.id, label: group.name }))]} />
                            <p className="uimp-muted">{TEXT.invite}</p>
                        </section>
                        {preview.skipped > 0 && <p className="uimp-warning">{TEXT.errorsNote}</p>}
                        <button type="button" className="uimp-btn uimp-btn--primary uimp-btn--wide" disabled={preview.ready === 0}
                            onClick={() => { setImportError(null); setConfirming(true); }}>
                            {preview.ready === 0 ? TEXT.nothingToCreate : TEXT.create(preview.ready)}
                        </button>
                        <button type="button" className="uimp-btn uimp-btn--wide" onClick={restart}>{TEXT.backToFile}</button>
                    </aside>
                </div>
            )}

            {step === 'done' && result && (
                <section className="uimp-card" aria-labelledby="uimp-done-title">
                    <h2 className="uimp-card__title" id="uimp-done-title" ref={heading} tabIndex={-1}>
                        {TEXT.doneTitle(created.length, failed.length)}
                    </h2>
                    {created.some(row => row.password) && <>
                        <p className="uimp-warning">{TEXT.passwordsOnce}</p>
                        <div className="uimp-actions">
                            <button type="button" className="uimp-btn uimp-btn--primary"
                                onClick={() => downloadText(credentialsCsv(result), 'доступы-студентов.csv')}>{TEXT.downloadCsv}</button>
                            <button type="button" className="uimp-btn" onClick={() => {
                                const target = window.open('', '_blank');
                                if (target) printCredentials(target, created.filter((row): row is ImportResultRow & { password: string } => !!row.password));
                            }}>{TEXT.print}</button>
                        </div>
                        <div className="uimp-table-wrap">
                            <table className="uimp-table">
                                <thead><tr>{TEXT.doneColumns.map(title => <th key={title} scope="col">{title}</th>)}</tr></thead>
                                <tbody>
                                    {created.map(row => (
                                        <tr key={row.email}>
                                            <td className="uimp-name">{row.fullName}</td>
                                            <td>{row.email}</td>
                                            <td><code className="uimp-password">{row.password}</code></td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                        </div>
                    </>}
                    {failed.length > 0 && <>
                        <h3 className="uimp-subtitle">{TEXT.failedTitle}</h3>
                        <ul className="uimp-failed">
                            {failed.map(row => <li key={row.email}>{row.fullName} — {row.email}: {row.error?.message}</li>)}
                        </ul>
                    </>}
                    <div className="uimp-actions">
                        <Link className="uimp-btn" to="/users">{TEXT.toUsers}</Link>
                        <button type="button" className="uimp-btn" onClick={restart}>{TEXT.another}</button>
                    </div>
                </section>
            )}

            {confirming && preview && (
                <ConfirmDialog title={TEXT.confirmTitle} description={TEXT.confirmText(preview.ready, groupName)}
                    confirmLabel={TEXT.create(preview.ready)} busyLabel={TEXT.creating} busy={importing} error={importError}
                    onConfirm={() => void create()} onCancel={() => setConfirming(false)} />
            )}
        </div>
    );
}
