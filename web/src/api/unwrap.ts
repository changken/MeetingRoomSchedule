// 把 openapi-fetch 的回傳轉成「成功拿資料、失敗丟 ApiError」。
// 被後端擋下時直接用後端回的 detail，不自己改寫。
export class ApiError extends Error {
  readonly network: boolean

  constructor(message: string, network = false) {
    super(message)
    this.network = network
  }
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
  const detail = (result.error as { detail?: string } | undefined)?.detail
  throw new ApiError(detail ?? `操作失敗（${result.response.status}）`)
}
