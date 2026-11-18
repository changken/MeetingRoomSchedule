// 公開 demo 帳號：密碼刻意公開並顯示在頁面上（ADR 0004 2026-11 補充）；不放專案擁有者自己的帳號。
// 密碼不寫進程式碼，建置時由環境變數帶入（每個帳號一組）
export const demoAccounts = [
  {
    label: '員工（Alice）',
    email: 'alice@changken.net',
    password: import.meta.env.VITE_DEMO_PASSWORD_ALICE ?? '',
  },
  {
    label: '員工（Bob）',
    email: 'bob@changken.net',
    password: import.meta.env.VITE_DEMO_PASSWORD_BOB ?? '',
  },
  {
    label: '員工（Carol）',
    email: 'carol@changken.net',
    password: import.meta.env.VITE_DEMO_PASSWORD_CAROL ?? '',
  },
  {
    label: '管理員（Dave）',
    email: 'dave@changken.net',
    password: import.meta.env.VITE_DEMO_PASSWORD_DAVE ?? '',
  },
    {
        label: '無身分（cristiano）',
        email: 'cristiano@changken.net',
        password: import.meta.env.VITE_DEMO_PASSWORD_CRISTIANO ?? '',
    }
] as const
