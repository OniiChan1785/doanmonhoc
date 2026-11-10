-- Chuẩn hóa thông tin 40 sản phẩm theo đúng ảnh của từng sản phẩm, đối chiếu tên + giá bán với phongcachxanh.vn (10/2026).
-- Trước đây nhiều sản phẩm bị lệch: ảnh Finalmouse Frostlord nhưng tên "Incott Frostlord", ảnh Logitech G PRO X2 Superstrike
-- nhưng tên "Fantech Superstrike" giá 890.000đ, ảnh Razer Huntsman V3 Pro TKL nhưng tên "Huntsman Mini"...
-- Sản phẩm có nhiều phiên bản (size, switch, màu) lấy giá của đúng phiên bản trong ảnh, hoặc giá "Từ ..." (bản rẻ nhất).
-- Sản phẩm đang bật "Giảm giá" giữ nguyên % giảm cũ: giá gốc được tính lại theo giá bán mới. Script chạy lại nhiều lần vẫn cho cùng kết quả.

-- 1) Thương hiệu: sửa các hãng bị đặt sai, gộp các "hãng" thực ra là tên mẫu (LUCE, MADE, PCMK, Xpunk...) về hãng thật.
UPDATE [dbo].[thuong_hieu] SET [ten] = N'Arbiter Studio',     [slug] = N'arbiter-studio'     WHERE [id] = 1  AND [slug] IN (N'arc', N'arbiter-studio');
UPDATE [dbo].[thuong_hieu] SET [ten] = N'MelGeek',            [slug] = N'melgeek'            WHERE [id] = 2  AND [slug] IN (N'akko', N'melgeek');
UPDATE [dbo].[thuong_hieu] SET [ten] = N'Logitech',           [slug] = N'logitech'           WHERE [id] = 15 AND [slug] IN (N'fantech', N'logitech');
UPDATE [dbo].[thuong_hieu] SET [ten] = N'Scyrox',             [slug] = N'scyrox'             WHERE [id] = 16 AND [slug] IN (N'sycrox', N'scyrox');
UPDATE [dbo].[thuong_hieu] SET [ten] = N'Lethal Gaming Gear', [slug] = N'lethal-gaming-gear' WHERE [id] = 20 AND [slug] IN (N'x-raypad', N'lethal-gaming-gear');

-- 2) Tên, hãng, giá, mô tả của từng sản phẩm (khớp theo id + slug để không sửa nhầm dòng).
DECLARE @sp TABLE (
    [id] BIGINT PRIMARY KEY, [slug_cu] NVARCHAR(200), [slug] NVARCHAR(200), [ten] NVARCHAR(300), [thuong_hieu_id] BIGINT,
    [gia] DECIMAL(18, 2), [mo_ta_ngan] NVARCHAR(MAX), [mo_ta_day_du] NVARCHAR(MAX));

INSERT INTO @sp VALUES
(1, N'arc65', N'arc65', N'Bàn phím HE Arbiter Neo Shibuya ARC 65', 1, 4395000,
 N'Bàn phím Hall Effect layout 65% của Arbiter Studio, keycap chủ đề Neo Shibuya, switch từ tính Gateron Jade Air và polling 8K thật.',
 N'ARC 65 thuộc dòng ARC Series của Arbiter Studio. Switch từ tính Gateron Jade Air cho phép chỉnh điểm nhận phím rất mịn (từ 0.001mm), hỗ trợ Rapid Trigger, DKS, Mod-Tap và Toggle. Tần số phản hồi 8.000Hz giúp thao tác gần như tức thì. Khung nhôm CNC hoàn thiện vân giả đá kết hợp plate sợi carbon cho cảm giác gõ chắc mà vẫn nảy.'),
(2, N'centauri', N'centauri', N'Bàn phím HE MelGeek Centauri 80', 2, 9990000,
 N'Bàn phím Hall Effect flagship layout 80% của MelGeek, tích hợp màn hình OLED cảm ứng, switch từ tính Flip King và polling 8K.',
 N'Centauri là dòng cao cấp nhất của MelGeek: vỏ hợp kim nhôm, kết cấu gasket mount, switch từ tính Flip King of Magnetic White hỗ trợ chỉnh hành trình và Rapid Trigger. Màn hình OLED cảm ứng ngay trên bàn phím giúp đổi profile và xem trạng thái nhanh. Kiến trúc nhiều vi điều khiển (multi-MCU) giữ độ trễ thấp, hợp cả chơi game lẫn làm việc sáng tạo. Giá hiển thị là bản Centauri 80 như trong ảnh.'),
(3, N'huntsman-niko', N'huntsman-niko', N'Bàn phím Razer Huntsman V3 Pro TKL 8KHz NiKo Edition', 3, 6890000,
 N'Phiên bản chữ ký tuyển thủ CS2 NiKo của Razer Huntsman V3 Pro TKL: switch quang analog Gen-2, Snap Tap và polling 8.000Hz.',
 N'Bàn phím layout tenkeyless (không có cụm phím số) dùng switch Razer Analog Optical Gen-2, cho phép chỉnh điểm nhận phím và dùng Rapid Trigger. Tính năng Snap Tap ưu tiên phím bấm sau cùng khi đổi hướng A/D, kết hợp HyperPolling 8.000Hz thật. Bản NiKo Edition có họa tiết và chữ ký riêng, đi kèm kê tay cùng chủ đề.'),
(4, N'luce60', N'luce60', N'Bàn phím cơ Filco Majestouch LUCE60 (Layout 60%)', 6, 3256000,
 N'Bàn phím cơ 60% của Filco, switch Cherry MX2A RGB (Red hoặc Speed Silver) thay nóng được, LED RGB.',
 N'Majestouch LUCE60 là mẫu 60% gọn nhẹ của Filco, dùng switch Cherry MX2A thế hệ mới hỗ trợ hot-swap. Kích thước 302 × 120 × 35 mm, nặng khoảng 665g (đã gồm switch), kết nối USB-C có dây. Gán macro qua phần mềm FILCO Luce Assist, kèm dụng cụ nhổ switch.'),
(5, N'made68-ultra-v2', N'made68-ultra-v2', N'Bàn phím HE MelGeek MADE68 Ultra V2', 2, 5890000,
 N'Bàn phím Hall Effect 68 phím của MelGeek, vỏ nhôm, switch từ tính Flip King, Rapid Trigger và polling 8.000Hz.',
 N'MADE68 Ultra V2 giữ layout 65% gọn gàng, vỏ nhôm kết hợp đệm silicone giảm rung khi gõ. Switch từ tính Flip King chỉnh được điểm nhận phím từ 0,1 đến 3,4mm; Rapid Trigger kích hoạt và ngắt theo chuyển động phím; polling tối đa 8.000Hz. Đèn RGB tùy biến, có hai màu Night Purple và Frost White.'),
(6, N'majestouch', N'filco-xacro-m10sp', N'Bàn phím cơ tách đôi Filco Majestouch Xacro M10SP', 6, 3960000,
 N'Bàn phím cơ tách đôi layout 70% của Filco, thiết kế công thái học, switch Cherry MX, hỗ trợ 4 layer macro.',
 N'Majestouch Xacro M10SP chia thành hai nửa nối với nhau bằng cáp USB-C, giúp đặt tay đúng độ rộng vai để đỡ mỏi cổ tay. Hỗ trợ nhiều kiểu kê nâng và dựng lều (tenting), 4 layer để gán macro hoặc đổi keymap, PCB có đệm tiêu âm. Có các tùy chọn switch Cherry MX Blue / Brown / Red / Silent; giá hiển thị là bản switch thường.'),
(7, N'pcmk', N'pcmk', N'Bàn phím HE Pulsar PCMK 3 HE TKL', 17, 4970000,
 N'Bàn phím Hall Effect 87 phím của Pulsar, True 8K polling, Rapid Trigger, chỉnh điểm nhận phím 0,01–4mm.',
 N'PCMK 3 HE TKL dùng switch từ tính Hall Effect, tốc độ quét 35K và polling 8.000Hz, độ trễ khoảng 0,1ms. PCB 6 lớp, hệ thống nhiều MCU, plate nhôm, thân trong suốt và keycap PBT double-shot. Tùy chỉnh qua phần mềm web, lưu được 3 profile, cáp USB-C tháo rời. Phiên bản trong ảnh là màu White.'),
(8, N'realforce-r4', N'realforce-r4', N'Bàn phím Realforce R4 Tenkeyless (Topre 45g)', 8, 6290000,
 N'Bàn phím switch điện dung Topre 45g sản xuất tại Nhật, layout tenkeyless, kết nối Bluetooth và USB-C, chỉnh điểm nhận phím APC.',
 N'Realforce R4 dùng switch Topre điện dung êm, bền và giảm ồn. Công nghệ APC cho phép chỉnh điểm nhận phím từ 0,8 đến 3,0mm; cảm biến tiệm cận tự đánh thức bàn phím khi tay đưa lại gần. Kết nối hybrid Bluetooth (tối đa 4 thiết bị) và USB-C, có chế độ giả lập chuột bằng phím.'),
(9, N'wooting', N'wooting', N'Bàn phím HE Wooting 60HE V2 (Vỏ nhựa)', 9, 6890000,
 N'Bàn phím analog Hall Effect 60% thế hệ 2 của Wooting, polling 8.000Hz thật, bản vỏ nhựa.',
 N'Wooting 60HE V2 là bản nâng cấp của mẫu bàn phím analog quen thuộc trong giới Esports: polling 8.000Hz thật, Rapid Trigger và chỉnh điểm nhận phím cho từng phím qua phần mềm Wootility. Bản vỏ nhựa nhẹ, có tùy chọn phím cách liền hoặc tách đôi. Bảo hành chính hãng 2 + 2 năm.'),
(10, N'xpunk', N'xpunk', N'Bàn phím HE Scyrox Xpunk (63 phím)', 16, 3086000,
 N'Bàn phím Hall Effect 63 phím của Scyrox, switch từ tính Gateron Jade Gaming, Rapid Trigger 0,01mm và polling 8K.',
 N'Scyrox Xpunk có layout 63 phím nhỏ gọn kèm cụm mũi tên, khung nhôm CNC chống xước. Switch từ tính Gateron Jade Gaming hỗ trợ Rapid Trigger 0,01mm và zero deadzone, polling 8.000Hz với tốc độ quét 64K. Cài đặt qua phần mềm web S-Center, có LED nền và LED viền. Giá hiển thị là bản màu Pink như trong ảnh.'),
(11, N'akitsu', N'akitsu', N'Chuột không dây Vancer x Arbiter Akitsu', 1, 4180000,
 N'Chuột không dây siêu nhẹ vỏ sợi carbon composite do Arbiter Studio hợp tác cùng Vancer, đi kèm dongle 8K.',
 N'Akitsu được Arbiter Studio và Vancer cùng phát triển. Vỏ làm từ sợi carbon composite khoét lỗ lục giác, vừa giảm trọng lượng vừa giữ được độ cứng và độ bền. Kết nối không dây qua dongle 8.000Hz cho độ trễ rất thấp. Sản xuất số lượng giới hạn.'),
(12, N'beast-x-max', N'beast-x-max', N'Chuột không dây WLmouse Beast X Max (8K)', 11, 3750000,
 N'Chuột không dây khung magnesium của WLmouse, cảm biến PAW3950 HS, polling tới 8.000Hz, switch quang Omron.',
 N'Beast X Max là bản kích thước lớn của dòng Beast X, khung hợp kim magnesium khoét rỗng vừa nhẹ vừa cứng. Bên trong dùng MCU Nordic 52840, cảm biến PAW3950 HS, polling điều chỉnh từ 125 đến 8.000Hz. Switch chính Omron Optical, nút hông Omron, encoder TTC chống bụi. Bản trong ảnh phối màu Blue & Orange.'),
(13, N'finalmouse-ulx', N'finalmouse-ulx', N'Chuột không dây Finalmouse UltralightX Prophecy', 12, 5280000,
 N'Phiên bản kỷ niệm 10 năm của Finalmouse trên nền UltralightX, khung rỗng siêu nhẹ, nhiều phiên bản chữ ký tuyển thủ.',
 N'Prophecy đánh dấu chặng đường 10 năm Finalmouse theo đuổi chuột siêu nhẹ, dựa trên dáng UltralightX với khung rỗng đặc trưng. Có 3 kích cỡ Small / Medium / Large và nhiều phiên bản chữ ký tuyển thủ như Clix, ScreaM, Tarik, Tfue. Phát hành số lượng giới hạn, được giới sưu tầm săn đón.'),
(14, N'frostlord', N'frostlord', N'Chuột không dây Finalmouse UltralightX Frostlord', 12, 5390000,
 N'Phiên bản khép lại kỷ nguyên UltralightX (ULX) của Finalmouse, không dây 8.000Hz, kèm “chìa khóa” đặc quyền.',
 N'Frostlord dựa trên nền tảng UltralightX Competition — dòng chuột không dây siêu nhẹ, phản hồi nhanh với kết nối 8.000Hz. Có 3 kích cỡ Small / Medium / Large. Mỗi hộp kèm một “chìa khóa” giúp chủ sở hữu được ưu tiên tiếp cận sản phẩm và sự kiện của Finalmouse về sau. Phát hành số lượng giới hạn.'),
(15, N'maya-x', N'maya-x', N'Chuột không dây Lamzu Maya X (8K)', 14, 2990000,
 N'Chuột đối xứng siêu nhẹ khoảng 47g của Lamzu, kèm receiver 8KHz, switch quang Omron.',
 N'Maya X là phiên bản lớn hơn của Lamzu Maya, lưng gồ ở giữa nên hợp nhiều kiểu cầm. Nặng khoảng 47g, MCU Nordic, kết nối không dây 8.000Hz với receiver đi kèm, switch quang Omron. Tùy chỉnh qua phần mềm web Lamzu Aurora. Bản trong ảnh là màu Light Pink.'),
(16, N'superstrike', N'superstrike', N'Chuột không dây Logitech G PRO X2 Superstrike', 15, 4590000,
 N'Chuột đối xứng của Logitech với hệ thống click HITS phản hồi rung, cảm biến HERO 2 và LIGHTSPEED 8.000Hz.',
 N'PRO X2 Superstrike thay switch cơ truyền thống bằng hệ thống HITS (Haptic Inductive Trigger System): hai nút chính chỉnh được điểm kích hoạt và reset, phản hồi bằng rung. Cảm biến HERO 2 từ 100 đến 44.000 DPI, tốc độ 888 IPS, gia tốc 88G; polling 8.000Hz qua LIGHTSPEED. Nặng khoảng 61g, pin đến 90 giờ, 5 nút có bộ nhớ onboard.'),
(17, N'sycrox-v6', N'scyrox-v6', N'Chuột không dây Scyrox V6 (8K)', 16, 1550000,
 N'Chuột đối xứng chỉ khoảng 40g của Scyrox, cảm biến PAW3950, kết nối 8KHz, giá dễ tiếp cận.',
 N'Scyrox V6 nặng khoảng 40g, dùng cảm biến PixArt PAW3950 và MCU Nordic, hỗ trợ không dây tối đa 8.000Hz với dongle đi kèm. Có tùy chọn switch quang Omron hoặc Kailh, cài đặt qua phần mềm web S-Center. Bản trong ảnh màu Blue.'),
(18, N'tenz', N'tenz', N'Chuột không dây Pulsar TenZ Signature Edition', 17, 3740000,
 N'Chuột chữ ký giới hạn của tuyển thủ TenZ do Pulsar sản xuất, nặng khoảng 47g, cảm biến XS-1, polling 8K.',
 N'Mẫu chuột có dáng do chính TenZ tham gia thiết kế: đối xứng, hợp kiểu cầm claw. Nặng khoảng 47g, cảm biến flagship XS-1, switch quang không bị double-click, polling tối đa 8.000Hz. DPI chỉnh theo bước 10, gán phím và macro qua phần mềm.'),
(19, N'viperv4pro', N'viperv4pro', N'Chuột không dây Razer Viper V4 Pro', 3, 3690000,
 N'Chuột đối xứng không dây của Razer, cảm biến Focus Pro 50K Gen-3, HyperSpeed 8.000Hz, nặng khoảng 49g.',
 N'Viper V4 Pro nặng khoảng 49g (bản đen), dùng cảm biến Focus Pro 50K Gen-3 tối đa 50.000 DPI và kết nối Razer HyperSpeed Wireless Gen-2 với polling tối đa 8.000Hz. Switch quang Gen-4 có độ bền công bố 100 triệu lần nhấn. Pin dùng khoảng 180 giờ ở mức 1.000Hz.'),
(20, N'x2cl', N'x2cl', N'Chuột không dây Pulsar X2 CrazyLight Medium', 17, 3190000,
 N'Chuột đối xứng chỉ khoảng 39g của Pulsar, cảm biến XS-1, polling 8K, hợp kiểu cầm claw và fingertip.',
 N'X2 CrazyLight là phiên bản giảm trọng lượng của Pulsar X2: chỉ khoảng 39g, gù thấp, eo rộng, đối xứng hai bên. Cảm biến XS-1, polling tối đa 8.000Hz, switch quang Pulsar 100 triệu lần nhấn và encoder TTC Golden. DPI chỉnh theo bước 10, tùy biến phím và macro. Bản trong ảnh là size Medium màu Jet Black.'),
(21, N'hayate-otsu-v2', N'hayate-otsu-v2', N'Lót chuột Artisan Ninja FX Hayate Otsu V2', 18, 1595000,
 N'Lót chuột vải sản xuất tại Nhật của Artisan, bề mặt speed-control dễ khởi động và dễ dừng chuột.',
 N'Hayate Otsu V2 dùng bề mặt vải có kết cấu nhám vừa phải, cân bằng giữa tốc độ lướt và khả năng dừng. Chất liệu 100% polyester có sợi chống tĩnh điện. Có 3 độ cứng đế XSOFT / SOFT / MID và nhiều kích thước; giá hiển thị là bản 420 × 330 mm.'),
(22, N'hien', N'hien', N'Lót chuột Artisan Ninja FX Hien', 18, 1320000,
 N'Lót chuột speed của Artisan, bề mặt vải dệt nhám cứng giúp khởi động chuột cực nhanh.',
 N'Hien (飛燕) là mẫu thiên tốc độ của dòng Ninja FX: mặt vải dệt nhám cứng cho lực cản khởi động rất thấp. Chất liệu 100% polyester, sản xuất tại Nhật Bản. Có 3 độ cứng đế XSOFT / SOFT / MID; giá hiển thị là bản 420 × 330 mm.'),
(23, N'neon-v2-moondrop', N'neon-v2-moondrop', N'Lót chuột ESPTiger Neon V2 Moondrop', 25, 880000,
 N'Lót chuột control của ESPTiger in hình phiên bản Moondrop, đế INOAC SlimFlex dày 4mm, kích thước 480 × 400 mm.',
 N'Neon V2 thiên kiểm soát, giúp định vị chính xác và dừng chuột nhanh — hợp các game FPS chiến thuật như Valorant, CS2. Đế INOAC SlimFlex 4mm ổn định, viền may tỉ mỉ, tương thích nhiều loại feet chuột. Kích thước 480 × 400 × 4 mm.'),
(24, N'saturn-pro', N'saturn-pro', N'Lót chuột Lethal Gaming Gear Saturn PRO (XL)', 20, 1430000,
 N'Lót chuột control của Lethal Gaming Gear, mặt vải polyester, đế Poron (SlimFlex) Nhật Bản dày 4mm, size XL.',
 N'Saturn PRO là mẫu pad control nổi tiếng của Lethal Gaming Gear: mặt vải polyester cho lực dừng tốt, đế SlimFlex (Poron Nhật) có 3 độ cứng Firm / Soft / Xsoft. Độ dày 4mm, kích thước XL 490 × 420 mm.'),
(25, N'teevolution-gravis', N'teevolution-gravis', N'Lót chuột Teevolution Genesis Gravis', 21, 990000,
 N'Lót chuột siêu chậm của Teevolution, bề mặt vải Tracta, đế silicone dày 5mm.',
 N'Genesis Gravis là pad thiên control rất chậm, dành cho người cần lực dừng tối đa khi ngắm bắn. Bề mặt vải Tracta, đế silicone tổng hợp, dày 5mm, kích thước 450 × 400 mm.'),
(26, N'type99', N'type99', N'Lót chuột Artisan Ninja FX Type-99', 18, 1430000,
 N'Lót chuột control của Artisan, bề mặt vải mịn có lực dừng cao, khô nhanh khi ra mồ hôi tay.',
 N'Type-99 (99式) là mẫu control của dòng Ninja FX: mặt vải mịn, dễ dừng chuột và khô nhanh. Chất liệu 100% polyester, sản xuất tại Nhật Bản. Có 3 độ cứng đế XSOFT / SOFT / MID; giá hiển thị là bản 420 × 330 mm.'),
(27, N'wl-qisha', N'wl-qisha', N'Lót chuột WLmouse Qisha (Speed)', 11, 990000,
 N'Lót chuột vải speed của WLmouse với họa tiết Thất Sát (七殺), đế SlimFlex HR cực mềm, 490 × 420 × 4 mm.',
 N'Qisha là pad vải thiên tốc độ, viền may hẹp và rất thấp để cổ tay không bị cấn. Đế SlimFlex HR (trước đây gọi là Japanese Poron) độ mềm XSoft. Kích thước 490 × 420 × 4 mm.'),
(28, N'yuki-aim-demon1', N'yuki-aim-demon1', N'Lót chuột Yuki Aim x Demon1 (Limited)', 23, 1640000,
 N'Lót chuột control bản giới hạn hợp tác giữa Yuki Aim và tuyển thủ Demon1, kích thước 500 × 500 × 3.7 mm.',
 N'Bản giới hạn với tranh minh họa của họa sĩ @tofumang_, bề mặt control chậm chất lượng cao, viền stitchless kiểu mới. Đế cao su tổng hợp (SCR) chống trượt, kích thước vuông 500 × 500 × 3.7 mm.'),
(29, N'yuki-aim-monokuro', N'yuki-aim-monokuro', N'Lót chuột Yuki Aim Monokuro (Limited)', 23, 1430000,
 N'Lót chuột vải control bản giới hạn của Yuki Aim, tông trắng đen, đế PORON, kích thước 500 × 500 × 3.7 mm.',
 N'Monokuro dùng bề mặt control chậm kết cấu nhám thế hệ mới, đế PORON chống trượt cao cấp và viền kép. Kích thước vuông 500 × 500 × 3.7 mm, phát hành số lượng giới hạn.'),
(30, N'yuki-aim-oni', N'yuki-aim-oni', N'Lót chuột Yuki Aim Oni 2.0 (Limited)', 23, 1320000,
 N'Lót chuột control bản giới hạn Yuki Aim Oni 2.0, bề mặt control trung bình, đế cao su thiên nhiên, 500 × 500 × 4 mm.',
 N'Oni 2.0 có bề mặt control mức trung bình, in tranh minh họa, viền may đôi. Đế cao su thiên nhiên chống trượt, kích thước vuông 500 × 500 × 4 mm. Phát hành số lượng giới hạn.'),
(31, N'corepad-ctrl-dots', N'corepad-ctrl-dots', N'Feet chuột Corepad CTRL Dots #06 (8.5mm / 9.5mm)', 24, 242000,
 N'Feet PTFE dạng chấm dòng CTRL (control) của Corepad, dày 0.85mm, gồm 24 chấm 8.5mm và 16 chấm 9.5mm.',
 N'Bộ feet dán tự do (DIY) dùng được cho mọi mẫu chuột, đến từ thương hiệu Corepad của Đức. Chất liệu PTFE dòng CTRL cho cảm giác lướt có kiểm soát, cạnh bo tròn để không cào mặt pad. Bộ gồm 40 chấm: 24 chấm Ø8.5mm và 16 chấm Ø9.5mm, dày 0.85mm.'),
(32, N'corepad-pxp-grips', N'corepad-pxp-grips', N'Grip chuột Corepad PXP Grips Universal', 24, 242000,
 N'Grip tape chống trượt Corepad PXP cắt sẵn nhiều kích thước, dán được cho cả chuột và bàn phím.',
 N'Chất liệu cao su mềm có vân chống trượt, thấm mồ hôi tay để tăng độ bám. Miếng dán mỏng nên không làm thay đổi dáng chuột, dùng keo 3M bóc ra không để lại vết. Có màu đen, trắng và đỏ.'),
(33, N'esptiger-oriole', N'esptiger-oriole', N'Grip chuột ESPTiger Oriole 0.3mm', 25, 242000,
 N'Grip tape DIY dày 0.3mm của ESPTiger, vải polyurethane vân khắc laser, thấm hút mồ hôi tốt.',
 N'Oriole làm từ vải polyurethane với vân lõm khắc laser giúp tăng độ bám, hạn chế trượt tay khi thi đấu căng thẳng. Chỉ dày 0.3mm nên gần như không ảnh hưởng dáng chuột. Keo 3M tháo được, không mùi, không để lại keo. Dạng tấm cắt sẵn dùng cho nhiều mẫu chuột.'),
(34, N'esptiger-yanzi', N'esptiger-yanzi', N'Feet chuột ESPTiger YanZi (40 chấm)', 25, 197000,
 N'Feet PTFE dạng chấm DIY của ESPTiger, 40 miếng, cạnh cong 2.5D, keo 3M.',
 N'Bộ 40 chấm feet PTFE dùng cho mọi mẫu chuột, cạnh cong 2.5D giúp lướt êm và không cấn trên mặt pad. Thiết kế chống biến dạng, keo 3M bám chắc, kèm dụng cụ hỗ trợ dán và khăn lau.'),
(35, N'pulsar-es-arm-sleeve', N'pulsar-es-arm-sleeve', N'Tay áo Pulsar eS Arm Sleeve (Arm Long)', 17, 399000,
 N'Bao tay chơi game Pulsar eS loại dài qua khuỷu, vải thun lạnh co giãn, giảm ma sát khi rê tay trên pad.',
 N'Chất liệu 80% nylon, 20% spandex, thoáng mát, thấm hút và khô nhanh. Ôm tay không xê dịch, không có đường may nên không vướng vào lót chuột. Có size M / L, màu đen và trắng; giá hiển thị là bản màu đen.'),
(36, N'pulsar-supergrip', N'pulsar-supergrip', N'Grip chuột Pulsar Supergrip Universal 2', 17, 252000,
 N'Grip tape Pulsar Supergrip cắt sẵn nhiều hình và kích thước, dày 0.5mm, dùng cho mọi mẫu chuột.',
 N'Bộ grip tape universal của Pulsar gồm nhiều miếng lục giác, vuông, tròn và chữ nhật để tự dán theo dáng chuột. Dày 0.5mm, thấm hút mồ hôi, keo 3M bóc không để lại dấu.'),
(37, N'pulsar-x-prx-arm-sleeve', N'pulsar-x-prx-arm-sleeve', N'Tay áo Pulsar x PRX eS Arm Sleeve (Arm Long)', 17, 589000,
 N'Bao tay chơi game Pulsar eS phiên bản hợp tác đội tuyển Paper Rex (PRX), loại dài qua khuỷu.',
 N'Họa tiết PRX nổi bật trên nền vải 80% nylon, 20% spandex: thoáng, co giãn, thấm hút và khô nhanh. Không có đường may nên không vướng vào lót chuột. Có size M / L.'),
(38, N'tj-exclusives-plastix-dots', N'tj-exclusives-plastix-dots', N'Feet chuột TJ Exclusives PlastiX Dots', 26, 330000,
 N'Feet chuột dạng chấm của TJ Exclusives làm từ PlastiX, thiên control, tối ưu cho lót chuột kính, siêu bền.',
 N'PlastiX là hỗn hợp ba loại nhựa, bền hơn PTFE khoảng 15 lần và hơn UHMW khoảng 8 lần, đặc biệt hợp với pad kính. Cần khoảng 3–4 giờ chơi để feet mòn đều (break-in), sau đó lướt mượt và êm hơn. Bộ gồm 12 chấm Ø6mm kèm khăn lau keo.'),
(39, N'unusual-way-black-fox', N'unusual-way-black-fox', N'Feet chuột Unusual Way Black Fox (40 chấm)', 27, 186000,
 N'Feet chuột dạng chấm Unusual Way Black Fox chất liệu UPE, lướt êm, gồm 40 chấm.',
 N'Bộ feet dán DIY cho mọi mẫu chuột: 20 chấm Ø7mm và 20 chấm Ø6.5mm. Chất liệu UPE cho cảm giác lướt êm, ổn định, hợp người thích kiểm soát.'),
(40, N'unusual-way-silver-fox', N'unusual-way-silver-fox', N'Feet chuột Unusual Way Silver Fox (40 chấm)', 27, 186000,
 N'Feet chuột dạng chấm Unusual Way Silver Fox chất liệu PTFE, lướt mượt, gồm 40 chấm.',
 N'Bộ feet dán DIY cho mọi mẫu chuột: 20 chấm Ø6.5mm và 20 chấm Ø7mm. Chất liệu PTFE cho cảm giác lướt mượt, êm, hoàn thiện tốt.');

UPDATE p SET
    p.[ten] = s.[ten],
    p.[slug] = s.[slug],
    p.[thuong_hieu_id] = s.[thuong_hieu_id],
    -- Đang giảm giá: giữ % giảm cũ, tính lại giá gốc theo giá bán mới. Không giảm giá: bỏ giá gốc.
    p.[gia_goc] = CASE WHEN p.[is_sale] = 1 AND p.[gia_goc] > p.[gia_ban] AND p.[gia_ban] > 0
                       THEN ROUND(s.[gia] * p.[gia_goc] / p.[gia_ban], -3) ELSE NULL END,
    p.[gia_ban] = s.[gia],
    p.[mo_ta_ngan] = s.[mo_ta_ngan],
    p.[mo_ta_day_du] = s.[mo_ta_day_du],
    p.[ngay_cap_nhat] = SYSDATETIME()
FROM [dbo].[san_phams] p
JOIN @sp s ON s.[id] = p.[id] AND p.[slug] IN (s.[slug_cu], s.[slug])
WHERE p.[ten] <> s.[ten] OR p.[gia_ban] <> s.[gia] OR p.[thuong_hieu_id] IS NULL OR p.[thuong_hieu_id] <> s.[thuong_hieu_id]
   OR ISNULL(p.[mo_ta_day_du], N'') <> s.[mo_ta_day_du] OR p.[slug] <> s.[slug];

-- 3) Xóa các "hãng" không có thật, giờ không còn sản phẩm nào dùng.
DELETE th FROM [dbo].[thuong_hieu] th
WHERE th.[slug] IN (N'luce', N'made', N'pcmk', N'xpunk', N'incott', N'moondrop', N'generic')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[san_phams] p WHERE p.[thuong_hieu_id] = th.[id]);

-- 4) Bảng thông số kỹ thuật (trước đây trống). Chỉ thêm cho sản phẩm chưa có thông số, không đè dữ liệu admin đã nhập.
DECLARE @ts TABLE ([san_pham_id] BIGINT, [thu_tu] INT, [ten] NVARCHAR(200), [gia_tri] NVARCHAR(500));
INSERT INTO @ts VALUES
(1, 1, N'Layout', N'65%'), (1, 2, N'Switch', N'Gateron Jade Air (từ tính)'), (1, 3, N'Polling rate', N'8.000Hz'), (1, 4, N'Điểm nhận phím', N'Chỉnh từ 0.001mm, Rapid Trigger'), (1, 5, N'Vỏ', N'Nhôm CNC giả đá, plate sợi carbon'),
(2, 1, N'Layout', N'80% (Centauri 80)'), (2, 2, N'Switch', N'Flip King of Magnetic White (từ tính)'), (2, 3, N'Màn hình', N'OLED cảm ứng'), (2, 4, N'Kết cấu', N'Gasket mount, vỏ hợp kim nhôm'), (2, 5, N'Polling rate', N'8.000Hz'),
(3, 1, N'Layout', N'Tenkeyless (TKL)'), (3, 2, N'Switch', N'Razer Analog Optical Gen-2'), (3, 3, N'Polling rate', N'8.000Hz HyperPolling'), (3, 4, N'Tính năng', N'Snap Tap, Rapid Trigger'), (3, 5, N'Phiên bản', N'NiKo Edition, kèm kê tay'),
(4, 1, N'Layout', N'60%'), (4, 2, N'Switch', N'Cherry MX2A RGB Red / Speed Silver (hot-swap)'), (4, 3, N'Kích thước', N'302 × 120 × 35 mm'), (4, 4, N'Trọng lượng', N'Khoảng 665g'), (4, 5, N'Kết nối', N'USB-C có dây'),
(5, 1, N'Layout', N'65% (68 phím)'), (5, 2, N'Switch', N'Flip King (từ tính)'), (5, 3, N'Điểm nhận phím', N'0,1 – 3,4mm, Rapid Trigger'), (5, 4, N'Polling rate', N'8.000Hz'), (5, 5, N'Vỏ', N'Nhôm, đệm silicone'),
(6, 1, N'Layout', N'70% tách đôi'), (6, 2, N'Switch', N'Cherry MX Blue / Brown / Red / Silent'), (6, 3, N'Macro', N'4 layer'), (6, 4, N'Kết nối', N'USB-C có dây, hai nửa nối bằng cáp USB-C'), (6, 5, N'Công thái học', N'Kê nâng nhiều mức, dựng lều (tenting)'),
(7, 1, N'Layout', N'80% (87 phím)'), (7, 2, N'Switch', N'Hall Effect (từ tính)'), (7, 3, N'Polling / Scan', N'8.000Hz / 35K, độ trễ ~0,1ms'), (7, 4, N'Điểm nhận phím', N'0,01 – 4mm, Rapid Trigger'), (7, 5, N'Kết cấu', N'Plate nhôm, keycap PBT double-shot'),
(8, 1, N'Layout', N'Tenkeyless (TKL)'), (8, 2, N'Switch', N'Topre điện dung 45g'), (8, 3, N'APC', N'Chỉnh điểm nhận phím 0,8 – 3,0mm'), (8, 4, N'Kết nối', N'Bluetooth (4 thiết bị) + USB-C'), (8, 5, N'Xuất xứ', N'Nhật Bản'),
(9, 1, N'Layout', N'60%'), (9, 2, N'Công nghệ', N'Analog Hall Effect, Rapid Trigger'), (9, 3, N'Polling rate', N'8.000Hz'), (9, 4, N'Vỏ', N'Nhựa'), (9, 5, N'Bảo hành', N'2 + 2 năm chính hãng'),
(10, 1, N'Layout', N'63 phím'), (10, 2, N'Switch', N'Gateron Jade Gaming (từ tính)'), (10, 3, N'Polling / Scan', N'8.000Hz / 64K'), (10, 4, N'Tính năng', N'Rapid Trigger 0,01mm, zero deadzone'), (10, 5, N'Vỏ', N'Nhôm CNC'),
(11, 1, N'Vỏ', N'Sợi carbon composite'), (11, 2, N'Kết nối', N'Không dây, dongle 8.000Hz'), (11, 3, N'Hợp tác', N'Arbiter Studio × Vancer'), (11, 4, N'Phiên bản', N'Giới hạn'),
(12, 1, N'Khung', N'Hợp kim magnesium'), (12, 2, N'Cảm biến', N'PAW3950 HS'), (12, 3, N'Polling rate', N'125 – 8.000Hz'), (12, 4, N'MCU', N'Nordic 52840'), (12, 5, N'Switch', N'Omron Optical, encoder TTC chống bụi'),
(13, 1, N'Dòng', N'UltralightX (ULX)'), (13, 2, N'Kích cỡ', N'Small / Medium / Large'), (13, 3, N'Phiên bản', N'Chữ ký tuyển thủ (Clix, ScreaM, Tarik, Tfue...)'), (13, 4, N'Kết nối', N'Không dây'),
(14, 1, N'Dòng', N'UltralightX (ULX) — phiên bản cuối'), (14, 2, N'Kích cỡ', N'Small / Medium / Large'), (14, 3, N'Polling rate', N'8.000Hz'), (14, 4, N'Đặc quyền', N'Kèm “chìa khóa” ưu tiên sản phẩm mới'),
(15, 1, N'Trọng lượng', N'Khoảng 47g'), (15, 2, N'Kết nối', N'Không dây 8.000Hz (kèm receiver)'), (15, 3, N'Switch', N'Omron Optical'), (15, 4, N'MCU', N'Nordic'), (15, 5, N'Phần mềm', N'Lamzu Aurora (web)'),
(16, 1, N'Click', N'HITS phản hồi rung, chỉnh điểm kích hoạt/reset'), (16, 2, N'Cảm biến', N'HERO 2, 100 – 44.000 DPI'), (16, 3, N'Polling rate', N'8.000Hz LIGHTSPEED'), (16, 4, N'Trọng lượng', N'Khoảng 61g'), (16, 5, N'Pin', N'Đến 90 giờ'),
(17, 1, N'Trọng lượng', N'Khoảng 40g'), (17, 2, N'Cảm biến', N'PixArt PAW3950'), (17, 3, N'Kết nối', N'Không dây 8.000Hz, MCU Nordic'), (17, 4, N'Switch', N'Omron Optical hoặc Kailh Optical'), (17, 5, N'Phần mềm', N'S-Center (web)'),
(18, 1, N'Trọng lượng', N'Khoảng 47g'), (18, 2, N'Dáng', N'Đối xứng, hợp claw grip'), (18, 3, N'Cảm biến', N'XS-1'), (18, 4, N'Polling rate', N'8.000Hz'), (18, 5, N'Switch', N'Quang học'),
(19, 1, N'Trọng lượng', N'Khoảng 49g (đen) / 50g (trắng)'), (19, 2, N'Cảm biến', N'Focus Pro 50K Gen-3'), (19, 3, N'Polling rate', N'8.000Hz HyperSpeed Gen-2'), (19, 4, N'Switch', N'Quang Gen-4, 100 triệu lần nhấn'), (19, 5, N'Pin', N'Khoảng 180 giờ (1.000Hz)'),
(20, 1, N'Trọng lượng', N'Khoảng 39g'), (20, 2, N'Cảm biến', N'XS-1'), (20, 3, N'Polling rate', N'8.000Hz'), (20, 4, N'Switch', N'Pulsar Optical, encoder TTC Golden'), (20, 5, N'Kích cỡ', N'Medium'),
(21, 1, N'Bề mặt', N'Vải có kết cấu, speed-control'), (21, 2, N'Chất liệu', N'100% polyester, sợi chống tĩnh điện'), (21, 3, N'Độ cứng đế', N'XSOFT / SOFT / MID'), (21, 4, N'Kích thước', N'Từ 420 × 330 mm'), (21, 5, N'Xuất xứ', N'Nhật Bản'),
(22, 1, N'Bề mặt', N'Vải dệt nhám cứng, speed'), (22, 2, N'Chất liệu', N'100% polyester'), (22, 3, N'Độ cứng đế', N'XSOFT / SOFT / MID'), (22, 4, N'Kích thước', N'Từ 420 × 330 mm'), (22, 5, N'Xuất xứ', N'Nhật Bản'),
(23, 1, N'Loại', N'Control'), (23, 2, N'Kích thước', N'480 × 400 × 4 mm'), (23, 3, N'Đế', N'INOAC SlimFlex'), (23, 4, N'Viền', N'May chắc chắn'),
(24, 1, N'Loại', N'Control, mặt vải polyester'), (24, 2, N'Đế', N'SlimFlex (Poron Nhật) Firm / Soft / Xsoft'), (24, 3, N'Độ dày', N'4mm'), (24, 4, N'Kích thước', N'XL 490 × 420 mm'),
(25, 1, N'Loại', N'Siêu chậm (slow control)'), (25, 2, N'Bề mặt', N'Vải Tracta'), (25, 3, N'Đế', N'Silicone tổng hợp'), (25, 4, N'Kích thước', N'450 × 400 × 5 mm'),
(26, 1, N'Bề mặt', N'Vải mịn, control, khô nhanh'), (26, 2, N'Chất liệu', N'100% polyester'), (26, 3, N'Độ cứng đế', N'XSOFT / SOFT / MID'), (26, 4, N'Kích thước', N'Từ 420 × 330 mm'), (26, 5, N'Xuất xứ', N'Nhật Bản'),
(27, 1, N'Loại', N'Speed'), (27, 2, N'Kích thước', N'490 × 420 × 4 mm'), (27, 3, N'Đế', N'SlimFlex HR, độ mềm XSoft'), (27, 4, N'Viền', N'Hẹp, siêu thấp'),
(28, 1, N'Loại', N'Control chậm'), (28, 2, N'Kích thước', N'500 × 500 × 3.7 mm'), (28, 3, N'Viền', N'Stitchless'), (28, 4, N'Đế', N'Cao su tổng hợp (SCR)'), (28, 5, N'Họa sĩ', N'@tofumang_'),
(29, 1, N'Loại', N'Control chậm, kết cấu nhám'), (29, 2, N'Kích thước', N'500 × 500 × 3.7 mm'), (29, 3, N'Viền', N'Viền kép'), (29, 4, N'Đế', N'PORON'),
(30, 1, N'Loại', N'Control trung bình'), (30, 2, N'Kích thước', N'500 × 500 × 4 mm'), (30, 3, N'Viền', N'Viền đôi'), (30, 4, N'Đế', N'Cao su thiên nhiên'),
(31, 1, N'Chất liệu', N'PTFE dòng CTRL (control)'), (31, 2, N'Độ dày', N'0.85mm'), (31, 3, N'Số lượng', N'24 chấm Ø8.5mm + 16 chấm Ø9.5mm'), (31, 4, N'Tương thích', N'Mọi mẫu chuột (DIY)'),
(32, 1, N'Chất liệu', N'Cao su mềm vân chống trượt'), (32, 2, N'Dạng', N'Cắt sẵn, dùng cho chuột và bàn phím'), (32, 3, N'Keo', N'3M, không để lại vết'), (32, 4, N'Màu', N'Đen / Trắng / Đỏ'),
(33, 1, N'Chất liệu', N'Vải polyurethane, vân khắc laser'), (33, 2, N'Độ dày', N'0.3mm'), (33, 3, N'Keo', N'3M, tháo được'), (33, 4, N'Màu', N'Black / Pink / Blue'),
(34, 1, N'Chất liệu', N'PTFE'), (34, 2, N'Số lượng', N'40 chấm'), (34, 3, N'Cạnh', N'Cong 2.5D'), (34, 4, N'Keo', N'3M'),
(35, 1, N'Chất liệu', N'80% nylon, 20% spandex'), (35, 2, N'Kiểu', N'Dài qua khuỷu (Arm Long)'), (35, 3, N'Kích cỡ', N'M / L'), (35, 4, N'Màu', N'Đen / Trắng'),
(36, 1, N'Độ dày', N'0.5mm'), (36, 2, N'Dạng', N'Cắt sẵn nhiều hình, dùng cho mọi chuột'), (36, 3, N'Keo', N'3M, không để lại dấu'),
(37, 1, N'Chất liệu', N'80% nylon, 20% spandex'), (37, 2, N'Kiểu', N'Dài qua khuỷu (Arm Long)'), (37, 3, N'Kích cỡ', N'M / L'), (37, 4, N'Phiên bản', N'Paper Rex (PRX)'),
(38, 1, N'Chất liệu', N'PlastiX (hỗn hợp 3 loại nhựa)'), (38, 2, N'Số lượng', N'12 chấm Ø6mm'), (38, 3, N'Phù hợp', N'Lót chuột kính, thiên control'), (38, 4, N'Break-in', N'Khoảng 3 – 4 giờ chơi'),
(39, 1, N'Chất liệu', N'UPE'), (39, 2, N'Số lượng', N'20 chấm Ø7mm + 20 chấm Ø6.5mm'), (39, 3, N'Tương thích', N'Mọi mẫu chuột (DIY)'),
(40, 1, N'Chất liệu', N'PTFE'), (40, 2, N'Số lượng', N'20 chấm Ø6.5mm + 20 chấm Ø7mm'), (40, 3, N'Tương thích', N'Mọi mẫu chuột (DIY)');

INSERT INTO [dbo].[thong_so_san_pham] ([san_pham_id], [ten], [gia_tri], [thu_tu])
SELECT t.[san_pham_id], t.[ten], t.[gia_tri], t.[thu_tu]
FROM @ts t
WHERE EXISTS (SELECT 1 FROM [dbo].[san_phams] p WHERE p.[id] = t.[san_pham_id])
  AND NOT EXISTS (SELECT 1 FROM [dbo].[thong_so_san_pham] x WHERE x.[san_pham_id] = t.[san_pham_id]);
