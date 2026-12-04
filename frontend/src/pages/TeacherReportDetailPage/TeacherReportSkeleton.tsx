import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import './TeacherReportDetailPage.css';

/** Раскладка экрана проверки на время загрузки данных и чанка страницы: шапка, файл, история и форма проверки. */
export default function TeacherReportSkeleton() {
    return <SkeletonRegion label="Загружаем отчёт…"><div className="trp-page">
        <div className="trp-breadcrumb"><Skeleton width={260} height={18} /></div>
        <div className="trp-header">
            <div className="trp-header-info">
                <Skeleton width={320} height={28} />
                <Skeleton width={240} height={20} />
            </div>
            <div className="trp-header-side"><Skeleton width={180} height={44} /></div>
        </div>
        <div className="trp-layout">
            <div className="trp-main">
                <div className="trp-viewer-card">
                    <div className="trp-viewer-toolbar">
                        <div className="trp-viewer-meta">
                            <Skeleton width={140} height={18} />
                            <Skeleton width={260} height={16} />
                        </div>
                        <Skeleton width={220} height={36} />
                    </div>
                    <Skeleton height="min(78dvh, 960px)" />
                </div>
            </div>
            <div className="trp-review">
                <Skeleton width={110} height={16} />
                <div className="trp-review-card">
                    <Skeleton width="40%" height={14} />
                    <Skeleton height={44} />
                    <Skeleton width="30%" height={14} />
                    <Skeleton height={44} />
                    <Skeleton height={100} />
                    <Skeleton height={44} />
                </div>
            </div>
        </div>
    </div></SkeletonRegion>;
}
