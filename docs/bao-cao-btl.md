# Báo cáo Bài tập lớn — Đề tài 12: Hệ thống phê duyệt tài liệu phân tán

> **Học phần:** Phát triển ứng dụng phân tán  
> **Repository:** `https://github.com/nguyentuynefb-beem/BaiKTHP_Phan_Tan.git`  
> **Nền tảng:** C#, .NET 10, ASP.NET Core Minimal API, PostgreSQL, RabbitMQ, SignalR, Docker Compose  
> **Phương pháp:** Cập nhật cuốn chiếu theo từng giai đoạn (11 ngày)

---

## Chương 1. Tổng quan bài toán & Yêu cầu hệ thống

### 1.1. Mô tả bài toán
Xây dựng hệ thống quản lý quy trình gửi và phê duyệt tài liệu theo kiến trúc phân tán. Khi tài liệu được gửi, phê duyệt hoặc từ chối, hệ thống phát sự kiện qua message broker để các thành phần liên quan cập nhật trạng thái và gửi thông báo thời gian thực đến đúng người dùng.

### 1.2. Kiến trúc mục tiêu
```text
Client (Console .NET 10)
   ├── REST/JSON ──► Document API (:5000) ──► PostgreSQL (document_db)
   │                        │
   │                        ▼
   │                    RabbitMQ (docapproval.events / retry / DLQ)
   │                        │
   │                        ▼
   └── SignalR ◄──── Notification Service (:5001) ──► PostgreSQL (notification_db)
```

### 1.3. Chức năng & API tối thiểu
- Hỗ trợ 4 trạng thái: `Draft`, `Submitted`, `Approved`, `Rejected`.
- Các API bắt buộc: `POST /documents`, `GET /documents`, `GET /documents/{id}`, `POST /documents/{id}/submit`, `POST /documents/{id}/approve`, `POST /documents/{id}/reject`.
- Dữ liệu tối thiểu: tài liệu, người tạo, người phê duyệt, trạng thái và lịch sử xử lý.

### 1.4. Các mở rộng được lựa chọn
1. **Retry & Dead-Letter Queue (DLQ)** trên RabbitMQ (TTL retry queue tối đa 3 lần trước khi chuyển DLQ).
2. **Idempotent Consumer** (bảng `ProcessedEvents` tại `notification_db`, ngăn gửi thông báo trùng lặp).
3. **Observability & Health Check** (Structured Logging bằng Serilog JSON, Correlation ID xuyên suốt REST → RabbitMQ → SignalR, endpoint `/health/live` và `/health/ready`).

---

## Chương 2. Quyết định thiết kế & Lựa chọn công nghệ

| Thành phần | Lựa chọn | Lý do chính |
| :--- | :--- | :--- |
| Ngôn ngữ / Nền tảng | C# / `.NET 10` (`net10.0`) | Đáp ứng yêu cầu học phần; máy phát triển đã cài sẵn SDK `10.0.401` & `10.0.403`. |
| API framework | ASP.NET Core Minimal API | Gọn nhẹ, hiệu năng cao, bám sát phong cách các bài thực hành TH03/TH04/TH05. |
| Client | Console App (`.NET 10`) | Dễ demo song song nhiều terminal (Creator / Approver), kiểm chứng nhanh luồng REST & SignalR. |
| Cơ sở dữ liệu | PostgreSQL (EF Core + Npgsql) | Nhẹ khi chạy Docker, hỗ trợ migration; tách 2 DB logic `document_db` và `notification_db`. |
| Message Broker | RabbitMQ (`RabbitMQ.Client` thuần) | Minh bạch cơ chế exchange, queue, routing key, manual ACK/NACK, retry và DLQ. |
| Realtime Push | SignalR (`/hubs/notifications`) | Áp dụng mô hình group của tài liệu TH03 để đẩy thông báo đúng người tạo/người duyệt. |
| Định danh người dùng | Header `X-User-Id` & `X-User-Role` | Giả lập nhẹ vai trò `Creator` / `Approver` để tập trung vào kiến trúc phân tán. |

---

## Chương 3. Tiến độ triển khai thực tế theo giai đoạn

### Ngày 1 (`28/12/2026`) — Khởi tạo repository, Solution .NET 10 & Shared Contracts
- **Nhánh thực hiện:** `feature/day-01-project-setup` (đã hợp nhất vào `main` làm nền tảng ban đầu).
- **Cấu trúc đã khởi tạo:**
  - `.gitignore` — loại trừ `bin/`, `obj/`, `.env`, file IDE, dữ liệu Docker/log cục bộ.
  - `.env.example` — tách mẫu biến môi trường cho PostgreSQL (`5432`), RabbitMQ (`5672`/`15672`), `DocumentApi` (`5000`), `NotificationService` (`5001`).
  - `README.md` — mô tả tổng quan đề tài, sơ đồ luồng và cấu trúc mã nguồn.
  - `BaiKTHP_Phan_Tan.sln` gồm 4 project `.NET 10` (cả 3 project dịch vụ/client đều tham chiếu `DocApproval.Contracts`):
    - `src/DocApproval.Contracts` (`classlib`)
    - `src/DocApproval.DocumentApi` (`web`)
    - `src/DocApproval.NotificationService` (`web`)
    - `src/DocApproval.Client` (`console`)
- **Hợp đồng dùng chung (`src/DocApproval.Contracts`):**
  - `DocumentStatus.cs`: enum `Draft`, `Submitted`, `Approved`, `Rejected` (tuần tự hóa dạng chuỗi JSON qua `JsonStringEnumConverter<DocumentStatus>`).
  - `HttpHeaderConstants.cs`: hằng số `X-User-Id`, `X-User-Role`, `X-Correlation-Id` và vai trò `Creator` / `Approver`.
  - `RabbitMqConstants.cs`: định nghĩa exchange (`docapproval.events`, `docapproval.retry`, `docapproval.dlx`), queue (`notification.document-events`, `notification.document-events.retry`, `notification.document-events.dlq`), routing keys (`document.submitted`, `document.approved`, `document.rejected`), `RetryDelayMilliseconds = 5000`, `MaxRetryCount = 3`.
  - `DocumentDtos.cs`: các record `CreateDocumentRequest`, `SubmitDocumentRequest`, `ApproveDocumentRequest`, `RejectDocumentRequest`, `DocumentHistoryDto`, `DocumentSummaryDto`, `DocumentDto`, `DocumentActionResponse`, `ApiError`.
  - `DocumentEvents.cs`: `DocumentStatusChangedEvent`, `NotificationMessage`, `NotificationDto`, `SignalRHubConstants` (`/hubs/notifications`, sự kiện `NotificationReceived`) và `SignalRGroups` (`user:{id}`, `document:{id}`).
- **Kết quả kiểm thử Ngày 1:**
  - `dotnet restore BaiKTHP_Phan_Tan.sln` thành công cho cả 4 project.
  - `dotnet build BaiKTHP_Phan_Tan.sln --no-restore` thành công: **`0 Warning(s)`, `0 Error(s)`**.
- **Commit liên quan:**
  - `35165e5` — `chore: initialize repository structure, gitignore and env template`
  - `3612f26` — `chore: scaffold dotnet 10 solution and four service projects`
  - `ee4c259` — `feat(contracts): add shared document status, event contracts and rabbitmq constants`

### Ngày 2 (`29/12/2026`) — Hạ tầng Docker dev, Thiết kế PostgreSQL (`document_db`) & EF Core Migration
- **Nhánh thực hiện:** `feature/day-02-database-efcore` (tách từ `develop`, chờ review/merge).
- **Hạ tầng Docker (`docker-compose.yml` & `infra/postgres/init-databases.sql`):**
  - Container `postgres` (`postgres:17-alpine`, cổng `5432`): tự tạo DB `document_db` qua biến môi trường `POSTGRES_DB` và chạy script `init-databases.sql` để tạo thêm DB riêng `notification_db` (idempotent bằng `\gexec`).
  - Container `rabbitmq` (`rabbitmq:4-management-alpine`, cổng AMQP `5672` & Management UI `15672`): gắn volume bền vững và healthcheck `rabbitmq-diagnostics -q ping`.
  - Mạng nội bộ Docker `docapproval-net` (`bridge`), toàn bộ thông số đọc từ biến môi trường (mặc định khớp `.env.example`).
- **Tích hợp EF Core + Npgsql trên `DocApproval.DocumentApi`:**
  - Cài đặt `Npgsql.EntityFrameworkCore.PostgreSQL` và `Microsoft.EntityFrameworkCore.Design` (`10.*`, phiên bản runtime `10.0.16`).
  - Thực thể miền (`src/DocApproval.DocumentApi/Domain/`):
    - `Document.cs`: `Id`, `Title`, `Content`, `Status`, `CreatedBy`, `AssignedApproverId`, `CreatedAt`, `UpdatedAt`, quan hệ 1–N `Histories`.
    - `DocumentHistory.cs`: `Id`, `DocumentId`, `Action`, `FromStatus`, `ToStatus`, `ActorId`, `ActorRole`, `Comment`, `CorrelationId`, `OccurredAt`.
  - `DocumentDbContext.cs` ánh xạ 2 bảng `documents` và `document_histories` (`Status`/`FromStatus`/`ToStatus` lưu dạng chuỗi `varchar(32)`, cascade delete khi xóa tài liệu, đánh chỉ mục `Status`, `AssignedApproverId`, `CreatedBy` và composite index `(DocumentId, OccurredAt)`).
  - `DocumentDbContextFactory.cs` hỗ trợ sinh migration design-time không cần database đang chạy.
  - Tách chuỗi kết nối vào `ConnectionStrings:DocumentDb` (`appsettings.json` để trống cho môi trường production/Docker env var, `appsettings.Development.json` dùng cấu hình local dev).
  - `Program.cs` tích hợp `ApplyMigrationsAsync` khi chạy ở môi trường `Development` (retry tối đa 5 lần với độ trễ tăng dần `attempt * 2` giây nếu PostgreSQL chưa sẵn sàng) và endpoint kiểm tra `GET /`.
- **Migration đã sinh:** `20261229122427_InitialCreate` (`Data/Migrations/`).
- **Sửa lỗi cấu hình phát hiện trong quá trình làm:** chỉnh quy tắc `.gitignore` từ `data/` sang `/data/` (cùng `/pgdata/`, `/rabbitmq_data/`) để Git trên Windows (không phân biệt hoa/thường) không bỏ qua thư mục mã nguồn `src/DocApproval.DocumentApi/Data`.
- **Kết quả kiểm thử Ngày 2:**
  - `dotnet build BaiKTHP_Phan_Tan.sln --no-restore`: thành công (**`0 Warning(s)`, `0 Error(s)`**).
  - `docker compose config --quiet`: hợp lệ (`docker-compose.yml OK`).
  - `dotnet ef migrations script --idempotent`: sinh DDL PostgreSQL hợp lệ cho bảng `documents`, `document_histories`, khóa ngoại cascade và toàn bộ chỉ mục.
  - *Lưu ý:* Tại thời điểm kiểm thử, Docker Desktop engine chưa được bật (`dockerDesktopLinuxEngine` chưa chạy) nên chưa thể khởi động container `postgres`/`rabbitmq` thực tế để áp dụng migration trực tiếp; sẽ kiểm chứng runtime ngay khi bật Docker Desktop.
- **Commit liên quan:**
  - `1a51f4b` — `chore(infra): add docker compose for postgres and rabbitmq with init script`
  - `449c4f7` — `feat(document-api): add document and history entities with ef core dbcontext`
  - `f119984` — `feat(document-api): create initial postgresql migration and startup migration`

### Ngày 3 (`30/12/2026`) — Document API: CRUD, Tra cứu, Danh tính giả lập & OpenAPI
- **Nhánh thực hiện:** `feature/day-03-document-crud-api` (xếp chồng trên `feature/day-02-database-efcore` do `origin/develop` chưa merge Ngày 2; chờ bạn merge lần lượt Ngày 2 → Ngày 3 vào `develop`).
- **Middleware & Định danh giả lập (`src/DocApproval.DocumentApi/Infrastructure/`):**
  - `CorrelationIdMiddleware.cs`: đọc header `X-Correlation-Id` từ request (hoặc tự sinh GUID dạng 32 ký tự `N`), lưu vào `HttpContext.Items`, phản hồi lại qua header `X-Correlation-Id` và mở logging scope `CorrelationId`.
  - `UserContext.cs`: đọc và xác thực header `X-User-Id` (bắt buộc) & `X-User-Role` (`Creator` hoặc `Approver`, chuẩn hóa không phân biệt hoa/thường); trả `400 Bad Request` kèm `ApiError` (`MISSING_USER_ID` / `INVALID_USER_ROLE`) và `correlationId` khi thiếu/sai.
- **Mapping & Minimal API Endpoints (`src/DocApproval.DocumentApi/Endpoints/`):**
  - `DocumentMappings.cs`: ánh xạ `Document` → `DocumentSummaryDto` / `DocumentDto` (sắp xếp `Histories` tăng dần theo `OccurredAt`).
  - `DocumentEndpoints.cs` (nhóm route `/documents`, gắn OpenAPI tags/status codes):
    - `POST /documents`: chỉ cho phép vai trò `Creator` (`403 FORBIDDEN_ROLE` nếu là `Approver`); kiểm tra `Title` (bắt buộc, ≤ 200 ký tự), `Content` (bắt buộc), `AssignedApproverId` (≤ 100 ký tự); tạo tài liệu trạng thái `Draft` kèm bản ghi `DocumentHistory` đầu tiên (`Action = "Created"`, `FromStatus = null`, `ToStatus = Draft`) và trả `201 Created`.
    - `GET /documents?status=&approverId=&createdBy=`: tra cứu danh sách dạng `DocumentSummaryDto` sắp xếp mới nhất (`UpdatedAt` giảm dần); trả `400 INVALID_STATUS_FILTER` nếu `status` không hợp lệ.
    - `GET /documents/{id:guid}`: trả chi tiết tài liệu kèm toàn bộ `Histories` (`200 OK` hoặc `404 DOCUMENT_NOT_FOUND`).
- **Cấu hình & OpenAPI:**
  - Cài đặt `Microsoft.AspNetCore.OpenApi` (`10.0.16`), đăng ký `AddOpenApi()` và ánh xạ `/openapi/v1.json` ở môi trường `Development`.
  - Bổ sung cờ cấu hình `Database:AutoMigrateOnStartup` (mặc định `true` trong `appsettings.Development.json`) để linh hoạt kiểm thử cục bộ khi chưa bật PostgreSQL.
  - Cập nhật `GET /` liệt kê các endpoint hiện có.
- **Kết quả kiểm thử Ngày 3:**
  - `dotnet build BaiKTHP_Phan_Tan.sln --no-restore`: thành công (**`0 Warning(s)`, `0 Error(s)`**).
  - Smoke-test trực tiếp `DocApproval.DocumentApi` (cổng `5099`, `--Database:AutoMigrateOnStartup=false`):
    - `GET /` → `200 OK` (tự sinh header `X-Correlation-Id`).
    - `GET /openapi/v1.json` (gửi `X-Correlation-Id: corr-test-day3`) → `200 OK`, echo đúng `corr-test-day3`, tài liệu OpenAPI `8479` bytes.
    - `POST /documents` thiếu header → `400 MISSING_USER_ID`.
    - `POST /documents` với vai trò `Approver` → `403 FORBIDDEN_ROLE`.
    - `POST /documents` tiêu đề rỗng → `400 INVALID_TITLE`.
    - `GET /documents?status=Bogus` → `400 INVALID_STATUS_FILTER`.
  - *Lưu ý:* Docker Desktop engine hiện chưa bật (`dockerDesktopLinuxEngine` chưa chạy) nên chưa kiểm thử round-trip CRUD trực tiếp trên PostgreSQL `document_db`; sẽ kiểm chứng end-to-end ngay khi bật Docker Desktop.
- **Commit liên quan:**
  - `5704902` — `feat(document-api): add simulated user context and correlation id middleware`
  - `cd90b29` — `feat(document-api): implement create, query and detail document endpoints with openapi`

### Ngày 4 (`31/12/2026`) — Document API: Quy trình phê duyệt (`submit`/`approve`/`reject`) & `IDocumentEventPublisher`
- **Nhánh thực hiện:** `feature/day-04-workflow-transitions` (xếp chồng trên `feature/day-03-document-crud-api` do `origin/develop` chưa merge Ngày 2–3; chờ bạn merge theo thứ tự Ngày 2 → Ngày 3 → Ngày 4 vào `develop`, có thể gắn tag milestone `v0.4.0` khi đưa lên `main`).
- **Ràng buộc nghiệp vụ / State Machine (`src/DocApproval.DocumentApi/Domain/DocumentWorkflowRules.cs`):**
  - `ValidateSubmit`: chỉ `Creator` (`403 FORBIDDEN_ROLE`), đúng chủ sở hữu tài liệu (`403 NOT_DOCUMENT_OWNER`), trạng thái nguồn phải là `Draft` (`409 INVALID_STATUS_TRANSITION`), bắt buộc có `AssignedApproverId` (`400 APPROVER_REQUIRED`, ≤ 100 ký tự), `Comment` ≤ 1000 ký tự.
  - `ValidateApprove`: chỉ `Approver` (`403 FORBIDDEN_ROLE`), trạng thái nguồn phải là `Submitted` (`409 INVALID_STATUS_TRANSITION`), đúng người phê duyệt được gán (`403 NOT_ASSIGNED_APPROVER`), `Comment` ≤ 1000 ký tự.
  - `ValidateReject`: tương tự `ValidateApprove` và bắt buộc `Reason` không rỗng (`400 REJECT_REASON_REQUIRED`, ≤ 1000 ký tự).
- **Lớp trừu tượng phát sự kiện (`src/DocApproval.DocumentApi/Messaging/`):**
  - `IDocumentEventPublisher.cs`: giao diện `PublishStatusChangedAsync(DocumentStatusChangedEvent, CancellationToken)` trả `EventPublishResult(Published, Warning)`.
  - `LoggingDocumentEventPublisher.cs`: bản cài đặt tạm (placeholder trước khi gắn RabbitMQ ở Ngày 5), ghi log cấu trúc sự kiện và trả `Published = false` kèm cảnh báo rõ ràng.
- **Endpoints chuyển trạng thái (`src/DocApproval.DocumentApi/Endpoints/DocumentEndpoints.cs`):**
  - `POST /documents/{id:guid}/submit` (`Draft` → `Submitted`), `POST /documents/{id:guid}/approve` (`Submitted` → `Approved`), `POST /documents/{id:guid}/reject` (`Submitted` → `Rejected`).
  - Mỗi thao tác chạy trong **database transaction** nguyên tử (`BeginTransactionAsync` → cập nhật `Document` + thêm `DocumentHistory` → `SaveChangesAsync` → `CommitAsync`).
  - Sau khi commit mới tạo `DocumentStatusChangedEvent` (`EventType` tương ứng `document.submitted`/`document.approved`/`document.rejected`) và gọi `IDocumentEventPublisher`.
  - Hỗ trợ body JSON tùy chọn qua `ReadOptionalJsonAsync<T>` (cho phép gọi `POST .../submit` và `POST .../approve` không cần body).
  - Phản hồi `200 OK` bằng `DocumentActionResponse(Document, EventPublished, EventWarning, CorrelationId)`.
- **Sửa lỗi phát hiện khi kiểm thử:** gỡ `.Accepts<T>(...)` khỏi 3 route chuyển trạng thái vì ASP.NET Core Minimal API ép header `Content-Type: application/json` ở tầng routing, gây lỗi `415 Unsupported Media Type` khi client gửi `POST /submit` hoặc `POST /approve` không body.
- **Kết quả kiểm thử Ngày 4:**
  - `dotnet build BaiKTHP_Phan_Tan.sln --no-restore`: thành công (**`0 Warning(s)`, `0 Error(s)`**).
  - Smoke-test trực tiếp `DocApproval.DocumentApi` (cổng `5098`, `--Database:AutoMigrateOnStartup=false`):
    - `GET /` → `200 OK` (hiển thị đủ 6 endpoint bắt buộc).
    - `GET /openapi/v1.json` → `200 OK`, đủ 6 path (`/documents`, `/documents/{id}`, `/submit`, `/approve`, `/reject`).
    - `POST /documents/{id}/submit` (không body, không header) → `400 MISSING_USER_ID` (đã hết lỗi `415`).
    - `POST /documents/{id}/approve` (không body, không header) → `400 MISSING_USER_ID`.
    - `POST /documents/{id}/approve` (JSON lỗi) → `400 INVALID_JSON`.
    - `POST /documents/{id}/reject` (thiếu header) → `400 MISSING_USER_ID`.
  - *Lưu ý:* Docker Desktop engine hiện chưa bật (`dockerDesktopLinuxEngine` chưa chạy) nên chưa thể kiểm thử full luồng transaction PostgreSQL trực tiếp.
- **Commit liên quan:**
  - `1068053` — `feat(document-api): add state transition guards and workflow domain validation`
  - `8750a9f` — `chore(document-api): introduce IDocumentEventPublisher abstraction`
  - `596d82c` — `feat(document-api): implement submit, approve and reject endpoints with atomic history`

### Ngày 5 (`01/01/2027`) — Tích hợp RabbitMQ Publisher & Topology bền vững trên Document API
- **Nhánh thực hiện:** `feature/day-05-rabbitmq-publisher` (xếp chồng trên `feature/day-04-workflow-transitions` do `origin/develop` chưa merge Ngày 2–4; chờ bạn merge lần lượt Ngày 2 → 3 → 4 → 5 vào `develop`).
- **Cập nhật contract (`src/DocApproval.Contracts/RabbitMqConstants.cs`):**
  - Bổ sung `RetryReturnRoutingKey = "document.retry"` để retry queue dead-letter quay ngược lại topic exchange `docapproval.events` và khớp pattern `document.*`.
- **Cấu hình & Quản lý kết nối (`RabbitMq.Client` `7.3.1`):**
  - `RabbitMqOptions.cs`: tách cấu hình `RabbitMq` (`Host`, `Port`, `UserName`, `Password`, `VirtualHost`, `ClientProvidedName`, `ConnectionTimeoutSeconds = 5`) khỏi mã nguồn (`appsettings.json` để trống `Host` cho env var Docker, `appsettings.Development.json` trỏ `localhost:5672`).
  - `RabbitMqConnectionManager.cs` (`Singleton`, `IAsyncDisposable`):
    - Kết nối lazy an toàn đa luồng bằng `SemaphoreSlim(1, 1)`, bật `AutomaticRecoveryEnabled = true` và `TopologyRecoveryEnabled = true` (`NetworkRecoveryInterval = 5s`).
    - Tự động khai báo topology **durable** qua `DeclareTopologyAsync`:
      - Exchanges: `docapproval.events` (`topic`), `docapproval.retry` (`direct`), `docapproval.dlx` (`direct`).
      - Queue chính `notification.document-events` (bind `document.*`, DLX → `docapproval.dlx` / `notification.dlq`).
      - Retry queue `notification.document-events.retry` (bind `notification.retry`, `x-message-ttl = 5000ms`, DLX quay lại `docapproval.events` / `document.retry`).
      - Dead-letter queue `notification.document-events.dlq` (bind `notification.dlq`).
    - Hỗ trợ `CanConnectAsync` (phục vụ Health Check Ngày 9) và `InvalidateConnectionAsync` để tái kết nối sạch khi broker lỗi.
- **Publisher & suy giảm nhẹ nhàng (`RabbitMqDocumentEventPublisher.cs`):**
  - Thay thế `LoggingDocumentEventPublisher` trong `Program.cs` bằng `RabbitMqDocumentEventPublisher` (Singleton).
  - Tuần tự hóa `DocumentStatusChangedEvent` (UTF-8 JSON), gắn `Persistent = true`, `MessageId = EventId`, `CorrelationId`, `Type = EventType`, `Timestamp`, header `x-correlation-id` và `x-retry-count = 0`.
  - Bọc trong `try/catch`: nếu RabbitMQ tạm ngừng hoặc timeout (5s), **không crash** và **không rollback transaction PostgreSQL đã commit**; ghi log cảnh báo và trả `EventPublishResult(Published: false, Warning: ...)`.
- **Kết quả kiểm thử Ngày 5:**
  - `dotnet build BaiKTHP_Phan_Tan.sln --no-restore`: thành công (**`0 Warning(s)`, `0 Error(s)`**).
  - Smoke-test trực tiếp `DocApproval.DocumentApi` (cổng `5097`, `--Database:AutoMigrateOnStartup=false`): khởi động thành công dù RabbitMQ chưa chạy (nhờ lazy connection), `GET /` trả `200 OK` hiển thị đúng cấu hình RabbitMQ (`localhost:5672`, exchange `docapproval.events`).
  - *Lưu ý:* Docker Desktop engine vẫn chưa bật (`dockerDesktopLinuxEngine` chưa chạy) nên chưa thể kiểm tra message thực tế trên RabbitMQ Management UI (`:15672`).
- **Commit liên quan:**
  - `dcb7dca` — `feat(contracts): add RetryReturnRoutingKey constant for retry queue dead-lettering`
  - `a1a37fc` — `feat(document-api): add rabbitmq connection manager and durable topology declaration`
  - `3256268` — `feat(document-api): publish DocumentStatusChangedEvent with graceful degradation`

#### Rà soát & khắc phục sau Ngày 5 (`feature/day-05-audit-fixes`)
- **Đồng bộ cổng chạy local (`launchSettings.json`):** `DocApproval.DocumentApi` → `http://localhost:5000`, `DocApproval.NotificationService` → `http://localhost:5001` (khớp `.env.example` và `README.md`).
- **Bảo vệ độ dài header khớp `varchar(100)` của DB:**
  - `UserContext.cs`: từ chối `X-User-Id` dài quá `100` ký tự (`400 INVALID_USER_ID`).
  - `CorrelationIdMiddleware.cs`: cắt an toàn `X-Correlation-Id` tối đa `100` ký tự.
- **Đồng nhất lọc không phân biệt hoa/thường & chuẩn lỗi JSON:**
  - `GET /documents?approverId=&createdBy=` chuẩn hóa `ToLower()` để khớp cách so sánh `OrdinalIgnoreCase` trong `DocumentWorkflowRules`.
  - `POST /documents` dùng `ReadOptionalJsonAsync<CreateDocumentRequest>` trả đồng nhất `ApiError` (`400 INVALID_JSON` / `400 EMPTY_REQUEST_BODY`) kèm `correlationId`.
- **Dọn mã nguồn & khóa topology RabbitMQ:**
  - Xóa `LoggingDocumentEventPublisher.cs` (placeholder cũ không còn đăng ký trong DI).
  - Thay chuỗi cứng `"docapproval.events"` trong `Program.cs` bằng `RabbitMqConstants.EventsExchange`.
  - Khóa `_topologyDeclared` trong `_connectionLock` ở `RabbitMqConnectionManager` (tránh khai báo trùng khi có request đồng thời lúc khởi động) và tách lỗi `JsonException` ra ngoài khối `InvalidateConnectionAsync()` ở `RabbitMqDocumentEventPublisher`.
- **Kết quả kiểm thử:**
  - `dotnet build BaiKTHP_Phan_Tan.sln --no-restore`: **`0 Warning(s)`, `0 Error(s)`**.
  - Smoke-test cổng `5095`: `X-Correlation-Id` dài `150` → echo `100` ký tự; `X-User-Id` dài `101` → `400 INVALID_USER_ID`; JSON lỗi → `400 INVALID_JSON`; body rỗng → `400 EMPTY_REQUEST_BODY`.
- **Commit:** `6cfb971` — `fix: align launchSettings ports, header bounds, query casing and rabbitmq topology lock`

### Ngày 6 (`02/01/2027`) — Notification Service: Database riêng (`notification_db`), Consumer & Idempotent Consumer
- **Nhánh thực hiện:** `feature/day-06-notification-consumer` (xếp chồng trên `feature/day-05-audit-fixes`).
- **Tích hợp gói NuGet trên `DocApproval.NotificationService`:** `Npgsql.EntityFrameworkCore.PostgreSQL` (`10.*`), `Microsoft.EntityFrameworkCore.Design` (`10.*`), `RabbitMQ.Client` (`7.*`), `Microsoft.AspNetCore.OpenApi` (`10.*`).
- **Cơ sở dữ liệu riêng (`notification_db`):**
  - `NotificationRecord.cs` → bảng `notifications` (`NewStatus` lưu dạng `varchar(32)`, index `(RecipientId, CreatedAt)`, `(DocumentId, CreatedAt)` và `EventId`).
  - `ProcessedEvent.cs` → bảng `processed_events` (`EventId` làm **Primary Key** để chống xử lý trùng lặp ở tầng DB).
  - `NotificationDbContext.cs`, `NotificationDbContextFactory.cs`, và migration `20270102025538_InitialCreate` (`Data/Migrations/`).
  - Tách cấu hình `ConnectionStrings:NotificationDb`, `RabbitMq`, `Database:AutoMigrateOnStartup`, `Consumer:Enabled` trong `appsettings.json` / `appsettings.Development.json`.
- **Consumer & Idempotent Consumer (`src/DocApproval.NotificationService/Messaging/`):**
  - `RabbitMqTopology.cs`: tự khai báo lại cùng topology durable (`docapproval.events`, `docapproval.retry`, `docapproval.dlx`, main queue, retry queue TTL `5000ms`, DLQ) để `NotificationService` vẫn chạy an toàn ngay cả khi khởi động trước `DocumentApi`.
  - `NotificationProcessor.cs`: xử lý trong **DB transaction**:
    1. Kiểm tra `ProcessedEvents` theo `EventId`; nếu đã tồn tại → bỏ qua và trả `IsDuplicate = true`.
    2. Tạo thông báo cho cả `CreatedBy` và `AssignedApproverId` (khử trùng lặp không phân biệt hoa/thường), ghi cùng lúc `ProcessedEvent` và `NotificationRecord`.
    3. Bắt race-condition vi phạm khóa chính PostgreSQL (`SqlState == 23505` / `PostgresErrorCodes.UniqueViolation`) → rollback và coi là bản sao hợp lệ.
    4. Sau khi commit mới gọi `INotificationDispatcher` (tạm dùng `LoggingNotificationDispatcher`, sẵn sàng thay bằng SignalR `IHubContext<NotificationHub>` ở Ngày 7).
  - `DocumentEventConsumerService.cs` (`BackgroundService`):
    - Dùng `manual ACK` (`autoAck: false`), `BasicQos` (`PrefetchCount = 10`), vòng lặp tự reconnect mỗi `5s` khi broker tạm dừng (không làm crash web host).
    - Poison message / JSON lỗi → `BasicNack(..., requeue: false)` để đẩy vào DLQ. *(Ngày 9 sẽ nâng cấp nhánh lỗi tạm thời sang Retry Queue TTL với `x-retry-count` tối đa 3 lần.)*
- **REST Endpoint & OpenAPI (`NotificationEndpoints.cs`, `Program.cs`):**
  - `GET /notifications?userId=&documentId=&limit=` (lọc không phân biệt hoa/thường, giới hạn `1..200`, mặc định `50`; trả `400 INVALID_DOCUMENT_ID` nếu `documentId` không phải GUID).
  - `GET /` và `/openapi/v1.json` (ở `Development`).
- **Kết quả kiểm thử Ngày 6:**
  - `dotnet build BaiKTHP_Phan_Tan.sln --no-restore`: thành công (**`0 Warning(s)`, `0 Error(s)`**).
  - `dotnet ef migrations script --idempotent`: sinh DDL PostgreSQL hợp lệ cho `notifications`, `processed_events` (`PK_processed_events`), và 3 chỉ mục.
  - Smoke-test trực tiếp `DocApproval.NotificationService` (cổng `5094`, `--Database:AutoMigrateOnStartup=false`, `Consumer:Enabled=true`):
    - Web host hoạt động bình thường dù RabbitMQ chưa chạy (`GET /` → `200 OK`, queue `notification.document-events`).
    - `GET /openapi/v1.json` → `200 OK` (`/`, `/notifications`).
    - `GET /notifications?documentId=not-a-guid` → `400 INVALID_DOCUMENT_ID`.
  - *Lưu ý:* Docker Desktop chưa bật nên chưa test consume message & chống trùng thực tế trên container PostgreSQL/RabbitMQ.
- **Commit liên quan:**
  - `b6fdf02` — `feat(notification-service): add notification dbcontext, entities and migration`
  - `acdaf41` — `feat(notification-service): implement resilient rabbitmq consumer with idempotency`
  - `328e06b` — `feat(notification-service): expose GET /notifications query endpoint and openapi`

*(Các mục Ngày 7 → Ngày 11 sẽ được cập nhật cuốn chiếu khi từng giai đoạn hoàn tất.)*

---

## Chương 4. Kiểm thử & Đánh giá chịu lỗi
*(Sẽ bổ sung từ Ngày 9–10 sau khi hoàn tất Retry/DLQ, Docker Compose và 4 kịch bản kiểm thử chịu lỗi.)*

## Chương 5. Hướng dẫn triển khai & Kết luận
*(Sẽ hoàn thiện ở Ngày 11.)*
