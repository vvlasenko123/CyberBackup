import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import './LabsPage.css';

/** Раскладка списка на время загрузки: поиск, заголовок блока и строки работ — без сдвига после ответа. */
export default function StudentLabsSkeleton() {
    return (
        <SkeletonRegion label="Загружаем лабораторные"><div className="labs-page labs-page--student">
            <Skeleton width={160} height={18} />
            <Skeleton height={52} className="labs-search-skeleton" />
            <div className="labs-block">
                <h3 className="labs-block-title"><Skeleton width={180} /></h3>
                <ul className="labs-block-list">
                    {Array.from({ length: 5 }, (_, i) => (
                        <li key={i} className="labs-item">
                            <Skeleton width={24} height={24} />
                            <span className="labs-item-info">
                                <span className="labs-item-main">
                                    <Skeleton width={`${220 - (i % 3) * 40}px`} height={18} />
                                    <Skeleton width={150} height={14} />
                                </span>
                                <span className="labs-item-meta"><Skeleton width={140} height={16} /></span>
                            </span>
                        </li>
                    ))}
                </ul>
            </div>
        </div></SkeletonRegion>
    );
}
