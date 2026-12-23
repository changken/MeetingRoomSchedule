#!/usr/bin/env bash
# 一次性設定：讓 GitHub Actions 用 OIDC 部署到 Azure Container Apps。
# 由人執行（需要已 `az login` 到學生訂閱）。之後會被 Terraform 取代。
#
# 用 user-assigned managed identity 而不是 app registration：
# 學校租戶通常不允許一般使用者建立 app registration，但可以建立 Azure 資源。
#
# 機密（資料庫連線字串、Supabase 金鑰）請事先放進環境變數再執行，
# 不要寫進這個檔案，也不要貼給任何人或 AI：
#   export DB_CONNECTION_STRING='Host=...;Port=5432;Database=postgres;Username=...;Password=...;SSL Mode=Require'
#   export SUPABASE_URL='https://<ref>.supabase.co'
#   export SUPABASE_ANON_KEY='<anon key>'
set -euo pipefail

# Git Bash（Windows）會把開頭是 / 的參數當成 Unix 路徑，把 --scope "/subscriptions/..."
# 改成 "C:/Program Files/Git/subscriptions/..."，Azure 會回 MissingSubscription
export MSYS_NO_PATHCONV=1

# ---- 依需要調整 ----
RG="azure-container-app-sg"
LOCATION="southeastasia"
ENV_NAME="cae-meetingroom"
APP_NAME="ca-meetingroom"
IDENTITY_NAME="id-github-meetingroom"
GITHUB_REPO="changken/MeetingRoomSchedule"          # owner/repo
# GitHub 新 repo 預設啟用不可變 subject，OIDC 的 subject 會帶這兩個數字 ID（公開資訊）。
# 查法：gh api repos/<owner>/<repo> --jq '"\(.owner.id) \(.id)"'
GITHUB_OWNER_ID="8408386"
GITHUB_REPO_ID="1450956746"
FRONTEND_ORIGIN="https://meeting-room-web.pp24513.workers.dev"
# --------------------

# CI 只推 commit SHA 的 tag（沒有 latest），第一次建立要帶一個已存在的 SHA：
#   ./bootstrap.sh ghcr.io/changken/meetingroomschedule:<SHA>
IMAGE="${1:?用法：bootstrap.sh <image:SHA>}"

: "${DB_CONNECTION_STRING:?請先 export DB_CONNECTION_STRING}"
: "${SUPABASE_URL:?請先 export SUPABASE_URL}"
: "${SUPABASE_ANON_KEY:?請先 export SUPABASE_ANON_KEY}"

SUB_ID=$(az account show --query id -o tsv)
TENANT_ID=$(az account show --query tenantId -o tsv)

echo "==> 建立 resource group 與 Container Apps environment"
az group create -n "$RG" -l "$LOCATION" >/dev/null
# 已存在就跳過，中途失敗後可以重跑（重建會多生一個 Log Analytics workspace）
az containerapp env show -n "$ENV_NAME" -g "$RG" >/dev/null 2>&1 \
  || az containerapp env create -n "$ENV_NAME" -g "$RG" -l "$LOCATION" >/dev/null

echo "==> 建立 managed identity 與 GitHub OIDC 憑證"
az identity create -g "$RG" -n "$IDENTITY_NAME" -l "$LOCATION" >/dev/null
CLIENT_ID=$(az identity show -g "$RG" -n "$IDENTITY_NAME" --query clientId -o tsv)
PRINCIPAL_ID=$(az identity show -g "$RG" -n "$IDENTITY_NAME" --query principalId -o tsv)

# subject 只允許 main 分支的 workflow，PR 與其他分支拿不到部署權限
az identity federated-credential show -g "$RG" --identity-name "$IDENTITY_NAME" -n github-main >/dev/null 2>&1 \
  || az identity federated-credential create -g "$RG" --identity-name "$IDENTITY_NAME" \
    -n github-main \
    --issuer "https://token.actions.githubusercontent.com" \
    --subject "repo:${GITHUB_REPO%%/*}@${GITHUB_OWNER_ID}/${GITHUB_REPO#*/}@${GITHUB_REPO_ID}:ref:refs/heads/main" \
    --audiences "api://AzureADTokenExchange" >/dev/null

echo "==> 只授權這個 resource group 的 Contributor"
az role assignment create --assignee-object-id "$PRINCIPAL_ID" \
  --assignee-principal-type ServicePrincipal \
  --role Contributor \
  --scope "/subscriptions/${SUB_ID}/resourceGroups/${RG}" >/dev/null

echo "==> 建立 Container App（若已存在會失敗，請改用 az containerapp update）"
# 一個 replica 常駐：NoShowReleaseWorker 要每分鐘跑，Supabase 也靠它保持活動（ADR 0003、0004）
# 資料庫與金鑰存成 Container App 的 secret，再以 secretref 帶入環境變數
az containerapp create -n "$APP_NAME" -g "$RG" --environment "$ENV_NAME" \
  --image "$IMAGE" --target-port 8080 --ingress external \
  --min-replicas 1 --max-replicas 1 --cpu 0.25 --memory 0.5Gi \
  --secrets "db=${DB_CONNECTION_STRING}" "supabase-anon=${SUPABASE_ANON_KEY}" \
  --env-vars \
    "ConnectionStrings__Database=secretref:db" \
    "Supabase__Url=${SUPABASE_URL}" \
    "Supabase__AnonKey=secretref:supabase-anon" \
    "Cors__AllowedOrigins__0=${FRONTEND_ORIGIN}" \
    "ASPNETCORE_ENVIRONMENT=Production" >/dev/null

echo "==> 套用健康檢查 probe（Startup／Liveness／Readiness）"
# 只有 1 個 replica，readiness 若查 DB 會把 Supabase 短暫抖動放大成整站 503，
# 所以三種 probe 皆打 /health/live（待 replica 超過 1 個再重估）；
# startup 給 30×5s（150 秒）讓啟動時的 migration 跑完。
PROBES_YAML=$(mktemp)
trap 'rm -f "$PROBES_YAML"' EXIT
cat > "$PROBES_YAML" <<YAML
properties:
  template:
    scale:
      minReplicas: 1
      maxReplicas: 1
    containers:
      - name: "${APP_NAME}"
        image: "${IMAGE}"
        resources:
          cpu: 0.25
          memory: 0.5Gi
        env:
          - name: ConnectionStrings__Database
            secretRef: db
          - name: Supabase__Url
            value: "${SUPABASE_URL}"
          - name: Supabase__AnonKey
            secretRef: supabase-anon
          - name: Cors__AllowedOrigins__0
            value: "${FRONTEND_ORIGIN}"
          - name: ASPNETCORE_ENVIRONMENT
            value: Production
        probes:
          - type: Startup
            httpGet:
              path: /health/live
              port: 8080
            initialDelaySeconds: 5
            periodSeconds: 5
            timeoutSeconds: 3
            failureThreshold: 30
          - type: Liveness
            httpGet:
              path: /health/live
              port: 8080
            initialDelaySeconds: 10
            periodSeconds: 10
            timeoutSeconds: 3
            failureThreshold: 3
          - type: Readiness
            httpGet:
              path: /health/live
              port: 8080
            initialDelaySeconds: 5
            periodSeconds: 10
            timeoutSeconds: 3
            failureThreshold: 3
            successThreshold: 1
YAML
az containerapp update -n "$APP_NAME" -g "$RG" --yaml "$PROBES_YAML" >/dev/null

FQDN=$(az containerapp show -n "$APP_NAME" -g "$RG" --query properties.configuration.ingress.fqdn -o tsv)

cat <<EOF

完成。請到 GitHub repo 的 Settings → Secrets and variables → Actions → Variables，新增：
  AZURE_CLIENT_ID        = ${CLIENT_ID}
  AZURE_TENANT_ID        = ${TENANT_ID}
  AZURE_SUBSCRIPTION_ID  = ${SUB_ID}

API 網址：https://${FQDN}
EOF
