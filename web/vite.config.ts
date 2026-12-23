import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vitest/config'

// https://vite.dev/config/
export default defineConfig({
  plugins: [vue()],
  test: {
    environment: 'jsdom',
    // Playwright 與 smoke（node:test）測試各自執行，避免 Vitest 撿到
    exclude: ['e2e/**', 'smoke/**', '**/node_modules/**', '**/dist/**'],
    // 測試用的固定值，不依賴本機 .env
    env: {
      // CI 沒有 .env：API 要絕對網址（Node 的 fetch 不收相對路徑），Supabase 只需要非空值
      VITE_API_BASE_URL: 'http://localhost',
      VITE_SUPABASE_URL: 'http://localhost',
      VITE_SUPABASE_ANON_KEY: 'anon-key-for-test',
      VITE_DEMO_PASSWORD_ALICE: 'alice-pw-for-test',
      VITE_DEMO_PASSWORD_BOB: 'bob-pw-for-test',
      VITE_DEMO_PASSWORD_CAROL: 'carol-pw-for-test',
      VITE_DEMO_PASSWORD_DAVE: 'dave-pw-for-test',
      VITE_DEMO_PASSWORD_CRISTIANO: 'cristiano-pw-for-test',
    },
  },
})
