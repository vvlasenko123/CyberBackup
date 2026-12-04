import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import { STATEMENT_TEXT, STUDENT_SKELETON_ROWS, TEACHER_SKELETON_ROWS } from './statementText';
import '../../components/HeroPanel/HeroPanel.css';
import './StatementPage.css';

// Скелетоны ведомости собраны из разметки итоговых блоков (те же классы и колонки), поэтому высота шапки,
// строк и карточек на телефоне совпадает с ответом. Один и тот же компонент показывает и заглушка
// ленивого чанка, и страница при загрузке данных.

const text = (width: number | string) => <Skeleton text width={width} />;

/** Ведомость студента: шапка «Допуск к зачёту» с шагами и плитками, затем таблица работ. */
export function StudentGradebookSkeleton() {
    return <div className="stmt-page">
        <SkeletonRegion label={STATEMENT_TEXT.studentLoading}>
            <div className="hero-panel stmt-hero">
                <div className="stmt-hero__main">
                    <p className="hero-panel__kicker">{text(120)}</p>
                    <h2 className="hero-panel__title">{text(220)}</h2>
                    <p className="hero-panel__sub">{text('80%')}</p>
                    <ul className="stmt-steps">
                        {Array.from({ length: 3 }, (_, i) => (
                            <li key={i} className="stmt-step"><span className="stmt-step__icon" /><span className="stmt-step__text">{text(220 - i * 30)}</span></li>
                        ))}
                    </ul>
                </div>
                <div className="stmt-hero__stats">
                    {Array.from({ length: 2 }, (_, i) => (
                        <div key={i} className="hero-panel__glass stmt-hero__stat">
                            <span className="stmt-hero__value">{text(64)}</span>
                            <span className="stmt-hero__label">{text(110)}</span>
                        </div>
                    ))}
                </div>
            </div>
            <div className="stmt-table-card">
                <table className="stmt-table stmt-table--labs">
                    <thead><tr><th>{STATEMENT_TEXT.labColumn}</th><th>{STATEMENT_TEXT.statusColumn}</th><th className="stmt-num">{STATEMENT_TEXT.pointsColumn}</th></tr></thead>
                    <tbody>
                        {Array.from({ length: STUDENT_SKELETON_ROWS }, (_, i) => (
                            <tr key={i}>
                                <td className="stmt-table__name">{text(220 - i % 3 * 40)}</td>
                                <td><span className="stmt-chip stmt-chip--muted">{text(80)}</span></td>
                                <td className="stmt-num">{text(56)}</td>
                            </tr>
                        ))}
                    </tbody>
                </table>
            </div>
        </SkeletonRegion>
    </div>;
}

/** Матрица «студент × работа» на время загрузки: те же столбцы и высота строк. */
export function MatrixTableSkeleton({ rows = TEACHER_SKELETON_ROWS, columns = 5 }: { rows?: number; columns?: number }) {
    return <SkeletonRegion label={STATEMENT_TEXT.teacherLoading}>
        <div className="stmt-matrix-wrap">
            <table className="stmt-matrix">
                <thead>
                    <tr>
                        <th className="stmt-matrix__student">{STATEMENT_TEXT.studentColumn}</th>
                        <th className="stmt-num">{STATEMENT_TEXT.attendanceShort}</th>
                        {Array.from({ length: columns }, (_, i) => <th key={i} className="stmt-matrix__lab">{text(40)}</th>)}
                        <th className="stmt-num">{STATEMENT_TEXT.pointsColumn}</th>
                        <th>{STATEMENT_TEXT.admissionColumn}</th>
                    </tr>
                </thead>
                <tbody>
                    {Array.from({ length: rows }, (_, row) => (
                        <tr key={row}>
                            <th className="stmt-matrix__student">{text(140 - row % 3 * 18)}</th>
                            <td className="stmt-num">{text(32)}</td>
                            {Array.from({ length: columns }, (_, i) => <td key={i} className="stmt-matrix__cell"><Skeleton width={68} height={32} /></td>)}
                            <td className="stmt-num">{text(32)}</td>
                            <td><Skeleton width={104} height={28} /></td>
                        </tr>
                    ))}
                </tbody>
            </table>
        </div>
    </SkeletonRegion>;
}

/** Панель фильтров преподавателя до загрузки чанка: те же поля и кнопка, без действий. */
export function TeacherToolbarSkeleton() {
    return <div className="stmt-toolbar" aria-hidden="true">
        <div className="stmt-filters">
            <span className="stmt-group-tabs stmt-control--skeleton">{text(180)}</span>
            <span className="stmt-filter-input stmt-control--skeleton">{STATEMENT_TEXT.searchPlaceholder}</span>
        </div>
        <span className="stmt-export-btn stmt-control--skeleton">{STATEMENT_TEXT.exportLabel}</span>
    </div>;
}

/** Ведомость преподавателя целиком — заглушка ленивого чанка. */
export function TeacherGradebookSkeleton() {
    return <div className="stmt-page">
        <TeacherToolbarSkeleton />
        <MatrixTableSkeleton />
    </div>;
}
