import { useEffect, useMemo, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import BlockAutocomplete from '../../components/BlockAutocomplete/BlockAutocomplete';
import CustomSelect from '../../components/CustomSelect/CustomSelect';
import DateTimeField from '../../components/DateTimeField/DateTimeField';
import LaboratoryGroups from '../../components/LaboratoryGroups/LaboratoryGroups';
import LaboratoryFlagSettings from '../../components/LaboratoryFlagSettings/LaboratoryFlagSettings';
import { FLAG_MODE } from '../../components/LaboratoryFlagSettings/flagSettings';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import { FileTypeIcon } from '../../components/AttachmentCard/FileTypeIcon';
import { formatFileSize } from '../../utils/files';
import { KEEP_MANUAL, MANUAL_ACCEPT, MANUAL_MAX_BYTES, manualFileError, type LabManual, type ManualChange } from '../labManual/labManual';
import type { ApiErrorInfo } from '../../utils/apiError';
import { describeDeadline, plural } from '../labs/labStatus';
import StudentLabDesktop from '../../pages/LabDetailPage/StudentLabDesktop';
import type { MobileHint, MobileLab } from '../../pages/LabDetailPage/StudentLabMobile';
import {
    clearDraft, draftKey, firstInvalidStep, loadDraft, newHint, saveDraft, SHORT_DESCRIPTION_MAX_LENGTH, STEP_TITLES, STEPS, stepErrors,
    type Difficulty, type Draft, type FieldErrors, type HintDraft, type LabForm, type Step, type WizardState,
} from './labWizardModel';
import '../../components/HeroPanel/HeroPanel.css';
import '../../pages/LabDetailPage/LabDetailPage.css';
import './LabWizard.css';

/** Тексты мастера работы (макет m12). */
const TEXT = {
    labs: 'Лабораторные',
    createTitle: 'Новая лабораторная',
    editTitle: 'Редактирование',
    stepsLabel: 'Шаги создания работы',
    stepOf: (n: number, total: number) => `Шаг ${n} из ${total}`,
    next: (title: string) => `Дальше: ${title.toLowerCase()}`,
    back: 'Назад',
    cancel: 'Отмена',
    create: 'Создать работу',
    save: 'Сохранить изменения',
    saving: 'Сохраняем…',
    draftSaved: (time: string) => `Черновик сохранён автоматически · ${time}`,
    draftFound: (time: string) => `Есть несохранённый черновик от ${time}.`,
    draftResume: 'Продолжить черновик',
    draftDiscard: 'Начать заново',
    draftFlagNote: 'Флаг в черновике не хранится — введите его снова.',
    fixStep: 'Проверьте отмеченные поля',
    title: 'Название',
    titlePlaceholder: 'CSRF и подделка запросов',
    shortDescription: 'Краткое описание',
    shortPlaceholder: 'Одна строка для списка работ',
    shortCounter: (length: number) => `${length}/${SHORT_DESCRIPTION_MAX_LENGTH}`,
    shortCounterLabel: (length: number) => `Символов: ${length} из ${SHORT_DESCRIPTION_MAX_LENGTH}`,
    block: 'Блок',
    blockPlaceholder: 'Веб-безопасность',
    difficulty: 'Сложность',
    difficulties: { 1: 'Лёгкая', 2: 'Средняя', 3: 'Сложная' } as Record<Difficulty, string>,
    // Коротко, чтобы подпись не переносилась и поле стояло в ряд с соседними (UI-7)
    maxPoints: 'Баллы',
    description: 'Задание',
    descriptionPlaceholder: 'Что студент должен сделать и что сдать в отчёте',
    narrative: 'Легенда',
    narrativePlaceholder: 'Необязательно: история, в которую погружается студент',
    goal: 'Цель',
    goalPlaceholder: 'Необязательно: чему научится студент',
    environmentUrl: 'Адрес стенда',
    credentials: 'Учётные данные стенда',
    credentialsPlaceholder: 'guest / guest',
    hints: 'Подсказки',
    hintsNote: 'Студент видит цену подсказки до открытия. Порядок — как в списке.',
    hintTitle: (n: number) => `Подсказка ${n}`,
    hintName: 'Заголовок',
    hintText: 'Текст',
    hintPenalty: 'Штраф, баллов',
    addHint: 'Добавить подсказку',
    removeHint: (n: number) => `Удалить подсказку ${n}`,
    upHint: (n: number) => `Поднять подсказку ${n}`,
    downHint: (n: number) => `Опустить подсказку ${n}`,
    noHints: 'Подсказок нет — их можно добавить сейчас или позже.',
    groupsTitle: 'Кому назначить и до какого срока',
    groupsNote: 'Студенты других групп работу не увидят. Срок общий для всех выбранных групп.',
    deadline: 'Срок сдачи',
    deadlineHint: 'По времени сервера; без срока сдавать можно в любой момент.',
    publication: 'Публикация',
    publish: 'Опубликовать сразу после сохранения',
    publishHint: 'Без публикации работа останется черновиком и студенты её не увидят.',
    previewTitle: 'Глазами студента',
    previewNote: 'Так работу увидит студент. Кнопки здесь не работают.',
    summary: 'Проверьте перед сохранением',
    summaryRows: {
        points: (n: number) => `${n} ${plural(n, ['балл', 'балла', 'баллов'])}`,
        hints: (n: number, paid: number) => n === 0 ? 'без подсказок' : `${n} ${plural(n, ['подсказка', 'подсказки', 'подсказок'])}${paid ? `, платных ${paid}` : ''}`,
        flag: (has: boolean, personal: boolean) => !has ? 'без флага' : personal ? 'флаг персональный' : 'флаг общий',
        groups: (restricted: boolean, n: number) => restricted ? `${n} ${plural(n, ['группа', 'группы', 'групп'])}` : 'все группы',
        published: (yes: boolean) => yes ? 'будет опубликована' : 'останется черновиком',
    },
    miniTask: 'Задание',
    miniHints: (n: number, paid: number) => `Подсказок: ${n}${paid ? ` (платных ${paid})` : ''}`,
    miniFlag: (personal: boolean | null) => personal === null ? 'Флаг: нет' : personal ? 'Флаг: персональный' : 'Флаг: общий',
    miniEmptyTitle: 'Название работы',
    miniAction: 'Сдать отчёт',
    manual: 'Методичка',
    manualHint: `Необязательно. PDF или DOCX до ${formatFileSize(MANUAL_MAX_BYTES)}: пояснения и скриншоты. Студент откроет её из карточки работы.`,
    manualChoose: 'Выбрать файл',
    manualReplace: 'Заменить файл',
    manualRemove: 'Убрать методичку',
    manualUndo: 'Вернуть',
    manualNew: 'Будет загружена при сохранении',
    manualRemoved: (name: string) => `«${name}» будет убрана при сохранении`,
    manualDraftNote: 'Файл методички в черновике не хранится — выберите его снова.',
    miniManual: (has: boolean) => has ? 'Методичка: есть' : 'Методичка: нет',
    summaryManual: (name: string | null) => name ? `методичка «${name}»` : 'без методички',
} as const;

const TIME = new Intl.DateTimeFormat('ru-RU', { hour: '2-digit', minute: '2-digit' });
const DATE_TIME = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' });
const DRAFT_DELAY_MS = 600;

type Props = {
    mode: 'create' | 'edit';
    labId: string | null;
    initial: WizardState;
    /** У сохранённой работы уже есть общий флаг: поле можно оставить пустым */
    hasExpectedFlag?: boolean;
    savedPersonalLabId?: string | null;
    blocks: string[];
    blocksLoading?: boolean;
    saving: boolean;
    saveError: ApiErrorInfo | string | null;
    /** Сохранённая методичка работы (правка); у новой работы — null */
    initialManual?: LabManual | null;
    onSave: (state: WizardState, manual: ManualChange) => Promise<boolean>;
    onCancel: () => void;
};

/** Поле формы: подпись, подсказка и ошибка связаны с полем для чтения с экрана. */
function Field({ id, label, required, error, hint, children }: {
    id: string; label: string; required?: boolean; error?: string; hint?: string; children: React.ReactNode;
}) {
    return <div className="lwz-field">
        <label className="lwz-label" htmlFor={id} id={`${id}-label`}>{label}{required && <span className="lwz-required" aria-hidden="true"> *</span>}</label>
        {children}
        {hint && !error && <span className="lwz-hint" id={`${id}-hint`}>{hint}</span>}
        {error && <span className="lwz-error" id={`${id}-error`}>{error}</span>}
    </div>;
}

const describe = (id: string, error?: string, hint?: string) => error ? `${id}-error` : hint ? `${id}-hint` : undefined;

export default function LabWizard({
    mode, labId, initial, hasExpectedFlag = false, savedPersonalLabId = null, blocks, blocksLoading = false, saving, saveError, onSave, onCancel,
    initialManual = null,
}: Props) {
    const key = draftKey(labId);
    const [state, setState] = useState<WizardState>(initial);
    const [step, setStep] = useState<Step>('basics');
    const [visited, setVisited] = useState<ReadonlySet<Step>>(new Set(['basics']));
    const [shownErrors, setShownErrors] = useState<FieldErrors>({});
    const [pendingDraft, setPendingDraft] = useState<Draft | null>(() => loadDraft(key));
    const [savedAt, setSavedAt] = useState<string | null>(null);
    const [dirty, setDirty] = useState(false);
    const [manualChange, setManualChange] = useState<ManualChange>(KEEP_MANUAL);
    const [manualError, setManualError] = useState('');
    const manualInput = useRef<HTMLInputElement>(null);
    const stepHeading = useRef<HTMLHeadingElement>(null);
    const firstRender = useRef(true);
    const options = useMemo(() => ({ hasExpectedFlag, isNew: mode === 'create' }), [hasExpectedFlag, mode]);
    const index = STEPS.indexOf(step);

    // Черновик пишется после паузы в правке; пока предложен старый черновик, новый его не затирает
    useEffect(() => {
        if (!dirty || pendingDraft) return;
        const timer = setTimeout(() => setSavedAt(saveDraft(key, state, step)), DRAFT_DELAY_MS);
        return () => clearTimeout(timer);
    }, [state, step, dirty, pendingDraft, key]);

    // Смена шага объявляется переносом фокуса на заголовок шага (кроме первого показа)
    useEffect(() => {
        if (firstRender.current) { firstRender.current = false; return; }
        stepHeading.current?.focus();
    }, [step]);

    const clearError = (field: string) => setShownErrors(previous => {
        const next = { ...previous };
        delete next[field];
        return next;
    });
    const update = (next: (previous: WizardState) => WizardState) => {
        setState(next);
        setDirty(true);
    };
    const setForm = <K extends keyof LabForm>(field: K, value: LabForm[K]) => {
        update(previous => ({ ...previous, form: { ...previous.form, [field]: value } }));
        if (shownErrors[field as string]) clearError(field as string);
    };
    const setHint = (hintKey: string, patch: Partial<HintDraft>) =>
        update(previous => ({ ...previous, hints: previous.hints.map(hint => hint.key === hintKey ? { ...hint, ...patch } : hint) }));
    const moveHint = (from: number, to: number) => update(previous => {
        const hints = previous.hints.slice();
        const [moved] = hints.splice(from, 1);
        hints.splice(to, 0, moved);
        return { ...previous, hints };
    });

    const goTo = (next: Step) => {
        setShownErrors({});
        setStep(next);
        setVisited(previous => new Set(previous).add(next));
    };

    const goNext = () => {
        const errors = stepErrors(step, state, options);
        if (Object.keys(errors).length > 0) {
            setShownErrors(errors);
            return;
        }
        goTo(STEPS[index + 1]);
    };

    const submit = async () => {
        const invalid = firstInvalidStep(state, options);
        if (invalid) {
            goTo(invalid);
            setShownErrors(stepErrors(invalid, state, options));
            return;
        }
        if (await onSave(state, manualChange)) clearDraft(key);
    };

    const resumeDraft = () => {
        if (!pendingDraft) return;
        setState(pendingDraft.state);
        setStep(pendingDraft.step);
        setVisited(new Set(STEPS.slice(0, STEPS.indexOf(pendingDraft.step) + 1)));
        setSavedAt(pendingDraft.savedAt);
        setPendingDraft(null);
    };
    const discardDraft = () => {
        clearDraft(key);
        setPendingDraft(null);
    };

    const { form, hints, flag } = state;
    // Какая методичка будет у работы после сохранения: новый файл, сохранённая или никакой
    const manualAfterSave: LabManual | null = manualChange.kind === 'replace'
        ? { id: 'preview', fileName: manualChange.file.name, contentType: manualChange.file.type, sizeBytes: manualChange.file.size }
        : manualChange.kind === 'remove' ? null : initialManual;
    const pickManual = (file: File | undefined) => {
        if (!file) return;
        const error = manualFileError(file);
        setManualError(error ?? '');
        if (!error) setManualChange({ kind: 'replace', file });
        if (manualInput.current) manualInput.current.value = '';
    };
    const paidHints = hints.filter(hint => Number(hint.penalty) > 0).length;
    const errorCount = Object.keys(shownErrors).length;

    const studentLab: MobileLab = {
        id: labId ?? 'preview', title: form.title.trim() || TEXT.miniEmptyTitle, description: form.description.trim(),
        narrative: form.narrative.trim(), goal: form.goal.trim(), environmentUrl: form.environmentUrl.trim() || null,
        credentials: form.credentials.trim() || null, difficulty: form.difficulty, block: form.block.trim(),
        maxPoints: Number(form.maxPoints) || 0, earnedPoints: 0, hasFlag: flag.hasFlag, flagAlreadySubmitted: false,
        flagMode: flag.flagMode, flagTemplate: flag.flagTemplate, standKey: null, reportStatus: 0, allowReportUpload: true,
        deadlineAtUtc: form.deadline ? new Date(form.deadline).toISOString() : null, flagAttempts: null,
        manual: manualAfterSave,
    };
    const studentHints: MobileHint[] = hints.map((hint, i) => ({
        id: hint.key, orderNumber: i + 1, title: hint.title.trim() || null, penaltyPoints: Number(hint.penalty) || 0, isOpened: false, text: null,
    }));
    const miniDeadline = describeDeadline(studentLab.deadlineAtUtc, 0);

    const fieldProps = (id: string, hint?: string) => ({
        id: `lwz-${id}`,
        'aria-invalid': shownErrors[id] ? true : undefined,
        'aria-describedby': describe(`lwz-${id}`, shownErrors[id], hint),
    });

    return (
        <div className="lwz-page">
            <nav className="lwz-breadcrumb" aria-label="Навигация">
                <Link to={labId ? `/labs/${labId}` : '/labs'}>{labId ? (initial.form.title || TEXT.labs) : TEXT.labs}</Link>
                <span aria-hidden="true">/</span>
                <span aria-current="page">{mode === 'create' ? TEXT.createTitle : TEXT.editTitle}</span>
            </nav>

            <section className="hero-panel lwz-hero" aria-label={TEXT.stepsLabel}>
                <h1 className="lwz-sr-only">{mode === 'create' ? TEXT.createTitle : `${TEXT.editTitle}: ${initial.form.title}`}</h1>
                <ol className="lwz-steps">
                    {STEPS.map((item, i) => {
                        const reachable = visited.has(item) && item !== step;
                        const done = i < index || (visited.has(item) && i !== index && Object.keys(stepErrors(item, state, options)).length === 0);
                        return <li key={item} className={`lwz-step${item === step ? ' lwz-step--current' : ''}${done ? ' lwz-step--done' : ''}`}
                            aria-current={item === step ? 'step' : undefined}>
                            <button type="button" className="lwz-step__button" disabled={!reachable} onClick={() => goTo(item)}>
                                <span className="lwz-step__mark" aria-hidden="true">{done && item !== step ? '✓' : i + 1}</span>
                                <span className="lwz-step__label">{STEP_TITLES[item]}</span>
                            </button>
                        </li>;
                    })}
                </ol>
            </section>

            {pendingDraft && (
                <div className="lwz-draft" role="status">
                    <p>
                        {TEXT.draftFound(DATE_TIME.format(new Date(pendingDraft.savedAt)))}
                        {pendingDraft.state.flag.hasFlag && pendingDraft.state.flag.flagMode === FLAG_MODE.static && ` ${TEXT.draftFlagNote}`}
                        {mode === 'create' && ` ${TEXT.manualDraftNote}`}
                    </p>
                    <div className="lwz-draft__actions">
                        <button type="button" className="lwz-btn lwz-btn--primary" onClick={resumeDraft}>{TEXT.draftResume}</button>
                        <button type="button" className="lwz-btn" onClick={discardDraft}>{TEXT.draftDiscard}</button>
                    </div>
                </div>
            )}

            <div className={`lwz-layout${step === 'preview' ? ' lwz-layout--wide' : ''}`}>
                <form className="lwz-main" noValidate onSubmit={event => { event.preventDefault(); if (step === 'preview') void submit(); else goNext(); }}>
                    <section className="lwz-card" aria-labelledby="lwz-step-title">
                        <p className="lwz-kicker">{TEXT.stepOf(index + 1, STEPS.length)}</p>
                        <h2 className="lwz-card__title" id="lwz-step-title" ref={stepHeading} tabIndex={-1}>
                            {step === 'groups' ? TEXT.groupsTitle : step === 'preview' ? TEXT.summary : STEP_TITLES[step]}
                        </h2>
                        {errorCount > 0 && <p className="lwz-error lwz-error--summary" role="alert">{TEXT.fixStep}</p>}

                        {step === 'basics' && <>
                            <Field id="lwz-title" label={TEXT.title} required error={shownErrors.title}>
                                <input className="lwz-input" {...fieldProps('title')} value={form.title} maxLength={300}
                                    placeholder={TEXT.titlePlaceholder} onChange={event => setForm('title', event.target.value)} />
                            </Field>
                            <Field id="lwz-shortDescription" label={TEXT.shortDescription} error={shownErrors.shortDescription}>
                                {/* maxLength не даёт набрать больше, но старый длинный текст не обрезает: его сокращают сами */}
                                <input className="lwz-input" {...fieldProps('shortDescription')} value={form.shortDescription}
                                    maxLength={SHORT_DESCRIPTION_MAX_LENGTH}
                                    aria-describedby={[describe('lwz-shortDescription', shownErrors.shortDescription), 'lwz-shortDescription-counter'].filter(Boolean).join(' ')}
                                    placeholder={TEXT.shortPlaceholder} onChange={event => setForm('shortDescription', event.target.value)} />
                                <span id="lwz-shortDescription-counter" aria-label={TEXT.shortCounterLabel(form.shortDescription.length)}
                                    className={`lwz-counter${form.shortDescription.length > SHORT_DESCRIPTION_MAX_LENGTH ? ' lwz-counter--over' : ''}`}>
                                    {TEXT.shortCounter(form.shortDescription.length)}
                                </span>
                            </Field>
                            <div className="lwz-row">
                                <Field id="lwz-block" label={TEXT.block} required error={shownErrors.block}>
                                    <BlockAutocomplete id="lwz-block" invalid={Boolean(shownErrors.block)} describedBy={describe('lwz-block', shownErrors.block)}
                                        value={form.block} onChange={value => setForm('block', value)} suggestions={blocks} loading={blocksLoading}
                                        placeholder={TEXT.blockPlaceholder} inputClassName="lwz-input" />
                                </Field>
                                <Field id="lwz-difficulty" label={TEXT.difficulty}>
                                    <CustomSelect className="lwz-select" id="lwz-difficulty" aria-labelledby="lwz-difficulty-label"
                                        value={String(form.difficulty)}
                                        onChange={value => setForm('difficulty', Number(value) as Difficulty)}
                                        options={([1, 2, 3] as Difficulty[]).map(level => ({ value: String(level), label: TEXT.difficulties[level] }))} />
                                </Field>
                                <Field id="lwz-maxPoints" label={TEXT.maxPoints} required error={shownErrors.maxPoints}>
                                    <input className="lwz-input" {...fieldProps('maxPoints')} inputMode="numeric" value={form.maxPoints}
                                        placeholder="100" onChange={event => setForm('maxPoints', event.target.value.replace(/[^\d]/g, ''))} />
                                </Field>
                            </div>
                        </>}

                        {step === 'content' && <>
                            <Field id="lwz-description" label={TEXT.description} required error={shownErrors.description}>
                                <textarea className="lwz-input lwz-textarea" {...fieldProps('description')} rows={6} value={form.description}
                                    placeholder={TEXT.descriptionPlaceholder} onChange={event => setForm('description', event.target.value)} />
                            </Field>
                            <div className="lwz-field lwz-manual">
                                <span className="lwz-label" id="lwz-manual-label">{TEXT.manual}</span>
                                {manualAfterSave && (
                                    <div className="lwz-manual__file">
                                        <FileTypeIcon name={manualAfterSave.fileName} />
                                        <span className="lwz-manual__name" title={manualAfterSave.fileName}>{manualAfterSave.fileName}</span>
                                        <span className="lwz-manual__size">{formatFileSize(manualAfterSave.sizeBytes)}</span>
                                    </div>
                                )}
                                {manualChange.kind === 'replace' && <span className="lwz-hint" role="status">{TEXT.manualNew}</span>}
                                {manualChange.kind === 'remove' && initialManual && (
                                    <span className="lwz-hint" role="status">{TEXT.manualRemoved(initialManual.fileName)}</span>
                                )}
                                <div className="lwz-manual__actions">
                                    <input ref={manualInput} type="file" id="lwz-manual" className="lwz-sr-only" accept={MANUAL_ACCEPT}
                                        aria-labelledby="lwz-manual-label" aria-describedby={manualError ? 'lwz-manual-error' : 'lwz-manual-hint'}
                                        onChange={event => pickManual(event.target.files?.[0])} />
                                    <button type="button" className="lwz-btn" onClick={() => manualInput.current?.click()} disabled={saving}>
                                        {manualAfterSave ? TEXT.manualReplace : TEXT.manualChoose}
                                    </button>
                                    {manualAfterSave && (
                                        <button type="button" className="lwz-btn" disabled={saving} onClick={() => {
                                            setManualError('');
                                            setManualChange(initialManual ? { kind: 'remove' } : KEEP_MANUAL);
                                        }}>{TEXT.manualRemove}</button>
                                    )}
                                    {manualChange.kind !== 'keep' && initialManual && (
                                        <button type="button" className="lwz-btn" disabled={saving}
                                            onClick={() => { setManualError(''); setManualChange(KEEP_MANUAL); }}>{TEXT.manualUndo}</button>
                                    )}
                                </div>
                                {manualError
                                    ? <span className="lwz-error" id="lwz-manual-error" role="alert">{manualError}</span>
                                    : <span className="lwz-hint" id="lwz-manual-hint">{TEXT.manualHint}</span>}
                            </div>
                            <Field id="lwz-narrative" label={TEXT.narrative}>
                                <textarea className="lwz-input lwz-textarea" id="lwz-narrative" rows={3} value={form.narrative}
                                    placeholder={TEXT.narrativePlaceholder} onChange={event => setForm('narrative', event.target.value)} />
                            </Field>
                            <Field id="lwz-goal" label={TEXT.goal}>
                                <input className="lwz-input" id="lwz-goal" value={form.goal} placeholder={TEXT.goalPlaceholder}
                                    onChange={event => setForm('goal', event.target.value)} />
                            </Field>
                            <div className="lwz-row lwz-row--2">
                                <Field id="lwz-environmentUrl" label={TEXT.environmentUrl} error={shownErrors.environmentUrl}>
                                    <input className="lwz-input" {...fieldProps('environmentUrl')} inputMode="url" value={form.environmentUrl}
                                        placeholder="https://lab.local:8080/" onChange={event => setForm('environmentUrl', event.target.value)} />
                                </Field>
                                <Field id="lwz-credentials" label={TEXT.credentials}>
                                    <input className="lwz-input" id="lwz-credentials" value={form.credentials} placeholder={TEXT.credentialsPlaceholder}
                                        autoComplete="off" onChange={event => setForm('credentials', event.target.value)} />
                                </Field>
                            </div>

                            <fieldset className="lwz-hints">
                                <legend className="lwz-subtitle">{TEXT.hints}</legend>
                                <p className="lwz-hint">{TEXT.hintsNote}</p>
                                {hints.length === 0 && <p className="lwz-muted">{TEXT.noHints}</p>}
                                <ol className="lwz-hint-list">
                                    {hints.map((hint, i) => {
                                        const textKey = `hint-${hint.key}-text`;
                                        const penaltyKey = `hint-${hint.key}-penalty`;
                                        return <li key={hint.key} className="lwz-hint-item">
                                            <div className="lwz-hint-item__head">
                                                <span className="lwz-hint-item__title">{TEXT.hintTitle(i + 1)}</span>
                                                <div className="lwz-hint-item__tools">
                                                    <button type="button" className="lwz-icon-btn" aria-label={TEXT.upHint(i + 1)} disabled={i === 0}
                                                        onClick={() => moveHint(i, i - 1)}>↑</button>
                                                    <button type="button" className="lwz-icon-btn" aria-label={TEXT.downHint(i + 1)} disabled={i === hints.length - 1}
                                                        onClick={() => moveHint(i, i + 1)}>↓</button>
                                                    <button type="button" className="lwz-icon-btn lwz-icon-btn--danger" aria-label={TEXT.removeHint(i + 1)}
                                                        onClick={() => update(previous => ({ ...previous, hints: previous.hints.filter(item => item.key !== hint.key) }))}>×</button>
                                                </div>
                                            </div>
                                            <div className="lwz-row lwz-row--hint">
                                                <Field id={`lwz-hint-${hint.key}-title`} label={TEXT.hintName}>
                                                    <input className="lwz-input" id={`lwz-hint-${hint.key}-title`} value={hint.title}
                                                        onChange={event => setHint(hint.key, { title: event.target.value })} />
                                                </Field>
                                                <Field id={`lwz-${penaltyKey}`} label={TEXT.hintPenalty} error={shownErrors[penaltyKey]}>
                                                    <input className="lwz-input" {...fieldProps(penaltyKey)} inputMode="numeric" value={hint.penalty}
                                                        onChange={event => setHint(hint.key, { penalty: event.target.value.replace(/[^\d]/g, '') })} />
                                                </Field>
                                            </div>
                                            <Field id={`lwz-${textKey}`} label={TEXT.hintText} required error={shownErrors[textKey]}>
                                                <textarea className="lwz-input lwz-textarea" {...fieldProps(textKey)} rows={2} value={hint.text}
                                                    onChange={event => setHint(hint.key, { text: event.target.value })} />
                                            </Field>
                                        </li>;
                                    })}
                                </ol>
                                <button type="button" className="lwz-btn" disabled={hints.length >= 20}
                                    onClick={() => update(previous => ({ ...previous, hints: [...previous.hints, newHint()] }))}>{TEXT.addHint}</button>
                            </fieldset>
                        </>}

                        {step === 'flag' && (
                            <LaboratoryFlagSettings value={flag} onChange={value => update(previous => ({ ...previous, flag: value }))}
                                hasExpectedFlag={hasExpectedFlag} savedPersonalLabId={savedPersonalLabId} showErrors={errorCount > 0}
                                                                // Заголовок шага «Флаг» уже есть — подпись раздела остаётся только для чтения с экрана (UI-10)
                                classNames={{ section: 'lwz-flag', title: 'lwz-sr-only', label: 'lwz-label', input: 'lwz-input' }} />
                        )}

                        {step === 'groups' && <>
                            <p className="lwz-hint">{TEXT.groupsNote}</p>
                            <div className="lwz-field">
                                <LaboratoryGroups groupIds={form.groupIds} restricted={form.restrictToGroups} disabled={saving}
                                    labelClassName="lwz-label" invalid={Boolean(shownErrors.groups)}
                                    describedBy={shownErrors.groups ? 'lwz-groups-error' : undefined}
                                    onChange={(groupIds, restrictToGroups) => {
                                        update(previous => ({ ...previous, form: { ...previous.form, groupIds, restrictToGroups } }));
                                        clearError('groups');
                                    }} />
                                {shownErrors.groups && <p className="lwz-error" id="lwz-groups-error" role="alert">{shownErrors.groups}</p>}
                            </div>
                            <Field id="lwz-deadline" label={TEXT.deadline} error={shownErrors.deadline} hint={TEXT.deadlineHint}>
                                <DateTimeField className="lwz-date" inputClassName="lwz-input" clearable defaultTime="23:59"
                                    {...fieldProps('deadline', TEXT.deadlineHint)}
                                    value={form.deadline} onChange={value => setForm('deadline', value)} />
                            </Field>
                            <fieldset className="lwz-publish">
                                <legend className="lwz-subtitle">{TEXT.publication}</legend>
                                <label className="lwz-check">
                                    <input type="checkbox" checked={form.isPublished} aria-describedby="lwz-publish-hint"
                                        onChange={event => setForm('isPublished', event.target.checked)} />
                                    <span>{TEXT.publish}</span>
                                </label>
                                <span className="lwz-hint" id="lwz-publish-hint">{TEXT.publishHint}</span>
                            </fieldset>
                        </>}

                        {step === 'preview' && (
                            <ul className="lwz-summary">
                                <li>{TEXT.summaryRows.points(Number(form.maxPoints) || 0)}</li>
                                <li>{TEXT.summaryRows.hints(hints.length, paidHints)}</li>
                                <li>{TEXT.summaryManual(manualAfterSave?.fileName ?? null)}</li>
                                <li>{TEXT.summaryRows.flag(flag.hasFlag, flag.flagMode === FLAG_MODE.personal)}</li>
                                <li>{TEXT.summaryRows.groups(form.restrictToGroups, form.groupIds.length)}</li>
                                <li>{TEXT.summaryRows.published(form.isPublished)}</li>
                            </ul>
                        )}
                    </section>

                    {step === 'preview' && (
                        <section className="lwz-preview" aria-labelledby="lwz-preview-title">
                            <h2 className="lwz-card__title" id="lwz-preview-title">{TEXT.previewTitle}</h2>
                            <p className="lwz-hint">{TEXT.previewNote}</p>
                            {/* Та же карточка, что у студента; inert — ни фокуса, ни кликов внутри предпросмотра */}
                            <div className="lwz-preview__frame" inert>
                                <StudentLabDesktop lab={studentLab} hints={studentHints} flagLock={null} openingHintId={null} hintError={null}
                                    onRequestHint={() => { }} onFlagAccepted={() => { }} />
                            </div>
                        </section>
                    )}

                    <ErrorBanner error={saveError} />

                    <div className="lwz-footer">
                        <span className="lwz-saved" aria-live="polite">{savedAt ? TEXT.draftSaved(TIME.format(new Date(savedAt))) : ''}</span>
                        <div className="lwz-footer__actions">
                            {index === 0
                                ? <button type="button" className="lwz-btn" onClick={onCancel} disabled={saving}>{TEXT.cancel}</button>
                                : <button type="button" className="lwz-btn" onClick={() => goTo(STEPS[index - 1])} disabled={saving}>{TEXT.back}</button>}
                            {step === 'preview'
                                ? <button type="submit" className="lwz-btn lwz-btn--primary" disabled={saving}>
                                    {saving ? TEXT.saving : mode === 'create' ? TEXT.create : TEXT.save}
                                </button>
                                : <button type="submit" className="lwz-btn lwz-btn--primary">{TEXT.next(STEP_TITLES[STEPS[index + 1]])}</button>}
                        </div>
                    </div>
                </form>

                {step !== 'preview' && (
                    <aside className="lwz-aside" aria-label={TEXT.previewTitle}>
                        <p className="lwz-aside__title">{TEXT.previewTitle}</p>
                        <div className="hero-panel lwz-mini">
                            {form.block.trim() && <p className="hero-panel__kicker">{form.block.trim()}</p>}
                            <p className="hero-panel__title lwz-mini__title">{studentLab.title}</p>
                            <ul className="lwz-mini__chips">
                                {miniDeadline && <li>{miniDeadline.label}</li>}
                                {studentLab.maxPoints > 0 && <li>{TEXT.summaryRows.points(studentLab.maxPoints)}</li>}
                            </ul>
                            <span className="hero-panel__primary lwz-mini__action" aria-hidden="true">{TEXT.miniAction}</span>
                        </div>
                        {form.description.trim() && <>
                            <p className="lwz-aside__label">{TEXT.miniTask}</p>
                            <p className="lwz-aside__text">{form.description.trim()}</p>
                        </>}
                        <p className="lwz-aside__meta">
                            <span>{TEXT.miniHints(hints.length, paidHints)}</span>
                            <span>{TEXT.miniFlag(flag.hasFlag ? flag.flagMode === FLAG_MODE.personal : null)}</span>
                            <span>{TEXT.miniManual(Boolean(manualAfterSave))}</span>
                        </p>
                    </aside>
                )}
            </div>
        </div>
    );
}
