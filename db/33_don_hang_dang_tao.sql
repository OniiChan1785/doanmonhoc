-- Sổ các lần đặt hàng ĐANG LÀM DỞ của OrderService.
-- Đặt hàng phải giữ lượt mã (CartService) và giữ kho (CatalogService) TRƯỚC khi có dòng đơn. OrderService tắt đúng khoảng đó
-- thì hàng bị giữ mà không có đơn nào để biết đường trả. Vì vậy ghi 1 dòng vào đây trước khi giữ, và xóa dòng đó trong CÙNG
-- transaction với việc tạo đơn. Dòng nào còn sót lại nghĩa là đơn không thành: CancelCleanupService trả kho, trả lượt mã
-- rồi mới xóa dòng.
-- Chỉ tạo ở database có bảng don_hangs. Chạy lại không thay đổi gì.
IF OBJECT_ID(N'dbo.don_hangs', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.don_hang_dang_tao', N'U') IS NULL
    CREATE TABLE dbo.don_hang_dang_tao (
        ma_don_hang nvarchar(50)  NOT NULL CONSTRAINT PK_don_hang_dang_tao PRIMARY KEY,
        hang_da_giu nvarchar(max) NOT NULL, -- JSON: sản phẩm, màu, số lượng cần trả nếu đơn không thành
        trang_thai  nvarchar(20)  NOT NULL
            CONSTRAINT CK_don_hang_dang_tao_trang_thai CHECK (trang_thai IN (N'dang_tao', N'can_tra')),
        created_at  datetime2     NOT NULL
    );
GO
