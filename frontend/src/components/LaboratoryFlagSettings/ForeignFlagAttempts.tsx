import { useCallback, useEffect, useRef, useState } from 'react';
import { SkeletonLines } from '../Skeleton/Skeleton';
import { apiErrorMessage, fetchForeignFlagAttempts, isAbort, type ForeignFlagAttempt } from './flagSettings';
import { FOREIGN_TEXT, formatAttemptDate } from './foreignText';


export function ForeignFlagAttemptList({ items }: { items: ForeignFlagAttempt[] }) {
    return (
        <ul className="lab-flag-foreign-list">
            {items.map(item => (
                <li key={item.attemptId} className="lab-flag-foreign-item">
                    <span>
                        <strong>{item.studentFullName}</strong>
                        {item.studentGroupName && <span className="lab-flag-foreign-group"> · {item.studentGroupName}</span>}
                        {' '}{FOREIGN_TEXT.submitted}{' '}
                        <strong>{item.ownerFullName ?? FOREIGN_TEXT.unknownOwner}</strong>
                    </span>
                    <time dateTime={item.attemptedAtUtc} className="lab-flag-foreign-date">
                        {formatAttemptDate(item.attemptedAtUtc)}
                    </time>
                </li>
            ))}
        </ul>
    );
}

export default function ForeignFlagAttempts({ labId }: { labId: string }) {
    const [items, setItems] = useState<ForeignFlagAttempt[]>([]);
    const [total, setTotal] = useState(0);
    const [page, setPage] = useState(1);
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<string | null>(null);
    const controller = useRef<AbortController | null>(null);

    const request = useCallback((nextPage: number) => {
        controller.current?.abort();
        const current = new AbortController();
        controller.current = current;
        fetchForeignFlagAttempts(labId, nextPage, current.signal)
            .then(result => {
                setItems(previous => nextPage === 1 ? result.items : [...previous, ...result.items]);
                setTotal(result.totalCount);
                setPage(nextPage);
                setError(null);
            })
            .catch(failure => { if (!isAbort(failure)) setError(apiErrorMessage(failure, FOREIGN_TEXT.error)); })
            .finally(() => { if (!current.signal.aborted) setLoading(false); });
    }, [labId]);

    useEffect(() => {
        request(1);
        return () => controller.current?.abort();
    }, [request]);

    const load = (nextPage: number) => {
        setLoading(true);
        setError(null);
        request(nextPage);
    };

    const firstLoad = loading && items.length === 0;

    return (
        <div className="lab-flag-foreign" role="group" aria-label={FOREIGN_TEXT.title}>
            <p className="lab-flag-secret-title">
                {FOREIGN_TEXT.title}{total > 0 && <span className="lab-flag-badge">{total}</span>}
            </p>
            <p className="lab-flag-hint">{FOREIGN_TEXT.hint}</p>

            {firstLoad && (
                <div role="status" aria-label={FOREIGN_TEXT.loading}><SkeletonLines count={2} /></div>
            )}
            {!firstLoad && !error && items.length === 0 && <p className="lab-flag-note">{FOREIGN_TEXT.empty}</p>}
            {items.length > 0 && <ForeignFlagAttemptList items={items} />}
            {error && (
                <div role="alert" className="lab-flag-error-box">
                    <span>{error}</span>
                    <button type="button" className="lab-flag-btn" onClick={() => load(items.length === 0 ? 1 : page + 1)}>
                        {FOREIGN_TEXT.retry}
                    </button>
                </div>
            )}
            {!error && items.length > 0 && items.length < total && (
                <button type="button" className="lab-flag-btn lab-flag-btn--ghost" disabled={loading}
                    onClick={() => load(page + 1)}>
                    {loading ? FOREIGN_TEXT.loadingMore : FOREIGN_TEXT.more}
                </button>
            )}
        </div>
    );
}
