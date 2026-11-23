// 把 openapi-fetch 的回傳轉成「成功拿資料、失敗丟 ApiError」。
// 被後端擋下時直接用後端回的 detail，不自己改寫。
export class ApiError extends Error {
  readonly network: boolean
  // 後端回的 problem 原文（例如 409 附的 conflictingBooking），沒有就是 undefined
  readonly problem?: unknown

  constructor(message: string, network = false, problem?: unknown) {
    super(message)
    this.network = network
    this.problem = problem
  }
}

interface ProblemBody {
  detail?: string
  errors?: { description?: string }[]
}

interface FetchResult<T> {
  data?: T
  error?: unknown
  response: Response
}

export async function unwrap<T>(request: Promise<FetchResult<T>>): Promise<T> {
  let result: FetchResult<T>
  try {
    result = await request
  } catch {
    // fetch 本身失敗（斷線、DNS、CORS）
    throw new ApiError('無法連線到伺服器，請檢查網路後重試', true)
  }
  if (result.data !== undefined) return result.data
  // 204 這類成功回應沒有 body，data 是 undefined，要看 response.ok 才知道有沒有成功
  if (result.response.ok) return undefined as T
  const problem = result.error as ProblemBody | undefined
  // 驗證失敗（400）的 detail 只有籠統的一句話，真正的原因在 errors 裡，要一起顯示
  const reasons = problem?.errors?.map((e) => e.description).filter(Boolean) ?? []
  const message = reasons.length > 0 ? reasons.join('；') : problem?.detail
  throw new ApiError(message ?? `操作失敗（${result.response.status}）`, false, result.error)
}
