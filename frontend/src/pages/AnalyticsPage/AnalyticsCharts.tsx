import { useId, useState, type ReactNode } from 'react';
import type { ScoreBucket, WeeklyActivity } from '../../features/analytics/analyticsApi';
import { formatNumber, formatWeek, rangeLabel, valueScale } from '../../features/analytics/analyticsMath';
import { ANALYTICS_TEXT as T } from './analyticsText';

type View = 'chart' | 'table';

/**
 * Карточка графика с переключателем «График / Таблица». График — декоративный SVG (aria-hidden);
 * его данные всегда доступны скринридеру таблицей (скрытой визуально, пока выбран график).
 */
export function ChartCard({ title, hint, summary, chart, table, empty }: {
    title: string;
    hint: string;
    summary: string;
    chart: ReactNode;
    table: (className: string) => ReactNode;
    empty?: ReactNode;
}) {
    const [view, setView] = useState<View>('chart');
    const id = useId();
    return (
        <section className="anl-card" aria-labelledby={`${id}-title`}>
            <div className="anl-card__head">
                <div className="anl-card__titles">
                    <h2 id={`${id}-title`} className="anl-card__title">{title}</h2>
                    <p className="anl-card__hint">{hint}</p>
                </div>
                {!empty && (
                    <div className="anl-switch" role="group" aria-label={T.viewSwitch(title)}>
                        {(['chart', 'table'] as const).map(option => (
                            <button key={option} type="button" className="anl-switch__btn" aria-pressed={view === option}
                                onClick={() => setView(option)}>
                                {option === 'chart' ? T.chart : T.table}
                            </button>
                        ))}
                    </div>
                )}
            </div>
            {empty ?? (view === 'chart'
                ? <figure className="anl-figure" aria-label={summary}>
                    {chart}
                    {/* Обёртка, а не класс на таблице: таблица растягивается по содержимому и давала прокрутку страницы */}
                    <div className="anl-sr-only">{table('anl-table-sr')}</div>
                </figure>
                : <div className="anl-table-scroll">{table('anl-table')}</div>)}
        </section>
    );
}

const H_WIDTH = 480;
const H_HEIGHT = 240;
const PAD = { top: 24, right: 12, bottom: 40, left: 36 };

/** Гистограмма распределения суммарных баллов (столбец на корзину). */
export function ScoreHistogram({ buckets }: { buckets: ScoreBucket[] }) {
    const { max, ticks } = valueScale(Math.max(0, ...buckets.map(b => b.studentCount)));
    const plotW = H_WIDTH - PAD.left - PAD.right;
    const plotH = H_HEIGHT - PAD.top - PAD.bottom;
    const slot = plotW / Math.max(1, buckets.length);
    const barW = Math.min(64, slot * 0.7);
    const y = (value: number) => PAD.top + plotH - (value / max) * plotH;
    return (
        <svg className="anl-svg" viewBox={`0 0 ${H_WIDTH} ${H_HEIGHT}`} aria-hidden="true" focusable="false">
            {ticks.map(t => (
                <g key={t}>
                    <line className="anl-grid" x1={PAD.left} x2={H_WIDTH - PAD.right} y1={y(t)} y2={y(t)} />
                    <text className="anl-axis" x={PAD.left - 8} y={y(t) + 4} textAnchor="end">{t}</text>
                </g>
            ))}
            {buckets.map((b, i) => {
                const x = PAD.left + slot * i + (slot - barW) / 2;
                const top = y(b.studentCount);
                return (
                    <g key={`${b.from}-${b.to}`}>
                        <rect className="anl-bar anl-bar--score" x={x} y={top} width={barW}
                            height={Math.max(0, PAD.top + plotH - top)} rx={4}>
                            <title>{`${rangeLabel(b)}: ${b.studentCount}`}</title>
                        </rect>
                        {b.studentCount > 0 && (
                            <text className="anl-value" x={x + barW / 2} y={top - 6} textAnchor="middle">{b.studentCount}</text>
                        )}
                        <text className="anl-axis" x={x + barW / 2} y={H_HEIGHT - PAD.bottom + 18} textAnchor="middle">
                            {rangeLabel(b)}
                        </text>
                    </g>
                );
            })}
            <text className="anl-axis anl-axis--caption" x={H_WIDTH - PAD.right} y={H_HEIGHT - 4} textAnchor="end">
                {T.pointsRange}
            </text>
        </svg>
    );
}

export function HistogramTable({ buckets, className }: { buckets: ScoreBucket[]; className: string }) {
    return (
        <table className={className}>
            <caption className="anl-sr-only">{T.distributionTitle}</caption>
            <thead><tr><th scope="col">{T.pointsRange}</th><th scope="col">{T.students}</th></tr></thead>
            <tbody>
                {buckets.map(b => (
                    <tr key={`${b.from}-${b.to}`}><th scope="row">{rangeLabel(b)}</th><td>{b.studentCount}</td></tr>
                ))}
            </tbody>
        </table>
    );
}

const WEEKLY_SERIES = [
    { key: 'submitted', label: T.submitted, className: 'anl-bar--submitted' },
    { key: 'accepted', label: T.accepted, className: 'anl-bar--accepted' },
    { key: 'revisionRequested', label: T.revision, className: 'anl-bar--revision' },
] as const;

const W_HEIGHT = 260;
/** Справа шире, чем у гистограммы: подпись последней недели центрирована по столбцам и не должна обрезаться. */
const W_PAD = { ...PAD, right: 28 };
/** Ширина одной недели в единицах viewBox; на телефоне задаёт минимальную ширину графика (прокрутка внутри карточки). */
const WEEK_WIDTH = 48;

/** Сдача по неделям: три столбца на неделю и линия сданных флагов. */
export function WeeklyChart({ weeks }: { weeks: WeeklyActivity[] }) {
    const width = Math.max(480, W_PAD.left + W_PAD.right + weeks.length * WEEK_WIDTH);
    const { max, ticks } = valueScale(
        Math.max(0, ...weeks.flatMap(w => [w.submitted, w.accepted, w.revisionRequested, w.flagsSolved])));
    const plotW = width - W_PAD.left - W_PAD.right;
    const plotH = W_HEIGHT - W_PAD.top - W_PAD.bottom;
    const slot = plotW / Math.max(1, weeks.length);
    const barW = Math.min(12, (slot * 0.75) / WEEKLY_SERIES.length);
    const y = (value: number) => W_PAD.top + plotH - (value / max) * plotH;
    const center = (i: number) => W_PAD.left + slot * i + slot / 2;
    // Подпись недели («14 сент.») занимает около 44 единиц: реже подписываем, только если не помещается
    const labelEvery = Math.max(1, Math.ceil(46 / slot));
    const flagPoints = weeks.map((w, i) => `${center(i)},${y(w.flagsSolved)}`).join(' ');
    return (
        <div className="anl-chart-scroll" role="region" tabIndex={0} aria-label={T.scrollHint}>
            <svg className="anl-svg" viewBox={`0 0 ${width} ${W_HEIGHT}`} style={{ minWidth: width }}
                aria-hidden="true" focusable="false">
                {ticks.map(t => (
                    <g key={t}>
                        <line className="anl-grid" x1={W_PAD.left} x2={width - W_PAD.right} y1={y(t)} y2={y(t)} />
                        <text className="anl-axis" x={W_PAD.left - 8} y={y(t) + 4} textAnchor="end">{t}</text>
                    </g>
                ))}
                {weeks.map((w, i) => {
                    const left = center(i) - (barW * WEEKLY_SERIES.length) / 2;
                    return (
                        <g key={w.weekStart}>
                            {WEEKLY_SERIES.map((s, k) => {
                                const value = w[s.key];
                                const top = y(value);
                                return (
                                    <rect key={s.key} className={`anl-bar ${s.className}`} x={left + k * barW} y={top}
                                        width={Math.max(1, barW - 2)} height={Math.max(0, W_PAD.top + plotH - top)} rx={2}>
                                        <title>{`${formatWeek(w.weekStart)} — ${s.label}: ${value}`}</title>
                                    </rect>
                                );
                            })}
                            {i % labelEvery === 0 && (
                                <text className="anl-axis" x={center(i)} y={W_HEIGHT - W_PAD.bottom + 18} textAnchor="middle">
                                    {formatWeek(w.weekStart)}
                                </text>
                            )}
                        </g>
                    );
                })}
                {weeks.length > 1 && <polyline className="anl-line" points={flagPoints} />}
                {weeks.map((w, i) => (
                    <circle key={w.weekStart} className="anl-dot" cx={center(i)} cy={y(w.flagsSolved)} r={3.5}>
                        <title>{`${formatWeek(w.weekStart)} — ${T.flags}: ${w.flagsSolved}`}</title>
                    </circle>
                ))}
            </svg>
        </div>
    );
}

export function WeeklyLegend() {
    return (
        <ul className="anl-legend" aria-hidden="true">
            {WEEKLY_SERIES.map(s => (
                <li key={s.key}><span className={`anl-legend__swatch ${s.className}`} />{s.label}</li>
            ))}
            <li><span className="anl-legend__swatch anl-legend__swatch--line" />{T.flags}</li>
        </ul>
    );
}

export function WeeklyTable({ weeks, className }: { weeks: WeeklyActivity[]; className: string }) {
    return (
        <table className={className}>
            <caption className="anl-sr-only">{T.weeklyTitle}</caption>
            <thead>
                <tr>
                    <th scope="col">{T.week}</th>
                    {WEEKLY_SERIES.map(s => <th scope="col" key={s.key}>{s.label}</th>)}
                    <th scope="col">{T.flags}</th>
                </tr>
            </thead>
            <tbody>
                {weeks.map(w => (
                    <tr key={w.weekStart}>
                        <th scope="row">{formatWeek(w.weekStart)}</th>
                        {WEEKLY_SERIES.map(s => <td key={s.key}>{formatNumber(w[s.key])}</td>)}
                        <td>{formatNumber(w.flagsSolved)}</td>
                    </tr>
                ))}
            </tbody>
        </table>
    );
}
