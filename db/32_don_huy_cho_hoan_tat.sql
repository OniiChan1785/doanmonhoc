-- Đơn đã hủy nhưng CHƯA trả xong kho / lượt mã giảm giá / bản ghi thanh toán ở các service khác.
-- Cờ được bật trong CÙNG câu UPDATE hủy đơn, chỉ tắt khi cả 3 service đã xác nhận. Service nào tắt đúng lúc hủy thì
-- tác vụ nền CancelCleanupService của OrderService gọi lại sau, thay vì chỉ ghi log rồi mất luôn số hàng đó.
-- Cờ cũng dùng cho đơn đã giao (ghi đã thu tiền) và đơn đã hoàn tiền (trả kho, ghi hoàn tiền); tên cột giữ nguyên.
-- Đơn hủy từ trước có cờ = 0 (không tự trả lại kho cho đơn cũ). Chạy lại không thay đổi gì.
IF OBJECT_ID(N'dbo.don_hangs', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.don_hangs', N'cho_hoan_tat_huy') IS NULL
    ALTER TABLE dbo.don_hangs ADD [cho_hoan_tat_huy] bit NOT NULL
        CONSTRAINT [DF_don_hangs_cho_hoan_tat_huy] DEFAULT (0);
GO
