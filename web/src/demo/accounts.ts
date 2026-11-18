// 公開 demo 帳號：密碼刻意公開並顯示在頁面上（ADR 0004 2026-11 補充）。不放專案擁有者自己的帳號
export const demoPassword: string = import.meta.env.VITE_DEMO_PASSWORD ?? ''

export const demoAccounts = [
  { label: '員工（Alice）', email: 'alice@changken.net' },
  { label: '管理員（Dave）', email: 'dave@changken.net' },
] as const
