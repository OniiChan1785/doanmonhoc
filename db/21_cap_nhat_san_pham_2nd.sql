-- Sửa tên/hãng hàng 2ND cho khớp ảnh thật của từng món (10/2026). Giá bán 2ND giữ nguyên;
-- "giá gốc" là giá hàng mới tương ứng trên phongcachxanh.vn để khách so sánh. Chạy lại nhiều lần vẫn cho cùng kết quả.
DECLARE @sp TABLE (
    [id] BIGINT PRIMARY KEY, [slug_cu] NVARCHAR(200), [slug] NVARCHAR(200), [ten] NVARCHAR(300), [thuong_hieu] NVARCHAR(100),
    [gia_goc] DECIMAL(18, 2), [mo_ta_ngan] NVARCHAR(MAX));

INSERT INTO @sp VALUES
-- Hộp ghi "AKITSU MEDIUM – Carbon Fiber Composite – 40g": bản Tenko Akitsu Medium, hàng mới 3.590.000đ.
(2, N'akitsu-2nd', N'akitsu-2nd', N'Arbiter Tenko Akitsu Medium 2ND', N'Arbiter Studio', 3590000,
 N'Bản 2ND còn hộp, vỏ carbon fiber composite chỉ khoảng 40g, size Medium, phù hợp FPS.'),
(3, N'maya-x-fnatic-2nd', N'maya-x-fnatic-2nd', N'Fnatic x Lamzu Maya X 8K 2ND', N'Lamzu', 2690000,
 N'Maya X 8K phiên bản Fnatic màu cam, còn hộp, ảnh thật, hiệu năng ổn định.'),
-- Hộp ghi "THORN 4K SPECIAL EDITION" in logo Fnatic: chuột ergonomic Fnatic x Lamzu Thorn, hàng mới 2.750.000đ.
(4, N'thorn-fnatic-2nd', N'thorn-fnatic-2nd', N'Fnatic x Lamzu Thorn 4K Special Edition 2ND', N'Lamzu', 2750000,
 N'Chuột công thái học Thorn bản Fnatic 4K, form dễ cầm, giá tốt cho hàng 2ND.'),
-- Ảnh là hộp "Razer Viper V4 Pro White Edition" (trước đây ghi nhầm V3 Pro), hàng mới 3.690.000đ.
(5, N'viper-v3-pro-2nd', N'viper-v4-pro-white-2nd', N'Razer Viper V4 Pro White Edition 2ND', N'Razer', 3690000,
 N'Viper V4 Pro bản White Edition hàng 2ND, polling 8.000Hz, phù hợp FPS thi đấu.'),
-- Hộp chuột chữ ký TenZ là của Pulsar (không phải Finalmouse), hàng mới bản Signature 3.740.000đ.
(7, N'finalmouse-tenz-2nd', N'pulsar-tenz-2nd', N'Pulsar TenZ 2ND', N'Pulsar', 3740000,
 N'Chuột chữ ký tuyển thủ TenZ của Pulsar bản 2ND, còn hộp, dành cho người thích gear sưu tầm.'),
-- Hộp ghi "ATK RS7 Air series – 75% Esports Pro Hall Effect Keyboard – 8KHz".
(8, N'rs7-air-2nd', N'rs7-air-2nd', N'ATK RS7 Air 2ND', N'ATK', NULL,
 N'Bàn phím Hall Effect 75% ATK RS7 Air bản 2ND, polling 8KHz, còn hộp.'),
-- Tranh in giống bản Oni 2.0 (hàng mới size Large 1.320.000đ).
(9, N'yuki-aim-oni-2nd', N'yuki-aim-oni-2nd', N'Yuki Aim Oni 2.0 Mousepad 2ND', N'Yuki Aim', 1320000,
 N'Lót chuột control Yuki Aim Oni 2.0 bản 2ND, phù hợp người muốn sưu tầm pad Yuki Aim với giá dễ chịu.'),
-- Ya Sheng là mẫu lót chuột speed của ESPTiger (Pioneer Talisman Ya Sheng), hàng mới 842.000đ.
(10, N'yasheng-mousepad-2nd', N'yasheng-mousepad-2nd', N'ESPTiger Ya Sheng Mousepad 2ND', N'ESPTiger', 842000,
 N'Lót chuột speed ESPTiger Ya Sheng bản 2ND, giá mềm, ảnh thật tại kho.');

UPDATE p SET
    p.[ten] = s.[ten],
    p.[slug] = s.[slug],
    p.[thuong_hieu] = s.[thuong_hieu],
    p.[gia_goc] = CASE WHEN s.[gia_goc] > p.[gia_ban] THEN s.[gia_goc] ELSE p.[gia_goc] END,
    p.[mo_ta_ngan] = s.[mo_ta_ngan],
    p.[ngay_cap_nhat] = SYSDATETIME()
FROM [dbo].[san_pham_2nd] p
JOIN @sp s ON s.[id] = p.[id] AND p.[slug] IN (s.[slug_cu], s.[slug])
WHERE p.[ten] <> s.[ten] OR p.[slug] <> s.[slug] OR ISNULL(p.[thuong_hieu], N'') <> s.[thuong_hieu]
   OR ISNULL(p.[mo_ta_ngan], N'') <> s.[mo_ta_ngan]
   OR (s.[gia_goc] > p.[gia_ban] AND ISNULL(p.[gia_goc], 0) <> s.[gia_goc]);
