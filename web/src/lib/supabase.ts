import { createClient } from '@supabase/supabase-js'

// URL 和 anon key 都是公開值（anon key 沒有 RLS 以外的權限，Data API 已關閉），建置時由環境變數帶入
export const supabase = createClient(
  import.meta.env.VITE_SUPABASE_URL,
  import.meta.env.VITE_SUPABASE_ANON_KEY,
)
