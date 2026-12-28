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

*(Các mục Ngày 2 → Ngày 11 sẽ được cập nhật cuốn chiếu khi từng giai đoạn hoàn tất.)*

---

## Chương 4. Kiểm thử & Đánh giá chịu lỗi
*(Sẽ bổ sung từ Ngày 9–10 sau khi hoàn tất Retry/DLQ, Docker Compose và 4 kịch bản kiểm thử chịu lỗi.)*

## Chương 5. Hướng dẫn triển khai & Kết luận
*(Sẽ hoàn thiện ở Ngày 11.)*
