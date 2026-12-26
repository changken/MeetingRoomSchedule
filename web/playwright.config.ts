import { defineConfig, devices } from '@playwright/test'

export default defineConfig({
  testDir: './e2e',
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  workers: process.env.CI ? 1 : undefined,
  // CI 產生 GitHub annotations 與 HTML 報告供失敗時上傳 artifact
  reporter: process.env.CI ? [['github'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: 'http://127.0.0.1:4173',
    serviceWorkers: 'block',
    timezoneId: 'Asia/Taipei',
    trace: 'on-first-retry',
    screenshot: 'only-on-failure',
  },
  projects: [
    {
      name: 'chromium',
      use: { ...devices['Desktop Chrome'] },
    },
  ],
  webServer: {
    command: 'pnpm dev --host 127.0.0.1 --port 4173 --strictPort',
    url: 'http://127.0.0.1:4173',
    reuseExistingServer: false,
    // 明確注入假值，避免本機 .env.local 外洩進 E2E
    env: {
      VITE_SUPABASE_URL: 'https://e2e.supabase.co',
      VITE_SUPABASE_ANON_KEY: 'e2e-anon-key',
      VITE_API_BASE_URL: 'https://api.e2e.local',
      VITE_DEMO_PASSWORD_ALICE: 'e2e-password-alice',
      VITE_DEMO_PASSWORD_BOB: 'e2e-password-bob',
      VITE_DEMO_PASSWORD_CAROL: 'e2e-password-carol',
      VITE_DEMO_PASSWORD_DAVE: 'e2e-password-dave',
      VITE_DEMO_PASSWORD_CRISTIANO: 'e2e-password-cristiano',
    },
  },
})
