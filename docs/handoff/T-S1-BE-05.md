# Handoff Note — T-S1-BE-05 (Notification Email Skeleton)

- **Task:** `T-S1-BE-05`
- **Vai trò:** BE
- **Nhánh:** `feat/T-S1-BE-05-notification-email-skeleton`
- **Base commit:** `7b8bd78e9f1e47c60fdc28a260f1f2e8c5084ab2` (`dev`)

---

## 1. Mục tiêu task

Triển khai khung module **Notification** cho Slice S1 theo đúng `THIET_KE_CSDL.md §3.4`, `FR-NTF-01`, `FR-NTF-03` và `NFR-04`:
- Khởi tạo 5 project Clean Architecture của `Notification` (`Contracts`, `Domain`, `Application`, `Infrastructure`, `Api`), tích hợp vào `BrainMemo.sln` và `BrainMemo.WebApi`.
- Xây dựng `NotificationDbContext` sở hữu độc quyền 3 bảng `ntf_announcement`, `ntf_notification`, `ntf_email_delivery` cùng EF Core migration `InitialNotification` khớp 100% `db/schema.sql`.
- Triển khai `SmtpEmailSender` (`IEmailSender`) hỗ trợ Mailpit (dev) và SMTP cấu hình ngoài (không hardcode secret).
- Triển khai 3 template email tiếng Việt (`VERIFY_EMAIL`, `RESET_PASSWORD`, `ACCOUNT_LOCKED`) và 3 event handler lắng nghe trực tiếp các event hiện có của `Identity` (`EmailVerificationRequested`, `PasswordResetRequested`, `AccountLocked`).
- Bảo đảm idempotency theo `uk_ntf_email_event_template (source_event_id, template)`, retry giới hạn (trong bộ nhớ cho email chứa token; bền vững qua DB cho `ACCOUNT_LOCKED`), và tuyệt đối không lưu/log raw token.
- Không triển khai in-app notification APIs (thuộc `T-S6-BE-02`).

---

## 2. Kiến trúc Notification module

Tuân thủ hoàn toàn `ModuleArchitectureSpec` (đã xác nhận bởi `Architecture.Tests` 13/13 PASS):

| Project | Tham chiếu dự án | Thành phần chính |
| :--- | :--- | :--- |
| `BrainMemo.Notification.Contracts` | `SharedKernel` | `NotificationContractsModule` (Notification là consumer thuần túy ở S1) |
| `BrainMemo.Notification.Domain` | `SharedKernel` | `Announcement`, `NotificationItem`, `EmailDelivery`, `AnnouncementDispatchStatus`, `NotificationType`, `EmailTemplate`, `EmailDeliveryStatus` |
| `BrainMemo.Notification.Application` | `SharedKernel`, `BuildingBlocks.Abstractions`, `Identity.Contracts`, `Notification.{Contracts,Domain}` | `NotificationOptions`, `SmtpOptions`, `IEmailDeliveryRepository`, `IEmailTemplateRenderer`, `IEmailRetryDelay`, `IAccountLockedEmailProcessor`, `EmailTemplateRenderer`, `SensitiveDataSanitizer`, `SmtpErrorClassifier`, `TokenEmailDeliveryCoordinator`, `EmailVerificationRequestedHandler`, `PasswordResetRequestedHandler`, `AccountLockedHandler`, `AccountLockedEmailRetryProcessor` |
| `BrainMemo.Notification.Infrastructure` | `SharedKernel`, `BuildingBlocks.{Abstractions,Infrastructure}`, `Identity.Contracts`, `Notification.{Contracts,Domain,Application}` | `NotificationDbContext`, `NotificationDbContextFactory`, 3 EF Configurations, `InitialNotification` migration, `EmailDeliveryRepository`, `SmtpEmailSender`, `SystemEmailRetryDelay`, `AccountLockedEmailRetryWorker`, `NotificationOptionsValidator`, `SmtpOptionsValidator`, `NotificationModule` |
| `BrainMemo.Notification.Api` | `SharedKernel`, `BuildingBlocks.Abstractions`, `Notification.{Contracts,Application}` | `NotificationApiModule` (chưa có controller ở S1) |

---

## 3. Danh sách file đã tạo và sửa

### File chỉnh sửa (`MODIFIED`)
- `backend/BrainMemo.sln` — thêm 5 project `BrainMemo.Notification.*` và 2 project test `Notification.{Unit,Integration}Tests`.
- `backend/src/Host/BrainMemo.WebApi/BrainMemo.WebApi.csproj` — tham chiếu `BrainMemo.Notification.{Api,Contracts,Infrastructure}` để `ModuleRegistry` tự nạp `NotificationModule`.
- `backend/src/Host/BrainMemo.WebApi/appsettings.json` — thêm cấu hình mặc định an toàn (không secret) cho section `"Smtp"` và `"Notification"`.

### File tạo mới (`NEW`)
- **Contracts:** `BrainMemo.Notification.Contracts.csproj`, `NotificationContractsModule.cs`
- **Domain:** `BrainMemo.Notification.Domain.csproj`, `Enums/{AnnouncementDispatchStatus,NotificationType,EmailTemplate,EmailDeliveryStatus}.cs`, `Entities/{Announcement,NotificationItem,EmailDelivery}.cs`
- **Application:** `BrainMemo.Notification.Application.csproj`, `Options/{NotificationOptions,SmtpOptions}.cs`, `Abstractions/{IEmailDeliveryRepository,IEmailServices}.cs`, `Email/{EmailDeliverySupport,EmailTemplateRenderer,TokenEmailDeliveryCoordinator,AccountLockedEmailRetryProcessor}.cs`, `EventHandlers/{EmailVerificationRequestedHandler,PasswordResetRequestedHandler,AccountLockedHandler}.cs`
- **Infrastructure:** `BrainMemo.Notification.Infrastructure.csproj`, `NotificationModule.cs`, `Persistence/{NotificationDbContext,NotificationDbContextFactory,EmailDeliveryRepository}.cs`, `Persistence/Converters/NotificationValueConverters.cs`, `Persistence/Configurations/{AnnouncementConfiguration,NotificationItemConfiguration,EmailDeliveryConfiguration}.cs`, `Migrations/20261222090400_InitialNotification.{cs,Designer.cs}`, `Migrations/NotificationDbContextModelSnapshot.cs`, `Email/{SmtpEmailSender,SystemEmailRetryDelay}.cs`, `Background/AccountLockedEmailRetryWorker.cs`, `Options/NotificationOptionsValidator.cs`
- **Api:** `BrainMemo.Notification.Api.csproj`, `NotificationApiModule.cs`
- **Tests:** `backend/tests/Notification.UnitTests/*` (3 file test, 17 unit tests), `backend/tests/Notification.IntegrationTests/*` (3 file test: 5 test chạy độc lập + 2 test yêu cầu Docker MySQL/Mailpit).
- **Docs:** `docs/handoff/T-S1-BE-05.md`

---

## 4. Database schema và migration

- `NotificationDbContext` chỉ ánh xạ đúng 3 bảng tiền tố `ntf_` khớp `db/schema.sql` (utf8mb4 / `utf8mb4_0900_ai_ci`, PK `binary(16)` UUIDv7 big-endian, `datetime(3)` UTC):
  1. `ntf_announcement` (`ix_ntf_announcement_dispatch`)
  2. `ntf_notification` (`uk_ntf_notification_event_recipient`, `ix_ntf_notification_inbox`, `ix_ntf_notification_unread`, `ix_ntf_notification_announcement`, `fk_ntf_notification_announcement`, `ck_ntf_notification_announcement`)
  3. `ntf_email_delivery` (`uk_ntf_email_event_template`, `ix_ntf_email_retry`, `ck_ntf_email_token_templates`, `ck_ntf_email_sent`)
- Migration sinh bởi `dotnet ef migrations add InitialNotification`: `20261222090400_InitialNotification.cs`.
- Không thay đổi `db/schema.sql` (đã khớp 100%).

---

## 5. Luồng xử lý từng event

Tất cả các handler đăng ký qua `IIntegrationEventHandler<TEvent>` và được `InProcessEventBus` gọi tự động sau khi `IdentityUnitOfWork` commit (`IPostCommitEventQueue`):

1. **`EmailVerificationRequested`** → `EmailVerificationRequestedHandler` → `TokenEmailDeliveryCoordinator`:
   - Kiểm tra hợp lệ `EventId`, `UserId`, `RawToken`.
   - Kiểm tra & giữ chỗ nguyên tử theo `(EventId, VERIFY_EMAIL)` trong `ntf_email_delivery`.
   - Tra cứu địa chỉ email tại thời điểm gửi qua `IIdentityContract.GetUserSummary([userId])`.
   - Render template `VERIFY_EMAIL` với link `{FrontendBaseUrl}{VerifyEmailPath}?token={Uri.EscapeDataString(rawToken)}` (HTML + plain-text).
   - Gửi qua `IEmailSender` kèm retry trong bộ nhớ (mặc định tối đa 3 lần, exponential backoff ngắn cho lỗi transient).
   - Cập nhật kết quả cuối (`SENT` hoặc `FAILED` với `next_attempt_at = NULL`).
2. **`PasswordResetRequested`** → `PasswordResetRequestedHandler` → `TokenEmailDeliveryCoordinator`:
   - Tương tự cho template `RESET_PASSWORD` với link `{FrontendBaseUrl}{ResetPasswordPath}?token=...`.
3. **`AccountLocked`** → `AccountLockedHandler`:
   - Kiểm tra & giữ chỗ nguyên tử theo `(EventId, ACCOUNT_LOCKED)`.
   - Lấy email qua `IIdentityContract.GetUserSummary` và trạng thái/lý do/thời hạn khóa qua `IIdentityContract.GetAccountStatus`.
   - Render template `ACCOUNT_LOCKED` (phân biệt `LOCKED_TEMPORARY` có `lockedUntil` vs `LOCKED_PERMANENT`).
   - Gửi ngay; nếu gặp lỗi transient và `attemptCount < PersistentMaxAttempts` (mặc định 5) → lưu `status = PENDING` và `next_attempt_at` theo exponential backoff để `AccountLockedEmailRetryWorker` quét lại; nếu vượt giới hạn hoặc lỗi vĩnh viễn → `status = FAILED`, `next_attempt_at = NULL`.

---

## 6. Luồng gửi email qua SMTP / Mailpit

- `SmtpEmailSender` sử dụng `System.Net.Mail.SmtpClient` + `MailMessage` gửi multipart (`text/plain` + `text/html` qua `AlternateView`).
- Đọc cấu hình từ section `Smtp` (`Smtp__Host`, `Smtp__Port`, `Smtp__UseSsl`, `Smtp__From`, `Smtp__FromName`, `Smtp__Username`, `Smtp__Password`, `Smtp__TimeoutSeconds` — trùng khớp biến môi trường trong `infra/docker-compose.yml` và `infra/env/.env.example`).
- Kết nối lazy khi gọi `Send(...)`: WebApi khởi động bình thường kể cả khi SMTP/Mailpit chưa chạy.

---

## 7. Cơ chế retry và idempotency

- **Idempotency:** Khóa duy nhất `uk_ntf_email_event_template (source_event_id, template)` kết hợp bước đặt chỗ `TryInsertAsync` trước khi gọi SMTP (xử lý an toàn cả lỗi trùng khóa MySQL `1062` lẫn chạy đồng thời).
- **Retry giới hạn:**
  - `VERIFY_EMAIL` / `RESET_PASSWORD`: chỉ retry **trong bộ nhớ** (`Notification:InMemoryMaxAttempts = 3`, backoff `200ms * 2^(attempt-1)`), không lưu `next_attempt_at` (domain entity `EmailDelivery.ScheduleRetry` chặn ngay bằng exception nếu gọi cho template chứa token).
  - `ACCOUNT_LOCKED`: retry **bền vững qua DB** (`Notification:PersistentMaxAttempts = 5`, backoff `60s * 2^attempt`, tối đa 1 giờ) qua `AccountLockedEmailRetryWorker` (`BackgroundService`).
- **Phân loại lỗi (`SmtpErrorClassifier`):** Chỉ retry lỗi transient (`TimeoutException`, `IOException`, `SocketException`, `SmtpStatusCode` 4xx/transient); dừng ngay với lỗi permanent (ví dụ `550 MailboxUnavailable`).

---

## 8. Biện pháp bảo mật token & bí mật (`NFR-04`)

- `RawToken` chỉ tồn tại trong bộ nhớ khi render email; không có cột token trong `ntf_email_delivery`.
- `SensitiveDataSanitizer` lọc sạch `RawToken`, bản URL-encoded và các cặp `token=/password=/secret=` khỏi `last_error` trước khi lưu DB và khỏi mọi dòng log.
- `SmtpOptions.ToString()` che mật khẩu thành `[REDACTED]`; `appsettings.json` không chứa mật khẩu thật.
- Dynamic text (`lockReason`, `lockedUntil`) được escape HTML an toàn trước khi nhúng vào thân email HTML.

---

## 9. Các lệnh chạy project

```powershell
# Khởi chạy hạ tầng dev (MySQL 8, MinIO, Mailpit)
docker compose -f infra/docker-compose.dev.yml up -d mysql minio mailpit

# Áp dụng EF Core migration Notification (khi MySQL đang chạy)
dotnet ef database update --project backend/src/Modules/Notification/BrainMemo.Notification.Infrastructure/BrainMemo.Notification.Infrastructure.csproj --startup-project backend/src/Modules/Notification/BrainMemo.Notification.Infrastructure/BrainMemo.Notification.Infrastructure.csproj --context NotificationDbContext

# Chạy WebApi
dotnet run --project backend/src/Host/BrainMemo.WebApi/BrainMemo.WebApi.csproj
# Mailpit UI: http://localhost:8025
```

---

## 10. Các lệnh chạy test

```powershell
$env:DOTNET_ROLL_FORWARD="Major"
dotnet build backend/BrainMemo.sln --no-restore -m:1 -nr:false -p:UseSharedCompilation=false
dotnet test backend/tests/Architecture.Tests/Architecture.Tests.csproj --no-build --verbosity minimal
dotnet test backend/tests/BuildingBlocks.UnitTests/BuildingBlocks.UnitTests.csproj --no-build --verbosity minimal
dotnet test backend/tests/Identity.UnitTests/Identity.UnitTests.csproj --no-build --verbosity minimal
dotnet test backend/tests/Notification.UnitTests/Notification.UnitTests.csproj --no-build --verbosity minimal
dotnet test backend/tests/Notification.IntegrationTests/Notification.IntegrationTests.csproj --no-build --filter "Category!=RequiresDocker" --verbosity minimal
dotnet test backend/tests/WebApi.Tests/WebApi.Tests.csproj --no-build --filter "FullyQualifiedName!~MinioIntegrationTests" --verbosity minimal
```

---

## 11. Kết quả test thực tế

| Test suite | Tổng | PASS | FAIL | BLOCKED |
| :--- | ---: | ---: | ---: | ---: |
| `Architecture.Tests` | 13 | 13 | 0 | 0 |
| `BuildingBlocks.UnitTests` | 69 | 69 | 0 | 0 |
| `Identity.UnitTests` | 87 | 87 | 0 | 0 |
| `Notification.UnitTests` | 17 | 17 | 0 | 0 |
| `Notification.IntegrationTests` (đầy đủ: schema, migration DDL, Host/EventBus, TCP SMTP loopback, **MySQL 8 live**, **Mailpit live**) | 7 | 7 | 0 | 0 |
| `WebApi.Tests` (non-MinIO) | 59 | 59 | 0 | 0 |
| **Tổng cộng** | **252** | **252** | **0** | **0** |

---

## 12. Vấn đề còn tồn tại & Lưu ý cho downstream (`T-S1-INT-01`, `T-S6-BE-02`)

1. **Xác minh hạ tầng Docker thật (`brainmemo-mysql-dev` + `brainmemo-mailpit-dev`):** Đã kiểm chứng thành công migration `InitialNotification` áp dụng sạch lên MySQL 8.0 thật (ràng buộc `uk_ntf_email_event_template`, `ck_ntf_email_token_templates`, `ck_ntf_email_sent`) và `SmtpEmailSender` gửi email xuất hiện trên Mailpit HTTP API (`http://127.0.0.1:8025/api/v1/messages`).
2. **Runtime local .NET 10:** Solution nhắm `net9.0`; trên máy chỉ cài .NET 10 runtime cần đặt `DOTNET_ROLL_FORWARD=Major` khi chạy `dotnet test`.
3. **Downstream `T-S6-BE-02`:** Bảng `ntf_notification` và `ntf_announcement` cùng entity/configuration/migration đã sẵn sàng; `T-S6-BE-02` chỉ cần bổ sung repository, command/query handlers và `NotificationsController` trong `BrainMemo.Notification.Api`.
