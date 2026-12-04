import { useEffect, useId, useRef, useState, type FormEvent } from 'react';
import DateTimeField from '../../components/DateTimeField/DateTimeField';
import { Dialog } from '../../components/Dialog/Dialog';
import { ErrorBanner } from '../../components/ErrorBanner/ErrorBanner';
import LaboratoryGroups from '../../components/LaboratoryGroups/LaboratoryGroups';
import { API_ERROR_MESSAGES, parseApiError, type ApiErrorInfo } from '../../utils/apiError';
import {
    COPY_LIMITS, FLAG_SECRET, bulkCopyLaboratories, copyLaboratory, newIdempotencyKey,
    type BulkCopyItem, type BulkCopyResult, type CopySettings, type FlagSecretMode,
} from './labLifecycleApi';
import { COPY_TEXT, formatDeadline } from './labLifecycleText';
import './labLifecycle.css';

export type CopySource = {
    id: string;
    title: string;
    deadlineAtUtc: string | null;
    hasFlag: boolean;
    /** 1 — персональный флаг (CB-18). */
    flagMode?: number;
};

type DeadlineMode = 'shift' | 'date' | 'none';

type Props = {
    sources: CopySource[];
    onClose: () => void;
    /** Копии созданы: список стоит обновить. */
    onCopied: () => void;
    /** Открыть созданную копию (только для одной работы). */
    onOpenCopy?: (laboratoryId: string) => void;
};


const SHIFT_PRESETS = [{ label: COPY_TEXT.shiftHalfYear, days: 182 }, { label: COPY_TEXT.shiftYear, days: 364 }] as const;
const DEFAULT_SHIFT_DAYS = 364;

/** Поля формы, к которым сервер может привязать ошибку. */
type Field = 'shift' | 'date' | 'period' | 'name' | 'groups';
const FIELD_BY_CODE: Record<string, Field | 'deadline'> = {
    'laboratory_copy.deadline_past': 'deadline',
    'laboratory_copy.deadline_conflict': 'deadline',
    'laboratory_copy.shift_invalid': 'shift',
    'laboratory_copy.period_label_invalid': 'period',
    'laboratory.groups_forbidden': 'groups',
};


const itemMessage = (item: BulkCopyItem) => {
    const known = item.errorCode ? API_ERROR_MESSAGES[item.errorCode] : undefined;
    return typeof known === 'string' ? known : item.errorMessage ?? COPY_TEXT.fallback;
};

type Outcome = { kind: 'single'; id: string; title: string; isPublished: boolean; deadlineAtUtc: string | null } | { kind: 'bulk'; result: BulkCopyResult };

export default function CopyLabsDialog({ sources, onClose, onCopied, onOpenCopy }: Props) {
    const id = useId();
    const single = sources.length === 1;
    const anyDeadline = sources.some(source => source.deadlineAtUtc);
    const anyPersonal = sources.some(source => source.hasFlag && source.flagMode === 1);

    const [name, setName] = useState('');
    const [periodLabel, setPeriodLabel] = useState('');
    const [deadlineMode, setDeadlineMode] = useState<DeadlineMode>(anyDeadline ? 'shift' : 'none');
    const [shiftDays, setShiftDays] = useState(String(DEFAULT_SHIFT_DAYS));
    const [date, setDate] = useState('');
    const [groups, setGroups] = useState<{ ids: string[]; restricted: boolean }>({ ids: [], restricted: false });
    const [publish, setPublish] = useState(false);
    const [flagSecret, setFlagSecret] = useState<FlagSecretMode>(FLAG_SECRET.regenerate);
    const [errors, setErrors] = useState<Partial<Record<Field, string>>>({});
    const [failure, setFailure] = useState<ApiErrorInfo | null>(null);
    const [busy, setBusy] = useState(false);
    const [outcome, setOutcome] = useState<Outcome | null>(null);

    const keyRef = useRef<{ payload: string; key: string } | null>(null);
    const abortRef = useRef<AbortController | null>(null);
    useEffect(() => () => abortRef.current?.abort(), []);

    const validate = (): Partial<Record<Field, string>> => {
        const next: Partial<Record<Field, string>> = {};
        if (deadlineMode === 'shift') {
            const days = Number(shiftDays);
            if (!/^\d+$/.test(shiftDays.trim()) || days < 1 || days > COPY_LIMITS.maxShiftDays) next.shift = COPY_TEXT.errors.shift;
        }
        if (deadlineMode === 'date') {
            if (!date) next.date = COPY_TEXT.errors.dateRequired;
            else if (!(new Date(date).getTime() > Date.now())) next.date = COPY_TEXT.errors.datePast;
        }
        if (periodLabel.trim().length > COPY_LIMITS.maxPeriodLabel) next.period = COPY_TEXT.errors.period;
        if (single && name.trim().length > COPY_LIMITS.maxTitle) next.name = COPY_TEXT.errors.name;
        if (groups.restricted && groups.ids.length === 0) next.groups = COPY_TEXT.errors.groups;
        return next;
    };

    const settings = (): CopySettings => ({
        groupIds: groups.restricted ? groups.ids : [],
        deadlineAtUtc: deadlineMode === 'date' ? new Date(date).toISOString() : null,
        shiftDays: deadlineMode === 'shift' ? Number(shiftDays) : null,
        periodLabel: periodLabel.trim() || null,
        publish,
        flagSecret,
    });

    /** Тот же запрос после сбоя связи уходит с тем же ключом — сервер вернёт уже созданные копии. */
    const keyFor = (payload: unknown) => {
        const serialized = JSON.stringify(payload);
        if (keyRef.current?.payload !== serialized) keyRef.current = { payload: serialized, key: newIdempotencyKey() };
        return keyRef.current.key;
    };

    const submit = async (event?: FormEvent) => {
        event?.preventDefault();
        if (busy) return;
        const found = validate();
        setErrors(found);
        if (Object.keys(found).length > 0) return;

        setBusy(true);
        setFailure(null);
        abortRef.current?.abort();
        const controller = new AbortController();
        abortRef.current = controller;
        try {
            if (single) {
                const payload = { ...settings(), title: name.trim() || null };
                const result = await copyLaboratory(sources[0].id, payload, keyFor([sources[0].id, payload]), controller.signal);
                setOutcome({ kind: 'single', ...result });
            } else {
                const payload = { ...settings(), laboratoryIds: sources.map(source => source.id) };
                const result = await bulkCopyLaboratories(payload, keyFor(payload), controller.signal);
                setOutcome({ kind: 'bulk', result });
            }
            onCopied();
        } catch (error) {
            const info = parseApiError(error, { fallback: COPY_TEXT.fallback });
            if (info.isCancelled) return;
            const field = FIELD_BY_CODE[info.code];
            if (field) {
                const target: Field = field === 'deadline' ? (deadlineMode === 'date' ? 'date' : 'shift') : field;
                setErrors({ [target]: info.message });
            } else {
                setFailure(info);
            }
        } finally {
            if (!controller.signal.aborted) setBusy(false);
        }
    };

    if (outcome) {
        return <CopyOutcome outcome={outcome} onClose={onClose} onOpenCopy={onOpenCopy} />;
    }

    const fieldError = (field: Field) => errors[field]
        ? <p className="lc-field-error" id={`${id}-${field}-error`}>{errors[field]}</p> : null;
    const describedBy = (field: Field, hint?: string) => [errors[field] ? `${id}-${field}-error` : null, hint].filter(Boolean).join(' ') || undefined;

    return (
        <Dialog
            title={single ? COPY_TEXT.titleSingle : COPY_TEXT.titleBulk(sources.length)}
            description={COPY_TEXT.description}
            onClose={onClose}
            busy={busy}
            footer={<>
                <button type="button" className="lc-btn lc-btn--secondary" onClick={onClose} disabled={busy}>{COPY_TEXT.cancel}</button>
                <button type="submit" form={`${id}-form`} className="lc-btn lc-btn--primary" disabled={busy}>
                    {busy ? COPY_TEXT.submitting : COPY_TEXT.submit}
                </button>
            </>}
        >
            <form id={`${id}-form`} className="lc-form" onSubmit={submit} noValidate>
                {failure && <ErrorBanner error={failure} onRetry={failure.retryable ? () => void submit() : undefined} retrying={busy} />}

                {single && (
                    <div className="lc-field">
                        <label className="lc-label" htmlFor={`${id}-name`}>{COPY_TEXT.name}</label>
                        <input id={`${id}-name`} className="lc-input" value={name} maxLength={COPY_LIMITS.maxTitle + 1}
                            placeholder={COPY_TEXT.namePlaceholder(sources[0].title, periodLabel)} data-autofocus
                            aria-invalid={errors.name ? true : undefined} aria-describedby={describedBy('name')}
                            onChange={event => setName(event.target.value)} />
                        {fieldError('name')}
                    </div>
                )}

                <div className="lc-field">
                    <label className="lc-label" htmlFor={`${id}-period`}>{COPY_TEXT.period}</label>
                    <input id={`${id}-period`} className="lc-input" value={periodLabel} maxLength={COPY_LIMITS.maxPeriodLabel + 1}
                        aria-invalid={errors.period ? true : undefined} aria-describedby={describedBy('period', `${id}-period-hint`)}
                        data-autofocus={single ? undefined : true}
                        onChange={event => setPeriodLabel(event.target.value)} />
                    <p className="lc-hint" id={`${id}-period-hint`}>{COPY_TEXT.periodHint}</p>
                    {fieldError('period')}
                </div>

                <fieldset className="lc-fieldset">
                    <legend className="lc-label">{COPY_TEXT.deadline}</legend>
                    <div className="lc-segmented">
                        {([['shift', COPY_TEXT.deadlineShift], ['date', COPY_TEXT.deadlineDate], ['none', COPY_TEXT.deadlineNone]] as const).map(([mode, label]) => (
                            <label key={mode} className={`lc-segment${deadlineMode === mode ? ' lc-segment--active' : ''}`}>
                                <input type="radio" name={`${id}-deadline`} value={mode} checked={deadlineMode === mode}
                                    onChange={() => { setDeadlineMode(mode); setErrors(prev => ({ ...prev, shift: undefined, date: undefined })); }} />
                                {label}
                            </label>
                        ))}
                    </div>
                    {deadlineMode === 'shift' && (
                        <div className="lc-field">
                            <label className="lc-label lc-label--sub" htmlFor={`${id}-shift`}>{COPY_TEXT.shiftDays}</label>
                            <div className="lc-shift-row">
                                <input id={`${id}-shift`} className="lc-input lc-input--short" inputMode="numeric" value={shiftDays}
                                    aria-invalid={errors.shift ? true : undefined} aria-describedby={describedBy('shift', `${id}-shift-hint`)}
                                    onChange={event => setShiftDays(event.target.value)} />
                                {SHIFT_PRESETS.map(preset => (
                                    <button key={preset.days} type="button" className="lc-chip" aria-pressed={shiftDays === String(preset.days)}
                                        onClick={() => setShiftDays(String(preset.days))}>{preset.label}</button>
                                ))}
                            </div>
                            <p className="lc-hint" id={`${id}-shift-hint`}>{COPY_TEXT.shiftHint}</p>
                            {fieldError('shift')}
                        </div>
                    )}
                    {deadlineMode === 'date' && (
                        <div className="lc-field">
                            <label className="lc-label lc-label--sub" htmlFor={`${id}-date`}>{COPY_TEXT.date}</label>
                            <DateTimeField id={`${id}-date`} inputClassName="lc-input" value={date} defaultTime="23:59"
                                aria-invalid={errors.date ? true : undefined} aria-describedby={describedBy('date')}
                                onChange={setDate} />
                            {fieldError('date')}
                        </div>
                    )}
                </fieldset>

                <div className="lc-field">
                    <LaboratoryGroups groupIds={groups.ids} restricted={groups.restricted} disabled={busy}
                        labelClassName="lc-label" invalid={Boolean(errors.groups)} describedBy={errors.groups ? `${id}-groups-error` : undefined}
                        onChange={(ids, restricted) => { setGroups({ ids, restricted }); setErrors(prev => ({ ...prev, groups: undefined })); }} />
                    {fieldError('groups')}
                </div>

                {anyPersonal && (
                    <fieldset className="lc-fieldset">
                        <legend className="lc-label">{COPY_TEXT.secret}</legend>
                        {([[FLAG_SECRET.regenerate, COPY_TEXT.secretNew], [FLAG_SECRET.keep, COPY_TEXT.secretKeep]] as const).map(([mode, label]) => (
                            <label key={mode} className="lc-check">
                                <input type="radio" name={`${id}-secret`} checked={flagSecret === mode} onChange={() => setFlagSecret(mode)} />
                                {label}
                            </label>
                        ))}
                    </fieldset>
                )}

                <div className="lc-field">
                    <label className="lc-check">
                        <input type="checkbox" checked={publish} onChange={event => setPublish(event.target.checked)}
                            aria-describedby={`${id}-publish-hint`} />
                        {COPY_TEXT.publish}
                    </label>
                    <p className="lc-hint lc-hint--indent" id={`${id}-publish-hint`}>{COPY_TEXT.publishHint}</p>
                </div>
            </form>
        </Dialog>
    );
}

function CopyOutcome({ outcome, onClose, onOpenCopy }: { outcome: Outcome; onClose: () => void; onOpenCopy?: (id: string) => void }) {
    if (outcome.kind === 'single') {
        return (
            <Dialog title={COPY_TEXT.successSingle(outcome.title)} onClose={onClose} size="sm"
                footer={<>
                    <button type="button" className="lc-btn lc-btn--secondary" onClick={onClose} data-autofocus>{COPY_TEXT.done}</button>
                    {onOpenCopy && <button type="button" className="lc-btn lc-btn--primary" onClick={() => onOpenCopy(outcome.id)}>{COPY_TEXT.openCopy}</button>}
                </>}>
                <div className="lc-result" role="status">
                    <p>{outcome.isPublished ? COPY_TEXT.published : COPY_TEXT.draft}</p>
                    <p>{outcome.deadlineAtUtc ? COPY_TEXT.deadlineValue(formatDeadline(outcome.deadlineAtUtc)) : COPY_TEXT.noDeadline}</p>
                </div>
            </Dialog>
        );
    }

    const { result } = outcome;
    const failed = result.items.filter(item => !item.isCopied);
    return (
        <Dialog title={COPY_TEXT.bulkSummary(result.copied, result.failed)} onClose={onClose}
            footer={<button type="button" className="lc-btn lc-btn--primary" onClick={onClose} data-autofocus>{COPY_TEXT.done}</button>}>
            <div className="lc-result" role="status">
                {result.copied > 0 && <p>{result.isPublished ? COPY_TEXT.published : COPY_TEXT.draft}</p>}
                {failed.length > 0 && <>
                    <h3 className="lc-result-title">{COPY_TEXT.bulkFailedTitle}</h3>
                    <ul className="lc-result-list">
                        {failed.map(item => (
                            <li key={item.sourceLaboratoryId}>
                                <strong>{item.sourceTitle ?? COPY_TEXT.unknownSource}</strong> — {itemMessage(item)}
                            </li>
                        ))}
                    </ul>
                </>}
            </div>
        </Dialog>
    );
}
