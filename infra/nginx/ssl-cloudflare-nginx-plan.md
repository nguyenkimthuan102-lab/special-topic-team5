# Phân tích & Kế hoạch: SSL/TLS dùng Cloudflare & Nginx Cân bằng tải (Rà soát theo `develop`)

Tài liệu đối chiếu trực tiếp cấu hình hiện có trong `infra/` và code trong `backend/` trên nhánh `develop`.

---

## Phần 1 — Hiện trạng SSL/TLS & Cloudflare (Staging vs. Production)

| Hạng mục | **Staging** (`docker-compose.yml` + `docker-compose.staging.yml` + `nginx.conf`) | **Production** (`cloudflare-setup.md` + `docker-compose.prod.yml` + `nginx.prod.conf`) |
| :--- | :--- | :--- |
| **Mô hình Compose** | Chạy dạng **overlay**: `-f infra/docker-compose.yml -f infra/docker-compose.staging.yml` (`Jenkinsfile` dòng 228, 267), kế thừa service `nginx` và `frontend` từ `docker-compose.yml`. | Chạy độc lập bằng `infra/docker-compose.prod.yml` (176 dòng). |
| **Luồng truy cập** | Client → HTTP `${NGINX_HTTP_PORT:-80}:80` (`docker-compose.yml` dòng 150) → Nginx (`nginx.conf`) → `webapi:8080` / `frontend:80`. | Client → HTTPS Cloudflare Edge (Orange Cloud) → HTTPS `:443` Nginx (VPS) → HTTP nội bộ `webapi:8080` / `frontend:80`. |
| **SSL/TLS & Cert** | **Không dùng Cloudflare, không bật SSL/TLS** (chạy HTTP thuần, không mount cert). | Cloudflare mode **Full (Strict)** (`cloudflare-setup.md` dòng 25–43). Yêu cầu Origin CA cert (`brainmemo.vn`, `*.brainmemo.vn`) tại `infra/certs/origin.pem` & `origin.key`, mount `:ro` vào `/etc/nginx/certs` (`docker-compose.prod.yml` dòng 160). Nginx bật `http2 on`, `TLSv1.2`/`TLSv1.3`, tắt `ssl_session_tickets` (`nginx.prod.conf` dòng 75–90). |
| **Redirect HTTP → HTTPS** | Không redirect; giữ `X-Forwarded-Proto $scheme` (`http`). | Port 80 (`nginx.prod.conf` dòng 47–69) chỉ giữ `/nginx-health` và `/.well-known/acme-challenge/`, còn lại `301 https://$host$request_uri`. Port 443 gắn cứng `X-Forwarded-Proto https` (dòng 109, 125, 138, 152). |
| **Cổng mở & Bí mật** | `nginx` mở `${NGINX_HTTP_PORT:-80}:80`; `mysql`/`minio`/`mailpit` kế thừa port bind `127.0.0.1` từ `docker-compose.yml`. `webapi` mount `appsettings.Staging.json` (`docker-compose.staging.yml` dòng 34). | Chỉ mở `80:80` và `443:443` (`docker-compose.prod.yml` dòng 156–157); MySQL và MinIO đóng hoàn toàn với bên ngoài. `webapi` mount `appsettings.Production.json` (dòng 120). |
| **Cache, HSTS & Access** | Không có Cloudflare Cache Rules, HSTS hay Zero Trust. | • **HSTS:** `max-age=31536000; includeSubDomains; preload` (Cloudflare Edge + `nginx.prod.conf` dòng 93).<br>• **Cache Rules** (`cloudflare-setup.md` dòng 60–82): Bypass `/api/*` (Order 1); Cache `/assets/*` 30 ngày.<br>• **Zero Trust** (`cloudflare-setup.md` dòng 85–102): Cloudflare Access bảo vệ `/admin*` (OTP / Google Workspace SSO `@brainmemo.vn`). |

---

## Phần 2 — Hiện trạng Nginx (Reverse Proxy vs. Load Balancing)

**Kết luận:** Nginx hiện tại **chỉ là Reverse Proxy 1–1**, **chưa phải Load Balancer** cho nhiều instance.

1. **Chưa có cấu hình `upstream` hay replica:**
   - Cả `infra/nginx/nginx.conf` (101 dòng) và `infra/nginx/nginx.prod.conf` (155 dòng) đều **không có block `upstream { ... }`** (không có `round-robin`/`least_conn`/`ip_hash`, không có `keepalive` upstream, không có `max_fails`/`fail_timeout`). *(Lưu ý: trên `develop` không có file `nginx.staging.conf` riêng — Staging dùng chung `nginx.conf`.)*
   - Cả `docker-compose.yml`, `docker-compose.staging.yml` và `docker-compose.prod.yml` đều chỉ chạy **1 container `webapi`** và **1 container `frontend`** (không có `deploy.replicas`).
2. **Vai trò thực sự của `resolver 127.0.0.11` và biến `$webapi_upstream`:**
   - Trong `nginx.conf` (dòng 34, 58, 70, 86) và `nginx.prod.conf` (dòng 37, 101, 118, 131, 145):
     ```nginx
     resolver 127.0.0.11 valid=30s ipv6=off;
     ...
     set $webapi_upstream http://webapi:8080;
     proxy_pass $webapi_upstream;
     ```
   - Mục đích (theo comment ở `nginx.conf` dòng 33) là **tránh lỗi `host not found in upstream` khi chạy kiểm tra cú pháp `nginx -t` độc lập** trong CI (`Jenkinsfile` dòng 230) lúc container `webapi`/`frontend` chưa chạy.
   - Dù `127.0.0.11` là DNS nội bộ của Docker (có thể trả về nhiều IP nếu chạy `--scale webapi=N`), Nginx OSS vẫn cache kết quả DNS tối đa `30s`, không có active healthcheck cấp L7 và không xử lý failover/draining như một Load Balancer chuyên dụng.

---

## Phần 3 — Điểm lệch & rủi ro thực tế trong code/config hiện tại

| STT | Vấn đề / Rủi ro | Vị trí thực tế trên `develop` | Trạng thái & Hệ quả |
| :---: | :--- | :--- | :--- |
| 1 | **Mất IP thật của client làm kẹt Rate Limit (`429`)** | • `infra/nginx/nginx.prod.conf` (chưa có `set_real_ip_from` & `real_ip_header CF-Connecting-IP`)<br>• `backend/src/Host/BrainMemo.WebApi/Program.cs` (145 dòng — **chưa có** `app.UseForwardedHeaders`)<br>• `backend/src/Host/BrainMemo.WebApi/RateLimiting/RateLimitingExtensions.cs` (dòng 42–71) | **Vẫn còn.** `GetClientIpPartitionKey` đọc `httpContext.Connection.RemoteIpAddress` với ngưỡng `PermitLimit = 5` req/phút (`login`, `auth-sensitive`). Mọi request qua Nginx đều mang IP nội bộ của container `nginx` → 6 lượt đăng nhập/phút từ nhiều user khác nhau sẽ làm cả hệ thống dính `429 Too Many Requests`. |
| 2 | **Thư mục `infra/certs/` vẫn trống** | `infra/certs/.gitkeep` (chỉ có `.gitkeep`); `infra/docker-compose.prod.yml` dòng 160; `infra/nginx/nginx.prod.conf` dòng 81–82 | **Vẫn còn.** Chạy `docker-compose.prod.yml` lúc này sẽ khiến container `nginx` lỗi do thiếu `origin.pem` và `origin.key`. |
| 3 | **Nguy cơ lộ IP VPS & bypass Cloudflare** | `infra/docker-compose.prod.yml` dòng 156–157 (`"80:80"`, `"443:443"`) | **Vẫn còn.** Nếu firewall VPS không chặn port 80/443 chỉ cho dải IP Cloudflare (hoặc bật Authenticated Origin Pulls), attacker gọi thẳng IP VPS sẽ bỏ qua Cloudflare WAF và Zero Trust `/admin*`. |
| 4 | **Chưa validate `nginx.prod.conf` trong CI** | `infra/jenkins/Jenkinsfile` dòng 227–230 | **Đã sửa 1 phần:** `Jenkinsfile` đã thêm `config --quiet` cho Staging (dòng 228) và Prod (dòng 229), nhưng dòng 230 **mới chạy `nginx -t` cho `nginx.conf`**, chưa kiểm tra `nginx.prod.conf`. |
| 5 | **Thiếu `.env.prod.example` & `appsettings.Production.json.example`** | • `infra/env/` hiện chỉ có `.env.example` và `appsettings.Staging.json.example`<br>• `infra/scripts/README.md` dòng 46 vẫn tham chiếu `infra/env/.env.prod.example` | **Vẫn còn.** Hướng dẫn vận hành trong `scripts/README.md` lệch với file thực tế. |
| 6 | **Hardcode `SECRETS_DIR` đường dẫn Windows & Staging mất `/swagger`** | • `infra/docker-compose.staging.yml` dòng 6, 13, 20, 27, 34 và `infra/docker-compose.prod.yml` dòng 8, 43, 71, 110, 120 (`${SECRETS_DIR:-D:/Study/ĐA Học Máy Nâng Cao/BrainMemo-Secrets}`) <br>• `infra/env/appsettings.Staging.json.example` dòng 40–42 bật `Swagger.Enabled = true`, nhưng `infra/nginx/nginx.conf` (dòng 57–95) **không có `location /swagger`** | • Khi deploy Production lên VPS Linux, nếu quên set `SECRETS_DIR` sẽ không mount được `.env.production` và `appsettings.Production.json`.<br>• Khi truy cập Staging qua Nginx (`/swagger`), request sẽ rơi vào `location /` (`frontend:80`) thay vì `webapi:8080`. |
| 7 | **Cache header chồng chéo & block ACME thừa** | • `infra/nginx/nginx.prod.conf` dòng 60–63 (`/.well-known/acme-challenge/` trỏ `/var/www/certbot` nhưng không mount volume trong `docker-compose.prod.yml`)<br>• `nginx.prod.conf` dòng 130–141 (`expires 30d; Cache-Control "public, no-transform"`) vs. `frontend/nginx.conf` dòng 20–24 (`expires 1y; Cache-Control "public, immutable"`) | Nginx ngoài ghi đè cache 1 năm `immutable` của Vite assets xuống 30 ngày, và giữ block ACME không sử dụng khi dùng Origin CA. |
| 8 | **Chưa an toàn khi scale nhiều replica `webapi`** | • `OutboxDispatcher.cs` (dòng 19, 30, 69–108): `_dispatchLock` (`SemaphoreSlim`) và `_deliveryTracker` in-memory<br>• `EfOutboxStore.cs` (dòng 57–79): `GetUnpublishedAsync` query `PublishedAt == null` không có `FOR UPDATE SKIP LOCKED`<br>• `RateLimitingExtensions.cs`: FixedWindow lưu in-memory theo từng process | **Vẫn còn.** Scale `>= 2` replica `webapi` sẽ gây **gửi trùng Outbox event** (trùng email/notification) và nhân giới hạn rate-limit lên `N` lần theo số replica. |

---

## Phần 4 — Kế hoạch hành động đề xuất

### Nhóm A — Bắt buộc làm trước khi chạy Production (1 node)

1. **Khôi phục IP thật qua Cloudflare → Nginx → WebApi:**
   - **File cần sửa:**
     - `infra/nginx/nginx.prod.conf`: thêm danh sách `set_real_ip_from` theo dải IPv4/IPv6 của Cloudflare, `real_ip_header CF-Connecting-IP;`, `real_ip_recursive on;`.
     - `backend/src/Host/BrainMemo.WebApi/Program.cs`: cấu hình `ForwardedHeadersOptions` (tin cậy dải mạng Docker bridge nội bộ ở `KnownNetworks` / `KnownProxies`) và gọi `app.UseForwardedHeaders()` trước `app.UseRateLimiter()`.
   - **Tiêu chí kiểm tra:** Request đi qua Cloudflare / Nginx trả đúng IP client thật trong `HttpContext.Connection.RemoteIpAddress`; test 6 request liên tiếp vào endpoint `login` chỉ trả `429` cho IP đó, không ảnh hưởng IP khác.

2. **Đặt Origin CA cert, chuẩn bị secrets Linux & khóa firewall VPS:**
   - **Thao tác / File:** Lưu cert từ Cloudflare (`brainmemo.vn`, `*.brainmemo.vn`) vào `infra/certs/origin.pem` (`chmod 644`) và `infra/certs/origin.key` (`chmod 600`). Trên VPS Linux, thiết lập biến `SECRETS_DIR` trỏ tới thư mục chứa `.env.production` và `appsettings.Production.json` (hoặc đặt đường dẫn chuẩn `/opt/brainmemo/secrets` làm default). Cấu hình firewall VPS chỉ mở port `80`/`443` cho IP Cloudflare.
   - **Tiêu chí kiểm tra:** `docker compose --env-file "$SECRETS_DIR/.env.production" -f infra/docker-compose.prod.yml up -d` toàn bộ service `healthy`; `https://brainmemo.vn/health` trả `200`; truy cập thẳng `https://<IP_VPS>/health` bị chặn tại firewall.

### Nhóm B — Cần làm thêm nếu mở rộng cân bằng tải nhiều instance `webapi`

1. **Chống trùng Outbox giữa các replica:**
   - **File cần sửa:** `EfOutboxStore.cs` / `OutboxDispatcher.cs` (dùng cơ chế claim row trong transaction với `FOR UPDATE SKIP LOCKED` / distributed lock, hoặc tách Outbox thành worker riêng / chỉ bật `Outbox:Enabled=true` trên 1 instance).
   - **Tiêu chí kiểm tra:** Chạy 2 replica `webapi` cùng DB MySQL, tạo 100 Outbox event → mỗi `EventId` chỉ dispatch đúng 1 lần.

2. **Đồng bộ Rate Limiting tập trung:**
   - **File cần sửa:** `RateLimitingExtensions.cs` (chuyển sang store phân tán như Redis nếu cần giới hạn chính xác xuyên replica, hoặc bổ sung Cloudflare WAF Rate Limiting rule ở edge).
   - **Tiêu chí kiểm tra:** 6 request `login` từ cùng 1 IP phân tán sang 2 replica `webapi` vẫn bị chặn ở request thứ 6.

3. **Cấu hình Load Balancer chuẩn thay vì dựa vào DNS `30s`:**
   - **File cần sửa:** `infra/nginx/nginx.prod.conf` & `infra/docker-compose.prod.yml` (dùng `upstream` hỗ trợ dynamic discovery + passive/active healthcheck, hoặc dùng Traefik / Nginx Plus; cân nhắc tăng timeout nếu AI endpoint chạy lâu gần ngưỡng ~100s của Cloudflare).
   - **Tiêu chí kiểm tra:** Tắt đột ngột 1 replica `webapi`, traffic tiếp tục được chuyển sang replica còn lại không phát sinh lỗi `502`/`504`.

### Nhóm C — Dọn dẹp & đồng bộ CI

1. **Bổ sung template Production & định tuyến Swagger cho Staging:**
   - **File cần tạo / sửa:** Tạo `infra/env/.env.prod.example` và `infra/env/appsettings.Production.json.example` (whitelist trong `.gitignore`); thêm `location /swagger` vào `infra/nginx/nginx.conf` (hoặc tách `nginx.staging.conf` kèm `X-Robots-Tag: noindex, nofollow`) nếu muốn dùng Swagger qua Nginx ở Staging.
   - **Tiêu chí kiểm tra:** Khớp tài liệu `infra/scripts/README.md` và truy cập `/swagger/v1/swagger.json` qua Nginx Staging trả `200`.

2. **Validate `nginx.prod.conf` trong Jenkins CI & làm gọn Nginx Prod:**
   - **File cần sửa:** `infra/jenkins/Jenkinsfile` (dòng 230: chạy `nginx -t` cho `nginx.prod.conf` với cert giả lập tạm trong container test) và `infra/nginx/nginx.prod.conf` (gỡ block `/.well-known/acme-challenge/` nếu không dùng Certbot, đồng bộ rule cache `/assets/` với `frontend/nginx.conf`).
   - **Tiêu chí kiểm tra:** Stage `Infra Config & Docker Image Builds` pass kiểm tra cú pháp cho cả `nginx.conf` và `nginx.prod.conf`.
