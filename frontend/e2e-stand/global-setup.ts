import { seedStand, STAND } from './support/stand';

/** Сид стенда перед прогоном: проверка готовности API и создание тестовых данных через API */
export default async function globalSetup() {
    const health = await fetch(`${STAND.api}/health/ready`);
    if (!health.ok) throw new Error(`Стенд не готов: ${STAND.api}/health/ready → ${health.status}`);
    const seed = await seedStand();
    console.log(`[stand] сид ${seed.run}: группа ${seed.group.name}, работ ${Object.keys(seed.labs).length}`);
}
