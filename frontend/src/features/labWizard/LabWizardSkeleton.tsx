import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import { STEP_TITLES, STEPS } from './labWizardModel';
import '../../components/HeroPanel/HeroPanel.css';
import './LabWizard.css';

/** Мастер работы до загрузки чанка или данных: те же шаги, карточка шага и колонка предпросмотра. */
export function LabWizardSkeleton({ label = 'Загрузка формы работы' }: { label?: string }) {
    return <SkeletonRegion className="lwz-page" label={label}>
        <div className="lwz-breadcrumb"><Skeleton text width={200} /></div>
        <div className="hero-panel lwz-hero">
            <ol className="lwz-steps">
                {STEPS.map((step, i) => <li key={step} className={`lwz-step${i === 0 ? ' lwz-step--current' : ''}`}>
                    <span className="lwz-step__button"><span className="lwz-step__mark">{i + 1}</span><span className="lwz-step__label">{STEP_TITLES[step]}</span></span>
                </li>)}
            </ol>
        </div>
        <div className="lwz-layout">
            <div className="lwz-main">
                <div className="lwz-card">
                    <p className="lwz-kicker"><Skeleton text width={90} /></p>
                    <p className="lwz-card__title"><Skeleton text width={160} /></p>
                    {Array.from({ length: 3 }, (_, i) => <div className="lwz-field" key={i}>
                        <Skeleton text width={120} /><Skeleton height={44} />
                    </div>)}
                </div>
            </div>
            <div className="lwz-aside"><Skeleton height={180} /><Skeleton text width="80%" /></div>
        </div>
    </SkeletonRegion>;
}
