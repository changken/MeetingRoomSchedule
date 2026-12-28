// 只輸出已知名稱和錯誤代碼，避免把日誌中的機密或指令送進模型。
const jobs = ['failure-analysis-tests', 'pr-base', 'build-and-test', 'web', 'changes', 'image', 'image-manifest', 'image-scan', 'deploy', 'deploy-azure']
const steps = [
  '安裝 Trivy 並驗證 SHA256', '掃描容器映像',
  'base 必須是 main', 'Restore', 'Build', 'Test', 'Lint', 'Smoke verifier tests',
  'Install Playwright Chromium', 'E2E', '記錄 digest', '合併 manifest', '確認兩個架構都在',
  '更新 image tag', '更新 Container App 的 image', '冒煙測試 /health/live',
  'Run pnpm install --frozen-lockfile', 'Run azure/login@v2', 'Run docker/build-push-action@v6',
  'Run docker/login-action@v3', 'Run actions/checkout@v4'
]
const signals = [
  '40P01', '23P01', '23505', 'ECONNREFUSED', 'ETIMEDOUT', 'ENOSPC', 'EACCES',
  'ERR_PNPM_OUTDATED_LOCKFILE', 'ERR_PNPM_FETCH_404', 'unauthorized', 'forbidden',
  'permission denied', 'timeout', 'timed out', 'out of memory', 'no space left on device',
  '新 revision', '等待新 revision 進入 Running 超時', 'Container App 部署失敗',
  '/health/live 連續 12 次檢查失敗', 'push 重試 5 次仍失敗'
]

function evidence(job, log) {
  const name = job.name.split(' (')[0]
  const arch = /^image(?:-scan)? \((amd64|arm64)[,)]/.exec(job.name)?.[1]
  const lower = log.toLowerCase()
  const codes = log.match(/\b(?:CS|TS|NU|MSB|NETSDK)\d{4,5}\b/g) || []
  return {
    job: jobs.includes(name) ? name : '其他',
    ...(arch && { arch }),
    steps: job.steps.filter(s => s.conclusion === 'failure').map(s =>
      steps.includes(s.name) ? s.name : 'step #' + Number(s.number)),
    signals: log ? [...signals.filter(s => lower.includes(s.toLowerCase())),
      ...new Set(codes.slice(0, 20))] : ['無法取得日誌']
  }
}

function currentPR(pr, run) {
  return pr.state === 'open' && !pr.draft && pr.base.ref === 'main' &&
    pr.head.repo != null && pr.head.repo.id === run.head_repository?.id && pr.head.sha === run.head_sha
}

// 先挑最新一次，再看結論，避免成功或重跑中仍回報舊失敗。
function selectRun(pr, runs) {
  const latest = runs.filter(run => run.event === 'pull_request' && currentPR(pr, run) &&
    run.pull_requests?.some(item => item.number === pr.number)).sort((a, b) => b.id - a.id)[0]
  return latest?.conclusion === 'failure' ? latest : undefined
}

const marker = '<!-- mrs-ci-diagnosis -->'
const stamp = run => marker + '\n<!-- run:' + run.id + ':' + run.run_attempt + ' -->'
const isDiagnosis = comment => comment?.user.login === 'github-actions[bot]' && comment.body.startsWith(marker)
const reported = (comment, run) => isDiagnosis(comment) && comment.body.startsWith(stamp(run))

async function latestFailure(github, repo, number) {
  const { data: pr } = await github.rest.pulls.get({ ...repo, pull_number: number })
  if (pr.draft || pr.state !== 'open') return
  const runs = await github.paginate(github.rest.actions.listWorkflowRuns, {
    ...repo, workflow_id: 'ci.yml', event: 'pull_request', head_sha: pr.head.sha, per_page: 100
  })
  const run = selectRun(pr, runs)
  if (!run) return
  const comments = await github.paginate(github.rest.issues.listComments, {
    ...repo, issue_number: number, per_page: 100
  })
  const old = comments.find(isDiagnosis)
  if (!reported(old, run)) return { run, old }
}

module.exports = { evidence, currentPR, selectRun, reported, latestFailure, stamp }
