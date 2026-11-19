import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vitest/config'

// https://vite.dev/config/
export default defineConfig({
  plugins: [vue()],
  test: {
    environment: 'jsdom',
    // 測試用的固定值，不依賴本機 .env
    env: {
      VITE_DEMO_PASSWORD_ALICE: 'alice-pw-for-test',
      VITE_DEMO_PASSWORD_BOB: 'bob-pw-for-test',
      VITE_DEMO_PASSWORD_CAROL: 'carol-pw-for-test',
      VITE_DEMO_PASSWORD_DAVE: 'dave-pw-for-test',
      VITE_DEMO_PASSWORD_CRISTIANO: 'cristiano-pw-for-test',
    },
  },
})
