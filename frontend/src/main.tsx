import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { LazyMotion, domAnimation } from 'motion/react'
import './index.css'
import App from './App.tsx'
import { initClientTelemetry } from './features/telemetry/clientTelemetry'

// CB-11: ошибки JavaScript и Web Vitals уходят на бэкенд пачкой через sendBeacon
initClientTelemetry()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    {/* Иконки используют облегчённые `m.*`: из motion подключаются только анимации и жесты (без drag и layout) */}
    <LazyMotion features={domAnimation}>
      <App />
    </LazyMotion>
  </StrictMode>,
)
