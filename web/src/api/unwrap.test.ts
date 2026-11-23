import { describe, expect, it } from 'vitest'
import { ApiError, unwrap } from './unwrap'

const failure = (error: unknown, status = 400) => Promise.resolve({ error, response: { status } as Response })

describe('API 回應轉成錯誤訊息', () => {
  it('驗證失敗時顯示 errors 裡每一條原因，而不是籠統的 detail', async () => {
    const error = {
      detail: 'One or more validation errors occurred',
      errors: [{ description: '開始時間必須晚於現在' }, { description: '週末不開放' }],
    }
    await expect(unwrap(failure(error))).rejects.toThrow('開始時間必須晚於現在；週末不開放')
  })

  it('沒有 errors 時直接顯示後端的 detail', async () => {
    await expect(unwrap(failure({ detail: '找不到會議室' }, 404))).rejects.toThrow('找不到會議室')
  })

  it('連線失敗會標示為網路錯誤', async () => {
    const error = (await unwrap(Promise.reject(new TypeError('Failed to fetch'))).catch((e) => e)) as ApiError
    expect(error).toBeInstanceOf(ApiError)
    expect(error.network).toBe(true)
  })
})

describe('成功但沒有 body 的回應', () => {
  it('204 不當成失敗，回傳 undefined', async () => {
    const request = Promise.resolve({ response: { status: 204, ok: true } as Response })
    await expect(unwrap(request)).resolves.toBeUndefined()
  })
})
