# Lam moi du lieu demo cho Admin Dashboard: doi ngay 9 don hang mau vao 7 ngay gan nhat va gia han ma giam gia.
# Script GHI vao database, nen hoi xac nhan truoc khi chay (bo qua bang -Force).
#   .\scripts\Refresh-DemoData.ps1              # hoi xac nhan roi chay
#   .\scripts\Refresh-DemoData.ps1 -CheckOnly   # chi kiem tra (bang co ton tai + cu phap SQL), khong doi du lieu
#   .\scripts\Refresh-DemoData.ps1 -Force       # chay luon, khong hoi
#
# Database per Service: don hang nam o database cua OrderService, ma giam gia o database cua CartService.
#   Mac dinh: -OrderDatabase YukiGamingStore_Order, -CartDatabase YukiGamingStore_Cart.
#   Database cu (1 database chung): .\scripts\Refresh-DemoData.ps1 -Database YukiGamingStore
# Ca 2 database tren cung SQL Server nen 2 lenh UPDATE chay trong 1 transaction: loi o dau thi khong doi gi.
param(
    [string]$Server = "localhost",
    [string]$OrderDatabase = "YukiGamingStore_Order",
    [string]$CartDatabase = "YukiGamingStore_Cart",
    # Tuong thich: truyen 1 database (kien truc cu) thi dung cho ca don hang va ma giam gia.
    [string]$Database,
    [switch]$CheckOnly,
    [switch]$Force
)

$ErrorActionPreference = "Stop"

if ($Database) {
    $OrderDatabase = $Database
    $CartDatabase = $Database
}
foreach ($name in @($OrderDatabase, $CartDatabase)) {
    if ($name -notmatch '^[A-Za-z0-9_]+$') { Write-Error "Ten database khong hop le: $name"; exit 1 }
}
$orders = "[$OrderDatabase].dbo.don_hangs"
$coupons = "[$CartDatabase].dbo.ma_giam_gias"

# Chon don theo MA DON (khong theo id) de khong dung nham don that neu database co them don moi.
# updated_at doi cung created_at: trang don hang chi cho "Yeu cau hoan tra" khi updated_at trong 7 ngay,
# va lich su don khong bi "cap nhat truoc khi tao".
# QUOTED_IDENTIFIER ON: sqlcmd mac dinh tat, ma bang ma_giam_gias co chi muc kem dieu kien (db/31) thi bat buoc phai bat.
$sql = @"
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
BEGIN TRANSACTION;

DECLARE @now datetime2 = GETDATE();
DECLARE @plan TABLE (ma nvarchar(50) PRIMARY KEY, moc datetime2);
INSERT INTO @plan (ma, moc) VALUES
    ('SKT-DEMO-0001', DATEADD(DAY, -1, @now)),
    ('SKT-DEMO-0002', DATEADD(DAY, -2, @now)),
    ('SKT-DEMO-0003', DATEADD(DAY, -1, @now)),
    ('SKT-DEMO-0004', DATEADD(DAY, -2, @now)),
    ('SKT-DEMO-0005', DATEADD(HOUR, -2, @now)),
    ('SKT-DEMO-0006', DATEADD(DAY, -4, @now)),
    ('SKT-DEMO-0007', DATEADD(DAY, -3, @now)),
    ('SKT-DEMO-0008', DATEADD(DAY, -5, @now)),
    ('SKT260921213816795', DATEADD(MINUTE, -30, @now));

-- 1. Doi ngay don hang mau (ca created_at va updated_at) - database don hang
UPDATE d SET d.created_at = p.moc, d.updated_at = p.moc
FROM $orders d JOIN @plan p ON p.ma = d.ma_don_hang;
DECLARE @orders int = @@ROWCOUNT;

-- 2. Gia han ma giam gia: bat dau 30 ngay truoc, het han sau 90 ngay (khong rut ngan ma dang co han dai hon) - database gio hang
UPDATE $coupons
SET ngay_bat_dau = DATEADD(DAY, -30, @now),
    ngay_het_han = CASE WHEN ngay_het_han > DATEADD(DAY, 90, @now) THEN ngay_het_han ELSE DATEADD(DAY, 90, @now) END
WHERE ma_code IN ('GIAM50K', 'SALE20', 'NEWBIE10', 'TET2026');
DECLARE @coupons int = @@ROWCOUNT;

COMMIT TRANSACTION;

-- 3. Tom tat (cung cach tinh voi Dashboard: doanh thu chi cong don da_giao)
SELECT @orders AS DonDaDoiNgay, @coupons AS MaDaGiaHan,
    SUM(CASE WHEN trang_thai_don_hang = 'da_giao' AND created_at >= DATEADD(DAY, -7, @now) THEN tong_tien ELSE 0 END) AS DoanhThu7Ngay,
    SUM(CASE WHEN trang_thai_don_hang = 'cho_xac_nhan' THEN 1 ELSE 0 END) AS DonChoXacNhan
FROM $orders WHERE deleted_at IS NULL;
"@

# Kiem tra truoc (chi doc): 2 bang phai la BANG THAT o dung database. SET NOEXEC ON khong bat duoc bang thieu
# (SQL Server hoan kiem tra ten bang toi luc chay), nen phai hoi OBJECT_ID rieng.
$checkSql = @"
SET NOCOUNT ON;
DECLARE @missing nvarchar(400) = N'';
IF OBJECT_ID(N'$orders', N'U') IS NULL SET @missing += N' $orders';
IF OBJECT_ID(N'$coupons', N'U') IS NULL SET @missing += N' $coupons';
IF @missing <> N'' RAISERROR(N'Khong tim thay bang:%s', 16, 1, @missing);
"@

Write-Host ">>> Don hang: $orders | Ma giam gia: $coupons (server $Server)" -ForegroundColor Cyan
sqlcmd -S $Server -E -C -b -Q $checkSql
if ($LASTEXITCODE -ne 0) {
    Write-Error "Thieu bang (sqlcmd exit $LASTEXITCODE). Kiem tra -OrderDatabase / -CartDatabase (hoac -Database cho kien truc cu)."
    exit 1
}

if ($CheckOnly) {
    Write-Host ">>> Bang ton tai. Kiem tra cu phap SQL (SET NOEXEC ON), khong thay doi du lieu..." -ForegroundColor Cyan
    sqlcmd -S $Server -E -C -b -Q ("SET NOEXEC ON;`n" + $sql)
    if ($LASTEXITCODE -ne 0) { Write-Error "Cu phap SQL co loi (sqlcmd exit $LASTEXITCODE)."; exit 1 }
    Write-Host ">>> Hop le: 2 bang ton tai va cu phap SQL dung." -ForegroundColor Green
    exit 0
}

if (-not $Force) {
    Write-Host "Script se GHI vao database tren $Server :" -ForegroundColor Yellow
    Write-Host "  - $OrderDatabase : doi created_at/updated_at cua 9 don hang mau vao 7 ngay gan nhat"
    Write-Host "  - $CartDatabase : gia han 4 ma giam gia GIAM50K, SALE20, NEWBIE10, TET2026"
    $answer = Read-Host "Tiep tuc? (y/N)"
    if ($answer -notin @("y", "Y")) { Write-Host "Da huy, khong thay doi gi."; exit 0 }
}

Write-Host ">>> Dang cap nhat..." -ForegroundColor Cyan
sqlcmd -S $Server -E -C -b -W -s " | " -Q $sql
if ($LASTEXITCODE -ne 0) {
    Write-Error "Cap nhat that bai (sqlcmd exit $LASTEXITCODE). Transaction da duoc huy, du lieu khong doi."
    exit 1
}
Write-Host ">>> Xong. Neu DonDaDoiNgay nho hon 9 thi database thieu mot so don mau." -ForegroundColor Green
