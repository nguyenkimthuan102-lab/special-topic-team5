# Hướng dẫn thiết lập Jenkins CI/CD cho BrainMemo

Tài liệu này hướng dẫn cấu hình đầy đủ quy trình tự động:
**Merge PR vào nhánh `dev` / `develop` → Tự động test toàn bộ → Build Docker images → Tự động deploy lên `Staging` với secrets chỉ định → Test tay trên Staging → Bấm duyệt (`Deploy to Prod`) để đưa đúng bản image đó lên `Production`.**

---

## 1. Kiến trúc luồng Pipeline (`infra/jenkins/Jenkinsfile`)

1. **CI: Test & Build Images** (chạy trên mọi nhánh/PR):
   - `Preflight`: Kiểm tra `node`, `corepack pnpm`, `.NET SDK`, `docker`, `docker compose` và xác định nhánh hiện tại.
   - `Workspace Install (pnpm)`: `corepack pnpm install --frozen-lockfile`.
   - `OpenAPI Bundle & Lint`: Kiểm tra `tools` test, `openapi:check`, `openapi:lint`.
   - `Frontend Quality & Build`: `lint`, `typecheck`, `test` (Vitest), `build`.
   - `Backend Build & Unit/Architecture Tests`: `dotnet restore`, `dotnet build -c Release`, `dotnet test` (loại trừ MinIO integration test).
   - `Backend MinIO Integration Tests`: Bật tạm MinIO từ `infra/docker-compose.dev.yml`, chạy `MinioIntegrationTests`, sau đó tự dọn dẹp.
   - `AI Service Verification`: Kiểm tra cú pháp Python / `pytest` (nếu có thư mục `ai-service/app`).
   - `Infra Config & Docker Image Builds`: Kiểm tra cú pháp Docker Compose (`dev`, `staging`, `prod`), `nginx -t`, và build Docker images cho toàn ứng dụng với tag `IMAGE_TAG` (12 ký tự đầu của `GIT_COMMIT`):
     - `brainmemo-webapi:${IMAGE_TAG}`
     - `brainmemo-frontend:${IMAGE_TAG}`
2. **Deploy to Staging** (chỉ tự động chạy khi nhánh là `dev` hoặc `develop`, hoặc chọn `staging-only`):
   - Kiểm tra sự tồn tại của `${SECRETS_DIR}/.env.staging` và `${SECRETS_DIR}/appsettings.Staging.json`.
   - Khởi chạy `infra/docker-compose.yml` + `infra/docker-compose.staging.yml` bằng `--no-build` (dùng đúng image vừa test ở bước 1).
   - Chạy `minio-init` và kiểm tra health (`/nginx-health`, `/health`) tại `STAGING_URL` (mặc định `http://127.0.0.1:8088`).
3. **Manual Test & Approve Production** (tạm dừng không giữ executor, tối đa 7 ngày):
   - Bạn truy cập Staging để **test tay** các tính năng mới.
   - Nếu ổn hết: vào Jenkins Build → bấm **Deploy to Prod**.
   - Nếu phát hiện lỗi: bấm **Abort** để dừng pipeline, sửa code và tạo PR mới.
4. **Deploy to Production**:
   - Kiểm tra `${SECRETS_DIR}/.env.production`, `${SECRETS_DIR}/appsettings.Production.json`, và SSL cert (`infra/certs/origin.pem`, `infra/certs/origin.key`).
   - Deploy `infra/docker-compose.prod.yml` bằng `--no-build` với **đúng `IMAGE_TAG` đã test trên Staging**.

---

## 2. Chuẩn bị môi trường trên máy chủ / Jenkins Agent

Jenkins Agent cần cài sẵn:
- **Git**
- **Node.js ≥ 22** (có sẵn `corepack`)
- **.NET 9 SDK** (`dotnet --version`)
- **Docker Engine** & **Docker Compose v2** (`docker compose version`)
- **curl** (để chạy smoke check)
- *(Tuỳ chọn)* **Python 3.11+** nếu có `ai-service/app`

> **Lưu ý nếu chạy Jenkins trong Docker container (Docker-out-of-Docker):**
> - Mount `/var/run/docker.sock:/var/run/docker.sock` vào container Jenkins và cấp quyền cho user `jenkins` truy cập Docker socket.
> - **Quan trọng về đường dẫn `SECRETS_DIR`:** Khi chạy `docker compose` từ trong container Jenkins, Docker daemon trên **host** sẽ tìm file bind-mount (`appsettings.Staging.json`, `appsettings.Production.json`) theo đường dẫn của **host**. Vì vậy hãy mount thư mục secrets vào **cùng đường dẫn** bên trong container Jenkins (hoặc đặt `SECRETS_DIR` là đường dẫn giống hệt nhau trên cả host và container Jenkins, ví dụ `/opt/brainmemo-secrets`).

---

## 3. Chuẩn bị thư mục Secrets (`SECRETS_DIR`)

Tạo một thư mục nằm **ngoài repo Git** (mặc định trong `Jenkinsfile` là `D:/Study/ĐA Học Máy Nâng Cao/BrainMemo-Secrets`, có thể đổi bằng tham số `SECRETS_DIR` trên Jenkins):

```text
BrainMemo-Secrets/
├─ .env.staging
├─ appsettings.Staging.json
├─ .env.production
└─ appsettings.Production.json
```

### 3.1. Tạo secrets cho Staging
1. Copy `infra/env/.env.staging.example` → `<SECRETS_DIR>/.env.staging` và điền mật khẩu Staging.
   - Mặc định Staging dùng port `8088` (Nginx), `3308` (MySQL), `9010/9011` (MinIO), `8026` (Mailpit) để **không đụng port** với môi trường Dev (`80`/`3307`) hoặc Prod (`80`/`443`).
2. Copy `infra/env/appsettings.Staging.json.example` → `<SECRETS_DIR>/appsettings.Staging.json` và điền `ConnectionStrings`, `Jwt:SigningKey`, `S3`, `GoogleAuth`, `AI:GeminiApiKey`.
   - Đảm bảo `Cors:AllowedOrigins` khớp với URL Staging (ví dụ `http://localhost:8088` hoặc domain staging của bạn).

### 3.2. Tạo secrets & SSL cho Production
1. Copy `infra/env/.env.prod.example` → `<SECRETS_DIR>/.env.production` và điền toàn bộ secrets Production.
2. Tạo `<SECRETS_DIR>/appsettings.Production.json` với cấu hình Production (tắt Swagger: `"Swagger": { "Enabled": false }`).
3. Đặt cặp chứng chỉ SSL cho Nginx Production vào `infra/certs/`:
   - `infra/certs/origin.pem`
   - `infra/certs/origin.key`
   *(Không commit 2 file này lên Git; có thể đặt sẵn trên server hoặc copy vào workspace trước khi deploy prod).*

---

## 4. Cấu hình Jenkins Job & Tự động chạy khi Merge PR vào `dev`

### Cách A: Dùng Multibranch Pipeline (Khuyên dùng)
1. Trên Jenkins Dashboard → **New Item** → nhập tên (ví dụ `BrainMemo-CI-CD`) → chọn **Multibranch Pipeline** → **OK**.
2. Trong mục **Branch Sources** → **Add source** → chọn **Git** (hoặc **GitHub**):
   - Nhập **Project Repository** URL của repo.
   - Thêm Credentials (SSH key hoặc Personal Access Token) nếu repo private.
   - Trong **Behaviors**: bật **Discover branches** (và **Discover pull requests** nếu muốn chạy CI cho PR trước khi merge).
3. Trong mục **Build Configuration**:
   - **Mode**: `by Jenkinsfile`
   - **Script Path**: `infra/jenkins/Jenkinsfile`
4. Cấu hình **Webhook tự động chạy khi merge PR vào `dev`/`develop`**:
   - Cài plugin **Multibranch Scan Webhook Trigger** (hoặc **GitHub Branch Source**).
   - Trên GitHub repo → **Settings → Webhooks → Add webhook**:
     - **Payload URL**: `http://<JENKINS_URL>/multibranch-webhook-trigger/invoke?token=brainmemo-dev` (hoặc `http://<JENKINS_URL>/github-webhook/` nếu dùng GitHub plugin).
     - **Content type**: `application/json`
     - **Events**: chọn **Just the push event** (khi merge PR vào `dev`/`develop`, GitHub sẽ bắn sự kiện push lên nhánh đó) hoặc **Pull requests** + **Pushes**.

### Cách B: Dùng Pipeline đơn (Single Pipeline Job)
1. **New Item** → **Pipeline** → **OK**.
2. Trong **Build Triggers**: bật **GitHub hook trigger for GITScm polling** (hoặc **Generic Webhook Trigger** lọc nhánh `refs/heads/dev` / `refs/heads/develop`).
3. Trong **Pipeline**:
   - **Definition**: `Pipeline script from SCM`
   - **SCM**: `Git`, **Branches to build**: `*/develop` (hoặc `*/dev`).
   - **Script Path**: `infra/jenkins/Jenkinsfile`

---

## 5. Quy trình vận hành hằng ngày

1. Developer mở PR vào `dev` (hoặc `develop`)
2. Reviewer duyệt và **Merge PR** vào `dev` / `develop`:
   - Webhook kích hoạt Jenkins chạy pipeline với `DEPLOY_MODE = auto (staging -> approve prod)`.
   - Nếu toàn bộ test + build Docker image **PASS** → Jenkins tự động deploy lên **Staging** (`http://127.0.0.1:8088`).
3. Bạn mở trình duyệt vào Staging để **test tay**.
4. Nếu mọi thứ ổn định:
   - Mở job đang dừng ở bước **Manual Test & Approve Production** trên Jenkins → bấm **Deploy to Prod**.
   - Jenkins sẽ dùng chính `IMAGE_TAG` đã test ở Staging để triển khai lên **Production** với secrets Production.
5. Nếu muốn chạy lại thủ công chỉ cho 1 môi trường:
   - Bấm **Build with Parameters** trên Jenkins và chọn `DEPLOY_MODE` là `ci-only`, `staging-only`, hoặc `prod-only`.
