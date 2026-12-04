import CopyButton from '../../components/CopyButton/CopyButton';
import { STAND_KEY_TEXT } from './standKeyText';


const formatExample = (template: string) => template.replace('%s', '…');

export default function StandKeyCard({ standKey, flagTemplate }: { standKey: string | null; flagTemplate: string | null }) {
    return (
        <section className="lab-detail-card lab-detail-stand" aria-labelledby="lab-detail-stand-title">
            <h3 className="lab-detail-card-title" id="lab-detail-stand-title">{STAND_KEY_TEXT.title}</h3>
            {standKey ? (
                <>
                    <p className="lab-detail-task-description">{STAND_KEY_TEXT.intro}</p>
                    <div className="lab-detail-stand-key">
                        <code aria-label={STAND_KEY_TEXT.title}>{standKey}</code>
                        <CopyButton value={standKey} label={STAND_KEY_TEXT.copyLabel} />
                    </div>
                    <ol className="lab-detail-stand-steps">
                        {STAND_KEY_TEXT.steps.map((step, index) => (
                            <li key={index}>{index === 1 && flagTemplate
                                ? <>{step}: <code>{formatExample(flagTemplate)}</code>.</>
                                : step}</li>
                        ))}
                    </ol>
                </>
            ) : (
                <p className="lab-detail-stand-unavailable" role="alert">{STAND_KEY_TEXT.unavailable}</p>
            )}
        </section>
    );
}
