# Lam moi du lieu demo cho Admin Dashboard: doi ngay 9 don hang mau vao 7 ngay gan nhat va gia han ma giam gia.
# Script GHI vao database, nen hoi xac nhan truoc khi chay (bo qua bang -Force).
#   .\scripts\Refresh-DemoData.ps1              # hoi xac nhan roi chay
#   .\scripts\Refresh-DemoData.ps1 -CheckOnly   # chi kiem tra cu phap SQL (SET NOEXEC ON), khong doi du lieu
#   .\scripts\Refresh-DemoData.ps1 -Force       # chay luon, khong hoi
param(
    [string]$Server = "localhost",
    [string]$Database = "YukiGamingStore",
    [switch]$CheckOnly,
    [switch]$Force
)

$ErrorActionPreference = "Stop"

# Chon don theo MA DON (khong theo id) de khong dung nham don that neu database co them don moi.
# updated_at doi cung created_at: trang don hang chi cho "Yeu cau hoan tra" khi updated_at trong 7 ngay,
# va lich su don khong bi "cap nhat truoc khi tao".
$sql = @"
SET NOCOUNT ON;
SET XACT_ABORT ON;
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

-- 1. Doi ngay don hang mau (ca created_at va updated_at)
UPDATE d SET d.created_at = p.moc, d.updated_at = p.moc
FROM dbo.don_hangs d JOIN @plan p ON p.ma = d.ma_don_hang;
DECLARE @orders int = @@ROWCOUNT;

-- 2. Gia han ma giam gia: bat dau 30 ngay truoc, het han sau 90 ngay (khong rut ngan ma dang co han dai hon)
UPDATE dbo.ma_giam_gias
SET ngay_bat_dau = DATEADD(DAY, -30, @now),
    ngay_het_han = CASE WHEN ngay_het_han > DATEADD(DAY, 90, @now) THEN ngay_het_han ELSE DATEADD(DAY, 90, @now) END
WHERE ma_code IN ('GIAM50K', 'SALE20', 'NEWBIE10', 'TET2026');
DECLARE @coupons int = @@ROWCOUNT;

COMMIT TRANSACTION;

-- 3. Tom tat (cung cach tinh voi Dashboard: doanh thu chi cong don da_giao)
SELECT @orders AS DonDaDoiNgay, @coupons AS MaDaGiaHan,
    SUM(CASE WHEN trang_thai_don_hang = 'da_giao' AND created_at >= DATEADD(DAY, -7, @now) THEN tong_tien ELSE 0 END) AS DoanhThu7Ngay,
    SUM(CASE WHEN trang_thai_don_hang = 'cho_xac_nhan' THEN 1 ELSE 0 END) AS DonChoXacNhan
FROM dbo.don_hangs WHERE deleted_at IS NULL;
"@

if ($CheckOnly) {
    Write-Host ">>> Chi kiem tra cu phap SQL (SET NOEXEC ON), khong thay doi du lieu..." -ForegroundColor Cyan
    sqlcmd -S $Server -d $Database -E -b -Q ("SET NOEXEC ON;`n" + $sql)
    if ($LASTEXITCODE -ne 0) { Write-Error "Cu phap SQL co loi (sqlcmd exit $LASTEXITCODE)."; exit 1 }
    Write-Host ">>> Cu phap SQL hop le." -ForegroundColor Green
    exit 0
}

if (-not $Force) {
    Write-Host "Script se GHI vao database $Database tren $Server :" -ForegroundColor Yellow
    Write-Host "  - doi created_at/updated_at cua 9 don hang mau vao 7 ngay gan nhat"
    Write-Host "  - gia han 4 ma giam gia GIAM50K, SALE20, NEWBIE10, TET2026"
    $answer = Read-Host "Tiep tuc? (y/N)"
    if ($answer -notin @("y", "Y")) { Write-Host "Da huy, khong thay doi gi."; exit 0 }
}

Write-Host ">>> Dang cap nhat $Database tren $Server..." -ForegroundColor Cyan
sqlcmd -S $Server -d $Database -E -b -W -s " | " -Q $sql
if ($LASTEXITCODE -ne 0) {
    Write-Error "Cap nhat that bai (sqlcmd exit $LASTEXITCODE). Transaction da duoc huy, du lieu khong doi."
    exit 1
}
Write-Host ">>> Xong. Neu DonDaDoiNgay nho hon 9 thi database thieu mot so don mau." -ForegroundColor Green
