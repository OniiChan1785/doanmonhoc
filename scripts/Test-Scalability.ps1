<#
.SYNOPSIS
  Đo tải và kiểm chứng khả năng mở rộng: CatalogService chạy 1 hoặc 2 instance sau ApiGateway (YARP).

.DESCRIPTION
  Kịch bản A: bắn đồng thời nhiều request GET danh sách sản phẩm qua Gateway, in số request thành công, tỉ lệ lỗi,
              thông lượng (req/s), độ trễ trung bình / P95 / Max và số request vào từng instance (header X-Instance-Id).
  Kịch bản B: (chế độ Scaled/Compare) tắt đột ngột instance 5181, đo các request ngay sau khi tắt, chờ health check
              rồi bắn tiếp, xác nhận mọi request chuyển sang 5180; bật lại 5181 và xác nhận được chia tải trở lại.
  Kịch bản C: -Mode Compare in bảng so sánh 1 instance và 2 instance.

  Script tự build và tự chạy CatalogService (5180, 5181) và ApiGateway (5190) rồi tự tắt đúng các tiến trình nó đã
  bật. Các cổng này phải đang trống (tắt Visual Studio trước). Dùng -UseRunning để đo trên dịch vụ bạn tự bật
  (khi đó bỏ qua kịch bản B vì script không tắt tiến trình của người khác).
  Chỉ gửi GET nên không ghi gì vào database. Chạy được bằng Windows PowerShell 5.1 và PowerShell 7.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\scripts\Test-Scalability.ps1 -Mode Compare
#>
param(
    [ValidateSet("Single", "Scaled", "Compare")]
    [string]$Mode = "Compare",
    [int]$Concurrency = 20,
    [int]$RequestsPerWorker = 5,
    [int]$Rounds = 1,
    [int]$FailoverRequests = 30,
    [int]$FailoverWaitSeconds = 7,
    [string]$Path = "/api/catalog/products?page=1&pageSize=12",
    [string]$GatewayUrl = "http://127.0.0.1:5190",
    # Mặc định lấy từ biến môi trường InternalApi__Key, không có thì dùng khóa Development (src/Shared/InternalApiKey.cs).
    [string]$InternalApiKey = $(if ($env:InternalApi__Key) { $env:InternalApi__Key } else { "yuki-dev-internal-key-chi-dung-khi-phat-trien" }),
    [switch]$UseRunning,
    [switch]$NoBuild,
    # Ghi thêm kết quả ra file Markdown (tiện chép vào báo cáo).
    [string]$ReportPath
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$catalogDir = Join-Path $root "src\YukiGamingStore.CatalogService"
$gatewayDir = Join-Path $root "src\YukiGamingStore.ApiGateway"
$logDir = Join-Path ([System.IO.Path]::GetTempPath()) "yuki-scalability"
New-Item -ItemType Directory -Force -Path $logDir | Out-Null

Add-Type -AssemblyName System.Net.Http
# Windows PowerShell 5.1 (.NET Framework) mặc định chỉ mở 2 kết nối song song tới một máy: nâng lên để đo đồng thời thật.
[System.Net.ServicePointManager]::DefaultConnectionLimit = [Math]::Max(100, $Concurrency * 2)
$client = New-Object System.Net.Http.HttpClient
$client.Timeout = [TimeSpan]::FromSeconds(15)

$started = @{}
$loadUrl = $GatewayUrl.TrimEnd("/") + $Path

function Write-Step([string]$Text) { Write-Host ""; Write-Host "== $Text" -ForegroundColor Cyan }

function Test-PortBusy([int]$Port) {
    [bool](Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue)
}

function Send-One([string]$Url) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $status = 0; $instance = "-"
    try {
        $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Get, $Url)
        $request.Headers.Add("X-Internal-Api-Key", $InternalApiKey)
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        $null = $response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
        $status = [int]$response.StatusCode
        $values = $null
        if ($response.Headers.TryGetValues("X-Instance-Id", [ref]$values)) { $instance = @($values)[0] }
        $response.Dispose()
    }
    catch { $status = 0 }
    $sw.Stop()
    [pscustomobject]@{ Status = $status; Ms = $sw.Elapsed.TotalMilliseconds; Instance = $instance }
}

function Wait-Healthy([string]$Url, [int]$TimeoutSeconds = 90) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if ((Send-One $Url).Status -eq 200) { return }
        Start-Sleep -Milliseconds 500
    }
    throw "Hết $TimeoutSeconds giây mà $Url chưa sẵn sàng. Xem log trong $logDir"
}

function Start-YukiProcess([string]$Name, [string]$Directory, [string]$Dll, [int]$Port, [string[]]$Extra = @()) {
    $arguments = @("bin/Debug/net10.0/$Dll", "--urls", "http://127.0.0.1:$Port") + $Extra
    $previous = $env:ASPNETCORE_ENVIRONMENT
    $env:ASPNETCORE_ENVIRONMENT = "Development"
    try {
        $process = Start-Process -FilePath "dotnet" -ArgumentList $arguments -WorkingDirectory $Directory -WindowStyle Hidden -PassThru `
            -RedirectStandardOutput (Join-Path $logDir "$Name.log") -RedirectStandardError (Join-Path $logDir "$Name.err.log")
    }
    finally { $env:ASPNETCORE_ENVIRONMENT = $previous }
    $started[$Name] = $process
    Write-Host "   bật $Name (PID $($process.Id), cổng $Port)"
}

function Stop-YukiProcess([string]$Name) {
    $process = $started[$Name]
    if ($null -eq $process) { return }
    if (-not $process.HasExited) {
        Stop-Process -Id $process.Id -Force -Confirm:$false
        $process.WaitForExit(10000) | Out-Null
    }
    $started.Remove($Name)
    Write-Host "   tắt $Name (PID $($process.Id))"
}

# Lần gọi đầu sau khi khởi động chậm (EF chuẩn bị truy vấn) nên gọi thử trước, không tính vào số đo.
function Invoke-WarmUp([int[]]$CatalogPorts) {
    foreach ($port in $CatalogPorts) {
        1..5 | ForEach-Object { $null = Send-One ("http://127.0.0.1:$port" + $Path) }
    }
    1..10 | ForEach-Object { $null = Send-One $loadUrl }
}

$worker = {
    param($Client, $Url, $Key, $Count)
    for ($i = 0; $i -lt $Count; $i++) {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $status = 0; $instance = "-"
        try {
            $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Get, $Url)
            $request.Headers.Add("X-Internal-Api-Key", $Key)
            $response = $Client.SendAsync($request).GetAwaiter().GetResult()
            $null = $response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
            $status = [int]$response.StatusCode
            $values = $null
            if ($response.Headers.TryGetValues("X-Instance-Id", [ref]$values)) { $instance = @($values)[0] }
            $response.Dispose()
        }
        catch { $status = 0 }
        $sw.Stop()
        [pscustomobject]@{ Status = $status; Ms = $sw.Elapsed.TotalMilliseconds; Instance = $instance }
    }
}

# Bắn $Workers luồng song song, mỗi luồng $PerWorker request liên tiếp. Trả về kết quả từng request và tổng thời gian.
function Invoke-Load([int]$Workers, [int]$PerWorker) {
    $pool = [runspacefactory]::CreateRunspacePool($Workers, $Workers)
    $pool.Open()
    $jobs = @()
    $results = New-Object System.Collections.Generic.List[object]
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    for ($w = 0; $w -lt $Workers; $w++) {
        $ps = [powershell]::Create()
        $ps.RunspacePool = $pool
        [void]$ps.AddScript($worker).AddArgument($client).AddArgument($loadUrl).AddArgument($InternalApiKey).AddArgument($PerWorker)
        $jobs += [pscustomobject]@{ PowerShell = $ps; Handle = $ps.BeginInvoke() }
    }
    foreach ($job in $jobs) {
        foreach ($item in $job.PowerShell.EndInvoke($job.Handle)) { $results.Add($item) }
        $job.PowerShell.Dispose()
    }
    $sw.Stop()
    $pool.Close(); $pool.Dispose()
    [pscustomobject]@{ Results = $results; Seconds = $sw.Elapsed.TotalSeconds }
}

function Measure-Load([string]$Label, [int]$Workers, [int]$PerWorker, [int]$Times = 1) {
    $all = New-Object System.Collections.Generic.List[object]
    $seconds = 0.0
    for ($r = 0; $r -lt $Times; $r++) {
        $run = Invoke-Load $Workers $PerWorker
        foreach ($item in $run.Results) { $all.Add($item) }
        $seconds += $run.Seconds
    }
    Get-Stats $Label $all $seconds
}

function Get-Stats([string]$Label, $Results, [double]$Seconds) {
    $count = $Results.Count
    $ok = @($Results | Where-Object { $_.Status -eq 200 }).Count
    $latencies = @($Results | ForEach-Object { $_.Ms } | Sort-Object)
    $p95Index = [Math]::Max(0, [int][Math]::Ceiling(0.95 * $count) - 1)
    $byInstance = $Results | Group-Object Instance | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Count)" }
    $errors = $Results | Where-Object { $_.Status -ne 200 } | Group-Object Status | ForEach-Object {
        $(if ($_.Name -eq "0") { "không kết nối" } else { "HTTP $($_.Name)" }) + " x$($_.Count)" }
    [pscustomobject]@{
        Label      = $Label
        Total      = $count
        Ok         = $ok
        ErrorPct   = if ($count) { [Math]::Round(100.0 * ($count - $ok) / $count, 1) } else { 0 }
        Seconds    = [Math]::Round($Seconds, 2)
        ReqPerSec  = if ($Seconds -gt 0) { [Math]::Round($count / $Seconds, 1) } else { 0 }
        AvgMs      = if ($count) { [Math]::Round(($latencies | Measure-Object -Average).Average, 1) } else { 0 }
        P95Ms      = if ($count) { [Math]::Round($latencies[$p95Index], 1) } else { 0 }
        MaxMs      = if ($count) { [Math]::Round($latencies[-1], 1) } else { 0 }
        ByInstance = ($byInstance -join ", ")
        Errors     = if ($errors) { ($errors -join ", ") } else { "" }
    }
}

function Show-Stats($Stats) {
    $Stats | Format-Table Label, Total, Ok, @{ N = "Lỗi %"; E = { $_.ErrorPct } }, @{ N = "Giây"; E = { $_.Seconds } },
        @{ N = "req/s"; E = { $_.ReqPerSec } }, @{ N = "Avg ms"; E = { $_.AvgMs } }, @{ N = "P95 ms"; E = { $_.P95Ms } },
        @{ N = "Max ms"; E = { $_.MaxMs } } -AutoSize | Out-Host
    foreach ($s in @($Stats)) {
        Write-Host ("   {0}: theo instance -> {1}{2}" -f $s.Label, $s.ByInstance, $(if ($s.Errors) { " | lỗi: $($s.Errors)" } else { "" }))
    }
}

$report = New-Object System.Collections.Generic.List[string]
$single = $null; $scaled = $null; $failover = @()

Write-Host "Test-Scalability: Mode=$Mode, $Concurrency luồng x $RequestsPerWorker request x $Rounds lượt, URL $loadUrl"

if (-not $UseRunning) {
    $busy = @(5180, 5181, 5190 | Where-Object { Test-PortBusy $_ })
    if ($busy.Count) {
        throw "Cổng $($busy -join ', ') đang được dùng. Hãy tắt Visual Studio / service đang chạy, hoặc thêm -UseRunning để đo trên dịch vụ đang chạy."
    }
    if (-not $NoBuild) {
        Write-Step "Build CatalogService và ApiGateway"
        foreach ($dir in $catalogDir, $gatewayDir) {
            & dotnet build $dir -p:UseAppHost=false -v q -nologo | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "Build lỗi: $dir" }
        }
    }
}

try {
    if ($Mode -in "Single", "Compare") {
        Write-Step "Kịch bản A1: 1 instance CatalogService (5180) sau Gateway"
        if (-not $UseRunning) {
            Start-YukiProcess "catalog-5180" $catalogDir "YukiGamingStore.CatalogService.dll" 5180
            Start-YukiProcess "gateway" $gatewayDir "YukiGamingStore.ApiGateway.dll" 5190
        }
        Wait-Healthy "http://127.0.0.1:5180/health"; Wait-Healthy "$GatewayUrl/health"
        Invoke-WarmUp @(5180)
        $single = Measure-Load "1 instance" $Concurrency $RequestsPerWorker $Rounds
        Show-Stats $single
        if (-not $UseRunning) { Stop-YukiProcess "gateway" }
    }

    if ($Mode -in "Scaled", "Compare") {
        Write-Step "Kịch bản A2: 2 instance CatalogService (5180, 5181), Gateway chia tải RoundRobin"
        if (-not $UseRunning) {
            if (-not $started.ContainsKey("catalog-5180")) { Start-YukiProcess "catalog-5180" $catalogDir "YukiGamingStore.CatalogService.dll" 5180 }
            Start-YukiProcess "catalog-5181" $catalogDir "YukiGamingStore.CatalogService.dll" 5181
            Start-YukiProcess "gateway" $gatewayDir "YukiGamingStore.ApiGateway.dll" 5190 @("--ScaleMode=true")
        }
        Wait-Healthy "http://127.0.0.1:5180/health"; Wait-Healthy "http://127.0.0.1:5181/health"; Wait-Healthy "$GatewayUrl/health"
        Invoke-WarmUp @(5180, 5181)
        $scaled = Measure-Load "2 instance" $Concurrency $RequestsPerWorker $Rounds
        Show-Stats $scaled

        if ($UseRunning) {
            Write-Host "   (-UseRunning: bỏ qua kịch bản B vì script không tắt tiến trình do bạn tự bật)"
        }
        else {
            Write-Step "Kịch bản B: tắt đột ngột instance 5181"
            Stop-YukiProcess "catalog-5181"
            $immediate = New-Object System.Collections.Generic.List[object]
            $sw = [System.Diagnostics.Stopwatch]::StartNew()
            1..10 | ForEach-Object { $immediate.Add((Send-One $loadUrl)) }
            $failover += Get-Stats "B1 ngay sau khi tắt" $immediate $sw.Elapsed.TotalSeconds
            Write-Host "   chờ $FailoverWaitSeconds giây để health check (5 giây/lần) loại 5181..."
            Start-Sleep -Seconds $FailoverWaitSeconds
            $workers = [Math]::Min(10, $FailoverRequests)
            $failover += Measure-Load "B2 sau health check" $workers ([int][Math]::Ceiling($FailoverRequests / $workers))
            $after = $failover[-1]
            $allTo5180 = $after.Ok -eq $after.Total -and $after.ByInstance -eq "catalog-5180=$($after.Total)"

            Write-Host "   bật lại 5181..."
            Start-YukiProcess "catalog-5181" $catalogDir "YukiGamingStore.CatalogService.dll" 5181
            Wait-Healthy "http://127.0.0.1:5181/health"
            1..5 | ForEach-Object { $null = Send-One ("http://127.0.0.1:5181" + $Path) }
            Start-Sleep -Seconds $FailoverWaitSeconds
            $failover += Measure-Load "B3 sau khi bật lại" 10 2
            $back = $failover[-1]
            $rebalanced = $back.Ok -eq $back.Total -and $back.ByInstance -match "catalog-5180" -and $back.ByInstance -match "catalog-5181"
            Show-Stats $failover
            Write-Host ("   Kết luận B: sau health check {0}; bật lại 5181 {1}." -f `
                $(if ($allTo5180) { "100% request vào catalog-5180, không lỗi" } else { "CHƯA đạt: còn lỗi hoặc còn request vào 5181" }),
                $(if ($rebalanced) { "thì được chia tải trở lại" } else { "nhưng CHƯA thấy chia tải lại" }))
        }
    }
}
finally {
    if (-not $UseRunning -and $started.Count) {
        Write-Step "Tắt các tiến trình script đã bật"
        foreach ($name in @($started.Keys)) { Stop-YukiProcess $name }
    }
    $client.Dispose()
}

if ($single -and $scaled) {
    Write-Step "Kịch bản C: so sánh 1 instance và 2 instance"
    $rows = @(
        @("Tổng request", $single.Total, $scaled.Total),
        @("Thành công (200)", $single.Ok, $scaled.Ok),
        @("Tỉ lệ lỗi %", $single.ErrorPct, $scaled.ErrorPct),
        @("Tổng thời gian (giây)", $single.Seconds, $scaled.Seconds),
        @("Thông lượng (req/s)", $single.ReqPerSec, $scaled.ReqPerSec),
        @("Độ trễ trung bình (ms)", $single.AvgMs, $scaled.AvgMs),
        @("P95 (ms)", $single.P95Ms, $scaled.P95Ms),
        @("Max (ms)", $single.MaxMs, $scaled.MaxMs),
        @("Theo instance", $single.ByInstance, $scaled.ByInstance)
    )
    $rows | ForEach-Object { [pscustomobject]@{ "Chỉ số" = $_[0]; "1 instance" = $_[1]; "2 instance" = $_[2] } } | Format-Table -AutoSize | Out-Host
    Write-Host "   Lưu ý: 2 instance chạy cùng một máy, dùng chung CPU và SQL Server, nên thông lượng không nhất thiết tăng gấp đôi."
}

if ($ReportPath) {
    $report.Add("# Kết quả Test-Scalability ($(Get-Date -Format 'yyyy-MM-dd HH:mm'))")
    $report.Add("")
    $report.Add("Tải: $Concurrency luồng x $RequestsPerWorker request x $Rounds lượt, ``GET $Path`` qua Gateway.")
    $report.Add("")
    $report.Add("| Lần đo | Tổng | 200 | Lỗi % | Giây | req/s | Avg ms | P95 ms | Max ms | Theo instance | Lỗi |")
    $report.Add("|---|---|---|---|---|---|---|---|---|---|---|")
    foreach ($s in @($single, $scaled) + $failover | Where-Object { $_ }) {
        $report.Add("| $($s.Label) | $($s.Total) | $($s.Ok) | $($s.ErrorPct) | $($s.Seconds) | $($s.ReqPerSec) | $($s.AvgMs) | $($s.P95Ms) | $($s.MaxMs) | $($s.ByInstance) | $($s.Errors) |")
    }
    [System.IO.File]::WriteAllLines($ReportPath, $report, (New-Object System.Text.UTF8Encoding($true)))
    Write-Host "Đã ghi kết quả ra $ReportPath"
}
