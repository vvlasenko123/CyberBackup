import type { CSSProperties, ReactNode } from 'react';
import './Skeleton.css';

export function Skeleton({ width = '100%', height = 16, className = '', text = false }: {
    width?: CSSProperties['width'];
    height?: CSSProperties['height'];
    className?: string;
    /** Строка текста внутри настоящего текстового блока: высоту строки задаёт его шрифт, а не заглушка. */
    text?: boolean;
}) {
    return <span aria-hidden="true" className={`skeleton${text ? ' skeleton--text' : ''} ${className}`}
        style={text ? { width } : { width, height }} />;
}

export function SkeletonRegion({ children, className = '', label = 'Загрузка...' }: {
    children: ReactNode;
    className?: string;
    label?: string;
}) {
    return (
        <div className={`skeleton-region ${className}`} role="status" aria-label={label} aria-busy="true">
            <span className="skeleton-sr-only">{label}</span>
            <div aria-hidden="true">{children}</div>
        </div>
    );
}

export function SkeletonLines({ count = 3 }: { count?: number }) {
    return <div className="skeleton-stack">{Array.from({ length: count }, (_, i) => (
        <Skeleton key={i} width={i === count - 1 ? '65%' : '100%'} />
    ))}</div>;
}

export function ListSkeleton({ rows = 5, variant = 'card', className = '', itemClassName = '', listClassName = '' }: {
    rows?: number;
    variant?: 'card' | 'row' | 'post';
    className?: string;
    itemClassName?: string;
    listClassName?: string;
}) {
    return <SkeletonRegion className={className}>
        <div className={listClassName || `skeleton-list skeleton-list--${variant}`}>
            {Array.from({ length: rows }, (_, i) => (
                <div key={i} className={`skeleton-list-item ${itemClassName || `skeleton-list-item--${variant}`}`}>
                    <div className={variant === 'row' ? 'skeleton-row-content' : 'skeleton-stack'}>
                    {variant === 'row' ? <>
                        <Skeleton width={24} height={24} />
                        <Skeleton width={`${60 - i % 3 * 8}%`} height={14} />
                        <Skeleton width={32} height={14} />
                    </> : <>
                        <Skeleton width={`${65 - i % 3 * 8}%`} height={20} />
                        {variant === 'post' && <SkeletonLines count={2} />}
                        <Skeleton width="35%" height={14} />
                    </>}
                    </div>
                </div>
            ))}
        </div>
    </SkeletonRegion>;
}

export function TableSkeleton({ rows = 6, columns = 4, tableClassName = '', cardClassName = '' }: {
    rows?: number;
    columns?: number;
    tableClassName?: string;
    cardClassName?: string;
}) {
    const cells = (header: boolean) => Array.from({ length: columns }, (_, col) => {
        const Cell = header ? 'th' : 'td';
        return <Cell key={col}><Skeleton height={header ? 12 : 16} width={col === 0 ? '75%' : '60%'} /></Cell>;
    });
    return <SkeletonRegion>
        <div className={cardClassName || 'skeleton-panel'}>
            <table className={tableClassName || 'skeleton-table'}>
                <thead><tr>{cells(true)}</tr></thead>
                <tbody>{Array.from({ length: rows }, (_, row) => <tr key={row}>{cells(false)}</tr>)}</tbody>
            </table>
        </div>
    </SkeletonRegion>;
}

/** Три плитки KPI в разметке итоговых (своя сетка страницы, в том числе мобильная). */
export function StatsSkeleton({ prefix }: { prefix: 'prog' | 'stmt' }) {
    return <SkeletonRegion label="Загрузка показателей">
        <div className={`${prefix}-stats`}>
            {Array.from({ length: 3 }, (_, i) => <div className={`${prefix}-stat-card`} key={i}>
                <div className={`${prefix}-stat-card__label`}><Skeleton text width="60%" /></div>
                <div className={`${prefix}-stat-card__value`}><Skeleton text width={72} /></div>
            </div>)}
        </div>
    </SkeletonRegion>;
}

export function DetailSkeleton({ className = '', layoutClassName = '', sidebarClassName = '', panelClassName = 'skeleton-panel', sidebarPanelClassName = 'skeleton-panel', form = false }: {
    className?: string;
    layoutClassName?: string;
    sidebarClassName?: string;
    panelClassName?: string;
    sidebarPanelClassName?: string;
    form?: boolean;
}) {
    return <div className={className}>
        <SkeletonRegion><Skeleton width="35%" height={20} /></SkeletonRegion>
        <div className={layoutClassName}>
            <SkeletonRegion className="skeleton-detail-main">
                <div className={panelClassName}><div className="skeleton-stack">
                    <Skeleton width="55%" height={28} />
                    {form ? Array.from({ length: 3 }, (_, i) => <div className="skeleton-stack" key={i}>
                        <Skeleton width={120} height={14} /><Skeleton height={42} />
                    </div>) : <SkeletonLines count={5} />}
                    <Skeleton height={form ? 160 : 100} />
                </div></div>
            </SkeletonRegion>
            {sidebarClassName && <div className={sidebarClassName}>
                <SkeletonRegion className={sidebarPanelClassName}><SkeletonLines count={6} /></SkeletonRegion>
            </div>}
        </div>
    </div>;
}

/**
 * Строки рейтинга в разметке настоящих строк (классы страницы): высота строки задаётся её шрифтом
 * и отступами, а не размерами заглушки, поэтому при ответе ничего не сдвигается.
 */
const LEADERBOARD_CLASSES = {
    dash: { row: 'dash-leader-row', rank: 'dash-leader-row__rank', name: 'dash-leader-row__name', points: 'dash-leader-row__pts' },
    prog: { row: 'prog-leader-item', rank: 'prog-leader-item__rank', name: 'prog-leader-item__name', points: 'prog-leader-item__points' },
};

export function LeaderboardSkeleton({ rows = 5, variant, label = 'Загрузка рейтинга' }: {
    rows?: number;
    /** Чья разметка строк: главная (dash) или страница прогресса (prog). */
    variant: keyof typeof LEADERBOARD_CLASSES;
    label?: string;
}) {
    const classes = LEADERBOARD_CLASSES[variant];
    return <SkeletonRegion label={label}>
        {Array.from({ length: rows }, (_, i) => <div className={classes.row} key={i}>
            <span className={classes.rank}><Skeleton text width={18} /></span>
            <span className={classes.name}><Skeleton text width={`${72 - i % 3 * 14}%`} /></span>
            <span className={classes.points}><Skeleton text width={24} /></span>
        </div>)}
    </SkeletonRegion>;
}

const PROGRESS_TEXT = {
    labsTitle: 'Прогресс по лабораторным работам',
    leaderboardTitle: 'Рейтинг группы',
    overallLoading: 'Загрузка общего прогресса',
    labsLoading: 'Загрузка прогресса по работам',
} as const;

/** Карточка «Общий прогресс» в разметке итоговой: заголовок с процентом, полоса, подпись. */
export function ProgressOverallSkeleton() {
    return <SkeletonRegion className="prog-overall-card" label={PROGRESS_TEXT.overallLoading}>
        <div className="prog-overall-card__header">
            <span className="prog-overall-card__title"><Skeleton text width={120} /></span>
            <span className="prog-overall-card__percent"><Skeleton text width={36} /></span>
        </div>
        <div className="prog-bar-track"><Skeleton height={10} className="skeleton-fill" /></div>
        <div className="prog-overall-card__subtitle"><Skeleton text width="40%" /></div>
    </SkeletonRegion>;
}

/** Строки «Прогресс по лабораторным работам»: название, баллы, полоса. */
export function ProgressLabsSkeleton({ rows = 5 }: { rows?: number }) {
    return <SkeletonRegion label={PROGRESS_TEXT.labsLoading}>
        {Array.from({ length: rows }, (_, i) => <div className="prog-lab-item" key={i}>
            <div className="prog-lab-item__header">
                <span className="prog-lab-item__name"><Skeleton text width={`${64 - i % 3 * 12}%`} /></span>
                <span className="prog-lab-item__points"><Skeleton text width={40} /></span>
            </div>
            <div className="prog-lab-bar-track"><Skeleton height={6} className="skeleton-fill" /></div>
        </div>)}
    </SkeletonRegion>;
}

/** Экран «Мой прогресс» целиком: заглушка ленивого чанка и первая загрузка страницы. */
export function ProgressSkeleton() {
    return <>
        <StatsSkeleton prefix="prog" />
        <ProgressOverallSkeleton />
        <div className="prog-columns">
            <div className="prog-labs-card">
                <h3 className="prog-labs-card__title">{PROGRESS_TEXT.labsTitle}</h3>
                <ProgressLabsSkeleton />
            </div>
            <div className="prog-leaderboard-card">
                <h3 className="prog-leaderboard-card__title">{PROGRESS_TEXT.leaderboardTitle}</h3>
                <LeaderboardSkeleton variant="prog" />
            </div>
        </div>
    </>;
}
