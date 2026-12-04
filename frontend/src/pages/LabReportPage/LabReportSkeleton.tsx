import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import { useIsPhone } from '../../hooks/useIsPhone';
import './LabReportPage.css';

/** Раскладка экрана отчёта на время загрузки данных и чанка страницы (стили страницы — в основном бандле). */
export default function LabReportSkeleton() {
    const isPhone = useIsPhone();
    // CB-23: на телефоне — раскладка макета 122: назад, заголовок, вкладки, карточка комментария, выбор файла
    if (isPhone) {
        return <SkeletonRegion label="Загружаем отчёт"><div className="lab-rm">
            <div className="lab-m-skeleton-back"><Skeleton width={150} height={22} /></div>
            <div className="lab-rm-head"><Skeleton width="55%" height={30} /><Skeleton width="40%" height={18} /></div>
            <div className="lab-rm-tabs"><Skeleton height={48} /><Skeleton height={48} /></div>
            <Skeleton height={140} className="lab-m-skeleton-card" />
            <Skeleton height={150} className="lab-m-skeleton-card" />
        </div></SkeletonRegion>;
    }
    return <div className="lab-report-page">
        <SkeletonRegion><Skeleton width="45%" height={20} /></SkeletonRegion>
        <SkeletonRegion><div className="lab-report-header">
            <Skeleton width="50%" height={28} /><Skeleton width={260} height={38} />
        </div></SkeletonRegion>
        <SkeletonRegion><div className="lab-report-upload">
            <Skeleton width={180} height={18} />
            <Skeleton height={210} />
            <Skeleton height={44} />
        </div></SkeletonRegion>
    </div>;
}
