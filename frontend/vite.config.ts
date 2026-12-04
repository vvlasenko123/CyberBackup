import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// Библиотеки, которые меняются реже кода приложения, — отдельными чанками:
// они кэшируются браузером между выкладками и не раздувают основной чанк.
// Библиотеки ленивых экранов (react-day-picker, docx-preview) остаются в их чанках.
const vendorChunks = [
  { name: 'react-vendor', test: /[\\/]node_modules[\\/](react|react-dom|scheduler)[\\/]/ },
  { name: 'router-vendor', test: /[\\/]node_modules[\\/](react-router|react-router-dom|cookie|set-cookie-parser)[\\/]/ },
  { name: 'motion-vendor', test: /[\\/]node_modules[\\/](motion|framer-motion|motion-dom|motion-utils)[\\/]/ },
]

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  build: {
    rolldownOptions: {
      output: {
        codeSplitting: {
          groups: vendorChunks,
        },
      },
    },
  },
})
