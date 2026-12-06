param(
    [string]$Server = "localhost",
    [string]$Database = "YukiGamingStore"
)

$ErrorActionPreference = "Stop"
$sqlcmd = Get-Command sqlcmd -ErrorAction Stop
$repositoryRoot = Split-Path -Parent $PSScriptRoot

# Chỉ cập nhật database đã được dựng. Không chạy lại schema/data gốc hoặc đổi hạn coupon.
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

# Kiểm tra đủ file trước khi thực hiện bất kỳ cập nhật nào.
$paths = foreach ($script in $scripts) {
    $path = Join-Path $repositoryRoot ("db\" + $script)
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Missing database script: $script"
    }
    $path
}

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

    Write-Host ("Applying schema updates to " + $Database + " on " + $Server)
    & $sqlcmd.Source -S $Server -d $Database -E -C -b -i $batchPath
    if ($LASTEXITCODE -ne 0) {
        throw "Database update failed. The connection was closed without committing the transaction."
    }
}
finally {
    if (Test-Path -LiteralPath $batchPath) {
        Remove-Item -LiteralPath $batchPath
    }
}

Write-Host "Database schema updates completed."
