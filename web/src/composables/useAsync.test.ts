import { describe, expect, it } from 'vitest'
import { useAsync } from './useAsync'

function deferred<T>() {
  let resolve!: (v: T) => void
  const promise = new Promise<T>((r) => (resolve = r))
  return { promise, resolve }
}

describe('useAsync', () => {
  it('併發時舊的回應不會蓋掉新的', async () => {
    const first = deferred<string>()
    const second = deferred<string>()
    const loads = [first.promise, second.promise]
    const { data, loading, run } = useAsync(() => loads.shift()!)

    const p1 = run()
    const p2 = run()
    second.resolve('新')
    await p2
    first.resolve('舊')
    await p1

    expect(data.value).toBe('新')
    expect(loading.value).toBe(false)
  })

  it('舊的請求失敗也不會蓋掉新的結果', async () => {
    let rejectFirst!: (e: Error) => void
    const first = new Promise<string>((_, reject) => (rejectFirst = reject))
    const second = deferred<string>()
    const loads = [first, second.promise]
    const { data, error, run } = useAsync(() => loads.shift()!)

    const p1 = run()
    const p2 = run()
    second.resolve('新')
    await p2
    rejectFirst(new Error('舊的失敗'))
    await p1

    expect(data.value).toBe('新')
    expect(error.value).toBeNull()
  })
})
