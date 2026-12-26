param(
    [string]$Server = "localhost",
    # Kiến trúc 1 database (mặc định): database cần đồng bộ schema.
    [string]$Database = "YukiGamingStore",
    # Thêm cả bảng/cột của 5 service vào $Database để chạy web với 1 database (như Azure).
    # Database đã chạy kiểu này thì không tách thành 6 được nữa (phải khôi phục lại file .bak).
    [switch]$SingleDatabase,

    # Kiến trúc Database per Service (6 database). Xem docs/DATABASE_PER_SERVICE.md.
    [switch]$SplitDatabases,
    # Database gốc để sao chép (chỉ đọc: BACKUP COPY_ONLY). Không bao giờ bị tách hay sửa.
    [string]$SourceDatabase = "YukiGamingStore",
    [string]$WebDatabase = "YukiGamingStore_Thu",
    [string]$CartDatabase = "YukiGamingStore_Cart",
    [string]$PaymentDatabase = "YukiGamingStore_Payment",
    [string]$UserDatabase = "YukiGamingStore_User",
    [string]$CatalogDatabase = "YukiGamingStore_Catalog",
    [string]$OrderDatabase = "YukiGamingStore_Order",

    # Chỉ xem trạng thái các database, không thay đổi gì.
    [switch]$CheckOnly,
    # Không hỏi xác nhận trước khi tách database.
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$sqlcmd = Get-Command sqlcmd -ErrorAction Stop
$repositoryRoot = Split-Path -Parent $PSScriptRoot

# Schema 03..24 viết cho database chung (chưa tách). File 04, 15, 18, 19 sửa tai_khoans... nên phải chạy TRƯỚC khi tách.
# Không chạy lại schema/data gốc hoặc đổi hạn coupon.
$scripts = @(
    "03_second_hand_products.sql",
    "04_password_reset_tokens.sql",
    "05_lien_he_phan_hoi.sql",
    "06_otp_reset.sql",
    "07_san_pham_2nd_kich_thuoc_mau_sac.sql",
    "08_thong_bao_hinh_anh.sql",
    "09_san_pham_tag.sql",
    "10_banners_vi_tri.sql",
    "11_otp_attempts.sql",
    "12_popup_contents.sql",
    "14_danh_gia_cap_nhat.sql",
    "15_yeu_cau_hoan_tra.sql",
    "16_lich_su_diem.sql",
    "17_nha_phan_phoi_logo.sql",
    "18_phieu_nhap.sql",
    "19_khoa_dang_nhap.sql",
    "20_cap_nhat_san_pham.sql",
    "21_cap_nhat_san_pham_2nd.sql",
    "22_don_hang_ma_unique.sql",
    "23_don_hang_van_don.sql",
    "24_phieu_nhap_mau_sac.sql"
)

# Script tách database (25..30), chạy theo thứ tự; mỗi file kiểm tra bảng/database đã có nên chạy lại vẫn an toàn.
# 30 xóa synonym sản phẩm/đơn hàng mà bản cũ của 29 để lại (WebMvc giờ chỉ dùng API của CatalogService/OrderService).
$splitScripts = @(
    @{ File = "25_tach_database_cart.sql"; Vars = { @("CartDb=$CartDatabase") } },
    @{ File = "26_tach_database_payment.sql"; Vars = { @("PaymentDb=$PaymentDatabase") } },
    @{ File = "27_tach_database_user.sql"; Vars = { @("UserDb=$UserDatabase") } },
    @{ File = "28_tach_database_gio_hang.sql"; Vars = { @("CartDb=$CartDatabase") } },
    @{ File = "29_tach_database_catalog_order.sql"; Vars = { @("CatalogDb=$CatalogDatabase", "OrderDb=$OrderDatabase") } },
    @{ File = "30_bo_synonym_webmvc.sql"; Vars = { @() } }
)

# Script bổ sung chạy sau cùng: trên database chung (kiến trúc 1 database) hoặc trên TỪNG database (sau khi tách).
# Bảng không có ở database đó thì script tự bỏ qua; chạy lại an toàn.
$perDatabaseScripts = @("31_rang_buoc_du_lieu.sql", "32_don_huy_cho_hoan_tat.sql", "33_don_hang_dang_tao.sql")

# Bảng mà database chung phải có khi CHƯA tách (bảng thật, không phải synonym).
$sharedTables = @("tai_khoans", "ma_giam_gias", "thanh_toans", "gio_hangs", "san_phams", "don_hangs")

# Thay cho 25..30 khi chạy web với 1 database (-SingleDatabase); phải chạy trước 31..33.
$singleDatabaseScript = "mot-database-cho-6-service.sql"

function Resolve-ScriptPath([string]$name) {
    $path = Join-Path $repositoryRoot ("db\" + $name)
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing database script: $name" }
    return $path
}

function Invoke-SqlScalar([string]$query) {
    $output = & $sqlcmd.Source -S $Server -E -C -b -h -1 -W -Q ("SET NOCOUNT ON; " + $query)
    if ($LASTEXITCODE -ne 0) { throw "sqlcmd failed: $query" }
    return (($output | Where-Object { $_ -ne "" }) -join "`n").Trim()
}

function Test-Database([string]$name) {
    return (Invoke-SqlScalar "SELECT CASE WHEN DB_ID(N'$name') IS NULL THEN 0 ELSE 1 END") -eq "1"
}

# Database chưa tách: đủ các bảng chung (bảng thật) và chưa có synonym nào.
function Test-Unsplit([string]$name) {
    $list = ($sharedTables | ForEach-Object { "N'$_'" }) -join ","
    $query = "SELECT CASE WHEN (SELECT COUNT(*) FROM [$name].sys.tables WHERE name IN ($list)) = $($sharedTables.Count) " +
        "AND NOT EXISTS (SELECT 1 FROM [$name].sys.synonyms) THEN 1 ELSE 0 END"
    return (Invoke-SqlScalar $query) -eq "1"
}

# Database đã thêm bảng của 5 service (-SingleDatabase): db/25 không tách được vì bảng mới tham chiếu ma_giam_gias.
function Test-SingleDatabase([string]$name) {
    return (Invoke-SqlScalar "SELECT CASE WHEN OBJECT_ID(N'[$name].dbo.luot_dung_ma_giam_gias', N'U') IS NULL THEN 0 ELSE 1 END") -eq "1"
}

function Invoke-SchemaUpdate([string]$database) {
    $paths = foreach ($script in $scripts) { Resolve-ScriptPath $script }
    $batchPath = Join-Path ([IO.Path]::GetTempPath()) ("yuki-schema-" + [Guid]::NewGuid().ToString("N") + ".sql")
    try {
        # DDL và nội dung popup được cập nhật trong cùng một transaction.
        # GO tách các batch để bảng mới được tạo trước khi bổ sung cột/index.
        $batch = @("SET XACT_ABORT ON;", "BEGIN TRANSACTION;", "GO")
        foreach ($path in $paths) {
            $batch += ':r "' + $path + '"'
            $batch += "GO"
        }
        $batch += @("COMMIT TRANSACTION;", "GO")
        Set-Content -LiteralPath $batchPath -Value $batch -Encoding utf8

        Write-Host ("Applying schema updates (03..24) to " + $database + " on " + $Server)
        # -f 65001: đọc đúng tiếng Việt trong file và trong đường dẫn; -I: bảng có chỉ mục kèm điều kiện (db/31) đòi bật khi ghi.
        & $sqlcmd.Source -S $Server -d $database -E -C -b -I -f 65001 -i $batchPath
        if ($LASTEXITCODE -ne 0) {
            throw "Database update failed. The connection was closed without committing the transaction."
        }
    }
    finally {
        if (Test-Path -LiteralPath $batchPath) { Remove-Item -LiteralPath $batchPath }
    }
}

# Script bổ sung 31..33 trên một database. Gặp dữ liệu trùng/sai thì dừng, không tự sửa dữ liệu.
function Invoke-PerDatabaseScripts([string]$name) {
    foreach ($file in $perDatabaseScripts) {
        Write-Host "Running $file on $name"
        & $sqlcmd.Source -S $Server -d $name -E -C -b -I -f 65001 -i (Resolve-ScriptPath $file)
        if ($LASTEXITCODE -ne 0) { throw "$file failed on $name. No change was kept for that script; fix the data and run again." }
    }
}

# Tên database chỉ gồm chữ, số, gạch dưới (được ghép vào câu SQL).
$allNames = @($Database, $SourceDatabase, $WebDatabase, $CartDatabase, $PaymentDatabase, $UserDatabase, $CatalogDatabase, $OrderDatabase)
foreach ($name in $allNames) {
    if ($name -notmatch '^[A-Za-z0-9_]+$') { throw "Invalid database name: $name" }
}

if ($SingleDatabase -and $SplitDatabases) { throw "Choose either -SingleDatabase or -SplitDatabases, not both." }

# ---------------- Kiến trúc 1 database ----------------
if (-not $SplitDatabases) {
    if (-not (Test-Database $Database)) { throw "Database $Database does not exist on $Server. Restore db\YukiGamingStore.bak first." }
    if (-not (Test-Unsplit $Database)) {
        throw ("Database $Database has already been split (tables moved to other databases or synonyms present). " +
            "Schema 03..24 only applies to the shared database before splitting. " +
            "For the 6-database architecture run: .\scripts\Update-DatabaseSchema.ps1 -SplitDatabases")
    }
    if ($CheckOnly) { Write-Host "$Database exists and is not split: schema 03..24 and 31..33 can be applied."; exit 0 }
    Invoke-SchemaUpdate $Database
    if ($SingleDatabase) {
        Write-Host "Running $singleDatabaseScript on $Database"
        & $sqlcmd.Source -S $Server -d $Database -E -C -b -I -f 65001 -i (Resolve-ScriptPath $singleDatabaseScript)
        if ($LASTEXITCODE -ne 0) { throw "$singleDatabaseScript failed on $Database. No change was kept for that script." }
    }
    Invoke-PerDatabaseScripts $Database
    Write-Host "Database schema updates completed."
    if ($SingleDatabase -or (Test-SingleDatabase $Database)) {
        Write-Host "$Database has the tables of all 6 services: point the 6 connection strings to it to run the web."
    }
    else {
        Write-Warning ("$Database is NOT enough to run the web yet: kho_theo_don, luot_dung_ma_giam_gias and the new cart columns are missing. " +
            "Next step: run this script with -SplitDatabases (6 databases, default) or with -SingleDatabase (1 database).")
    }
    exit 0
}

# ---------------- Kiến trúc 6 database (Database per Service) ----------------
$targets = @($WebDatabase, $CartDatabase, $PaymentDatabase, $UserDatabase, $CatalogDatabase, $OrderDatabase)
if ($targets -contains $SourceDatabase) {
    throw "SourceDatabase ($SourceDatabase) must differ from the 6 split databases: splitting removes tables from $WebDatabase."
}
if (($targets | Select-Object -Unique).Count -ne $targets.Count) { throw "The 6 split databases must have different names." }

$webExists = Test-Database $WebDatabase
$webUnsplit = $webExists -and (Test-Unsplit $WebDatabase)
Write-Host "Server $Server - Database per Service status:"
Write-Host ("  {0,-26} {1}" -f $SourceDatabase, $(if (Test-Database $SourceDatabase) { "exists (source, read-only copy)" } else { "missing" }))
Write-Host ("  {0,-26} {1}" -f $WebDatabase, $(if (-not $webExists) { "missing -> copy from $SourceDatabase" } elseif ($webUnsplit) { "not split yet" } else { "split" }))
foreach ($name in @($CartDatabase, $PaymentDatabase, $UserDatabase, $CatalogDatabase, $OrderDatabase)) {
    Write-Host ("  {0,-26} {1}" -f $name, $(if (Test-Database $name) { "exists" } else { "missing -> created by 25..30" }))
}
if ($CheckOnly) { exit 0 }

if (-not $webExists -and -not (Test-Database $SourceDatabase)) {
    throw "Neither $WebDatabase nor $SourceDatabase exists. Restore db\YukiGamingStore.bak as $SourceDatabase first."
}

$notSplitYet = if ($webUnsplit) { $WebDatabase } elseif (-not $webExists) { $SourceDatabase } else { "" }
if ($notSplitYet -and (Test-SingleDatabase $notSplitYet)) {
    throw "$notSplitYet was prepared with -SingleDatabase and cannot be split. Restore db\YukiGamingStore.bak again first."
}

if (-not $Force) {
    Write-Host ""
    Write-Host "This will CHANGE databases on $Server :" -ForegroundColor Yellow
    if (-not $webExists) { Write-Host "  - copy $SourceDatabase to $WebDatabase (BACKUP COPY_ONLY + RESTORE; $SourceDatabase is not changed)" }
    if (-not $webExists -or $webUnsplit) { Write-Host "  - apply schema 03..24 to $WebDatabase" }
    Write-Host "  - run db\25..30: create/fill the 5 service databases, REMOVE moved tables and old synonyms from $WebDatabase"
    Write-Host "  - run db\31..33 on each of the 6 databases: add unique indexes (drop 3 old indexes they replace), CHECK constraints, don_hangs.cho_hoan_tat_huy and table don_hang_dang_tao"
    $answer = Read-Host "Continue? (y/N)"
    if ($answer -notin @("y", "Y")) { Write-Host "Cancelled, nothing changed."; exit 0 }
}

# 1. Sao chép database gốc thành database của WebMvc (database gốc không bị sửa).
if (-not $webExists) {
    Write-Host "Copying $SourceDatabase to $WebDatabase..."
    $copy = @"
SET NOCOUNT ON;
DECLARE @bak nvarchar(4000) = CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(4000)) + N'\${SourceDatabase}_to_${WebDatabase}.bak';
DECLARE @dir nvarchar(4000) = CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(4000));
DECLARE @dataName sysname = (SELECT name FROM sys.master_files WHERE database_id = DB_ID(N'$SourceDatabase') AND type = 0);
DECLARE @logName sysname = (SELECT name FROM sys.master_files WHERE database_id = DB_ID(N'$SourceDatabase') AND type = 1);
DECLARE @mdf nvarchar(4000) = @dir + N'$WebDatabase.mdf', @ldf nvarchar(4000) = @dir + N'${WebDatabase}_log.ldf';
BACKUP DATABASE [$SourceDatabase] TO DISK = @bak WITH COPY_ONLY, INIT, FORMAT;
RESTORE DATABASE [$WebDatabase] FROM DISK = @bak WITH MOVE @dataName TO @mdf, MOVE @logName TO @ldf;
"@
    & $sqlcmd.Source -S $Server -d master -E -C -b -Q $copy
    if ($LASTEXITCODE -ne 0) { throw "Copying $SourceDatabase to $WebDatabase failed." }
    $webUnsplit = Test-Unsplit $WebDatabase
    if (-not $webUnsplit) { throw "$SourceDatabase is not a complete shared database (missing tables or has synonyms)." }
}

# 2. Đồng bộ schema 03..24 trên database chung, trước khi tách.
if ($webUnsplit) {
    Invoke-SchemaUpdate $WebDatabase
}
else {
    Write-Host "$WebDatabase is already (partly) split: skipping schema 03..24 (it was applied before splitting)."
}

# 3. Tách database 25..30.
foreach ($step in $splitScripts) {
    $path = Resolve-ScriptPath $step.File
    $vars = @("NguonDb=$WebDatabase") + (& $step.Vars)
    Write-Host ("Running " + $step.File + " (" + ($vars -join ", ") + ")")
    & $sqlcmd.Source -S $Server -E -C -b -I -f 65001 -v @vars -i $path
    if ($LASTEXITCODE -ne 0) { throw "$($step.File) failed. Fix the error and run this script again (each step is safe to re-run)." }
}

# 3b. Script bổ sung 31..33 trên từng database.
foreach ($name in $targets) { Invoke-PerDatabaseScripts $name }

# 4. Kiểm tra kết quả: mỗi bảng chính nằm ở đúng database của service sở hữu.
$expected = @(
    @($CartDatabase, "ma_giam_gias"), @($CartDatabase, "gio_hangs"), @($PaymentDatabase, "thanh_toans"),
    @($UserDatabase, "tai_khoans"), @($CatalogDatabase, "san_phams"), @($CatalogDatabase, "kho_theo_don"),
    @($OrderDatabase, "don_hangs")
)
$missing = foreach ($pair in $expected) {
    if ((Invoke-SqlScalar "SELECT CASE WHEN OBJECT_ID(N'[$($pair[0])].dbo.$($pair[1])', N'U') IS NULL THEN 0 ELSE 1 END") -ne "1") { "$($pair[0]).$($pair[1])" }
}
if ($missing) { throw "Split finished but tables are missing: $($missing -join ', ')" }
$synonyms = Invoke-SqlScalar "SELECT COUNT(*) FROM [$WebDatabase].sys.synonyms"
if ($synonyms -ne "0") { Write-Warning "$WebDatabase still has $synonyms synonyms (WebMvc does not need any)." }
Write-Host "Database per Service ready: 6 databases, $WebDatabase has $synonyms synonyms (WebMvc reads products/orders through the APIs)."
Write-Host "Connection strings in appsettings.json of this branch already point to these names."
