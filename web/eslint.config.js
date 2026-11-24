import tseslint from 'typescript-eslint'
import vueParser from 'vue-eslint-parser'

// 只開專案自訂的規則，不套用整套 recommended。每條規則都對應 AGENTS.md 的一個約定，
// 違反時要改程式，不要用 eslint-disable 繞過。

// 「現在」只能從 src/lib/clock.ts 取得，對應後端的 IDateTimeProvider
const noSystemClock = [
  {
    selector: "NewExpression[callee.name='Date'][arguments.length=0]",
    message: '不要直接用 new Date() 取得現在，改用 src/lib/clock.ts 的 currentTime()',
  },
  {
    selector: "CallExpression[callee.object.name='Date'][callee.property.name='now']",
    message: '不要直接用 Date.now() 取得現在，改用 src/lib/clock.ts 的 currentTime()',
  },
]

// 呼叫 API 一律走產生的 client（src/api/client.ts），不直接用 fetch
const noRawFetch = [
  {
    selector: "CallExpression[callee.name='fetch']",
    message: '不要直接呼叫 fetch，改用 src/api/client.ts 的 client',
  },
]

// 不用 as 強轉型別（as const 除外）；API 回應的形狀由產生的 schema 保證，要縮小型別就寫型別守衛
const noTypeAssertion = [
  {
    selector: "TSAsExpression:not([typeAnnotation.typeName.name='const'])",
    message: '不要用 as 強轉型別，改用型別守衛或正確標註型別（as const 可以）',
  },
]

export default tseslint.config(
  { ignores: ['dist', 'node_modules', 'src/api/schema.d.ts'] },
  {
    files: ['src/**/*.ts', 'src/**/*.vue'],
    languageOptions: {
      parser: vueParser,
      parserOptions: { parser: tseslint.parser, sourceType: 'module', extraFileExtensions: ['.vue'] },
    },
    rules: {
      'no-restricted-syntax': ['error', ...noSystemClock, ...noRawFetch, ...noTypeAssertion],
    },
  },
  {
    // clock.ts 是唯一可以讀系統時鐘的地方
    files: ['src/lib/clock.ts'],
    rules: { 'no-restricted-syntax': ['error', ...noRawFetch, ...noTypeAssertion] },
  },
  {
    // API 邊界：client 本身可以用 fetch，unwrap 要把沒有 body 的成功回應轉成 T，需要 as
    files: ['src/api/**'],
    rules: { 'no-restricted-syntax': ['error', ...noSystemClock] },
  },
  {
    // 測試要自己造時間、替身與假資料
    files: ['src/**/*.test.ts'],
    rules: { 'no-restricted-syntax': 'off' },
  },
)
