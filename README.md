# BaiKTHP_Phan_Tan — Hệ thống phê duyệt tài liệu phân tán (Đề tài 12)

Hệ thống quản lý quy trình gửi và phê duyệt tài liệu theo kiến trúc phân tán trên nền tảng **.NET 10**, **PostgreSQL**, **RabbitMQ**, **SignalR** và **Docker Compose**.

## Kiến trúc tổng thể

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

## Cấu trúc dự án

- `src/DocApproval.Contracts` — DTOs, enum trạng thái, event contracts và hằng số RabbitMQ/HTTP dùng chung.
- `src/DocApproval.DocumentApi` — ASP.NET Core Minimal API quản lý tài liệu, lịch sử xử lý và phát sự kiện.
- `src/DocApproval.NotificationService` — Worker tiêu thụ RabbitMQ, đảm bảo idempotent, lưu thông báo và đẩy realtime qua SignalR.
- `src/DocApproval.Client` — Console App hỗ trợ tương tác và demo tự động.

## Trạng thái triển khai

Đang thực hiện theo lộ trình 11 ngày (Git Flow: `main` ← `develop` ← `feature/day-XX-...`).
- [x] Ngày 1: Khởi tạo repository, solution .NET 10, shared contracts và Git Flow.
- [x] Ngày 2: Hạ tầng Docker dev (PostgreSQL + RabbitMQ), EF Core entities/DbContext và migration `InitialCreate` cho `document_db`.
- [x] Ngày 3: Document API CRUD & tra cứu (`POST /documents`, `GET /documents`, `GET /documents/{id}`), header giả lập `X-User-Id`/`X-User-Role`, `CorrelationIdMiddleware` và OpenAPI.
- [x] Ngày 4: Quy trình phê duyệt (`submit`, `approve`, `reject`), state machine guard, transaction lịch sử nguyên tử và `IDocumentEventPublisher`.
- [x] Ngày 5: Tích hợp `RabbitMQ.Client` `7.3.1`, topology bền vững (`docapproval.events`, retry TTL 5s, DLQ) và suy giảm nhẹ nhàng khi broker tạm dừng.
- [x] Ngày 6: `NotificationService` với `notification_db` riêng (`notifications`, `processed_events`), RabbitMQ consumer resilient (manual ACK, auto-reconnect), Idempotent Consumer và `GET /notifications`.
