import { useNavigate } from 'react-router-dom';
import { Icon } from '../../components/Icon';
import { Skeleton, SkeletonRegion } from '../../components/Skeleton/Skeleton';
import { QUESTION_SKELETON_ROWS, QUESTIONS_TEXT } from './questionsText';
import './QuestionsPage.css';
import '../../features/questions/QuestionLabCard.css';

// Скелетоны вопросов в разметке итоговых карточек и панелей. Одни и те же компоненты показывают
// заглушка ленивого чанка (routes/RouteFallbacks) и страница при загрузке данных.

const text = (width: number | string) => <Skeleton text width={width} />;

/** Карточки списка: заголовок с датой, бейдж статуса; у преподавателя ещё строка текста. */
export function QuestionCardsSkeleton({ rows = QUESTION_SKELETON_ROWS, teacher = false }: { rows?: number; teacher?: boolean }) {
    return <SkeletonRegion label={QUESTIONS_TEXT.loading}>
        <div className="qst-list">
            {Array.from({ length: rows }, (_, i) => <div key={i} className="qst-card qst-card--skeleton">
                <div className="qst-card__header">
                    <p className="qst-card__title">{text(`${(teacher ? 34 : 62) - i % 3 * 8}%`)}</p>
                    <span className="qst-card__date">{text(84)}</span>
                </div>
                <div className="qst-card__meta">
                    <span className="qst-badge"><span>{text(56)}</span></span>
                    {teacher && <span className="qst-lab-link">{text(110)}</span>}
                </div>
                {teacher && <p className="qst-card__desc">{text(`${80 - i % 3 * 10}%`)}</p>}
            </div>)}
        </div>
    </SkeletonRegion>;
}

/** Кнопка «Задать вопрос» до загрузки чанка: размер настоящей, без действия. */
export function StudentQuestionsHeaderSkeleton() {
    return <div className="qst-header qst-header--end" aria-hidden="true">
        <span className="qst-new-btn qst-control--skeleton"><Icon name="plus" size={14} />{QUESTIONS_TEXT.ask}</span>
    </div>;
}

/** Фильтры преподавателя до загрузки чанка: те же поля без действий. */
export function TeacherQuestionsFiltersSkeleton() {
    return <div className="qst-filters" aria-hidden="true">
        <span className="qst-filter-select qst-control--skeleton">{QUESTIONS_TEXT.allStatuses}</span>
        <span className="qst-filter-select qst-control--skeleton">{QUESTIONS_TEXT.allLabs}</span>
        <span className="qst-filter-input qst-control--skeleton">{QUESTIONS_TEXT.searchPlaceholder}</span>
    </div>;
}

/** Список вопросов целиком — заглушка ленивого чанка. */
export function QuestionsListSkeleton({ teacher }: { teacher: boolean }) {
    return <div className="qst-page">
        {teacher ? <TeacherQuestionsFiltersSkeleton /> : <StudentQuestionsHeaderSkeleton />}
        <QuestionCardsSkeleton teacher={teacher} />
    </div>;
}

/** Кнопка «Назад к вопросам» — настоящая и в заглушке: она работает и до загрузки чанка. */
export function QuestionsBackButton() {
    const navigate = useNavigate();
    return <button type="button" className="qst-back" onClick={() => navigate('/questions')}>
        <Icon name="chevronLeft" size={14} />
        {QUESTIONS_TEXT.back}
    </button>;
}

/** Вопрос с перепиской: шапка, карточка вопроса, два сообщения и поле ответа. */
export function QuestionDetailSkeleton() {
    return <SkeletonRegion label={QUESTIONS_TEXT.questionLoading}>
        <div className="qst-header qst-header--detail">
            <h1 className="qst-detail-title qst-detail-title--skeleton">{text(220)}</h1>
            <span className="qst-badge"><span>{text(56)}</span></span>
        </div>
        {/* Карточка работы (QuestionLabCard): у большинства вопросов она есть, место держится заранее */}
        <div className="qlab">
            <p className="qlab__kicker">{text(64)}</p>
            <p className="qlab__name">{text(180)}</p>
            <p className="qlab__meta">{text(140)}</p>
            <div className="qlab__actions"><span className="qlab__btn">{text(110)}</span></div>
        </div>
        <div className="qst-question-card">
            <div className="qst-question-card__meta">{text(120)}</div>
            <div className="qst-question-card__label">{text(60)}</div>
            <p className="qst-question-card__text">{text('64%')}</p>
        </div>
        <div className="qst-chat">
            {(['theirs', 'mine'] as const).map((side, i) => <div key={side} className={`qst-msg qst-msg--${side}`}>
                <span className="qst-msg__name">{text(90)}</span>
                <div className="qst-msg__bubble qst-msg__bubble--skeleton">{text(i ? 160 : 240)}</div>
                <span className="qst-msg__time">{text(48)}</span>
            </div>)}
            {/* Как у страницы: пустой якорь прокрутки в конце переписки — тот же промежуток */}
            <div />
        </div>
        <div className="qst-chat-bar">
            <div className="qst-chat-bar__compose">
                <div className="qst-chat-bar__hint">{text('55%')}</div>
                <span className="qst-chat-bar__input qst-chat-bar__input--skeleton" />
            </div>
            <span className="skeleton qst-chat-actions--skeleton" />
            <span className="qst-chat-bar__send qst-control--skeleton">{text(72)}</span>
        </div>
    </SkeletonRegion>;
}

/** Страница вопроса до загрузки чанка: настоящая кнопка «Назад» и тот же скелетон, что у страницы. */
export function QuestionDetailPageSkeleton() {
    return <div className="qst-page">
        <QuestionsBackButton />
        <QuestionDetailSkeleton />
    </div>;
}

/** Форма нового вопроса до загрузки чанка: те же подписи, поля и кнопки, без действий. */
export function QuestionCreatePageSkeleton() {
    return <div className="qst-page">
        <QuestionsBackButton />
        <SkeletonRegion className="qst-create-card" label={QUESTIONS_TEXT.formLoading}>
            <h1 className="qst-create-title">{QUESTIONS_TEXT.createTitle}</h1>
            <div className="qst-form-field">
                <span className="qst-form-label">{QUESTIONS_TEXT.nameLabel}</span>
                <span className="qst-form-input qst-control--skeleton">{text('40%')}</span>
            </div>
            <div className="qst-form-field">
                <span className="qst-form-label">{QUESTIONS_TEXT.labLabel}</span>
                <span className="qst-form-input qst-control--skeleton qst-control--select">{text('55%')}</span>
            </div>
            <div className="qst-form-field">
                <span className="qst-form-label">{QUESTIONS_TEXT.descriptionLabel}</span>
                <span className="qst-form-textarea qst-control--skeleton" />
            </div>
            <div className="qst-form-actions">
                <span className="qst-btn-secondary qst-control--skeleton">{QUESTIONS_TEXT.cancel}</span>
                <span className="qst-btn-primary qst-control--skeleton">{QUESTIONS_TEXT.send}</span>
            </div>
        </SkeletonRegion>
    </div>;
}
