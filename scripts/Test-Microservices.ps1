param(
    [string]$WebUrl = "https://localhost:7268",
    [string]$GatewayUrl = "http://127.0.0.1:5190",
    # Khóa nội bộ mặc định khi chạy Development (xem src/Shared/InternalApiKey.cs).
    [string]$InternalApiKey = "yuki-dev-internal-key-chi-dung-khi-phat-trien"
)

$ErrorActionPreference = "Stop"
$apiHeaders = @{ "X-Internal-Api-Key" = $InternalApiKey }
$results = [System.Collections.Generic.List[object]]::new()

function Add-Check {
    param(
        [string]$Name,
        [scriptblock]$Action
    )

    try {
        & $Action
        $results.Add([PSCustomObject]@{ Check = $Name; Result = "PASS"; Detail = "OK" })
    }
    catch {
        $results.Add([PSCustomObject]@{ Check = $Name; Result = "FAIL"; Detail = $_.Exception.Message })
    }
}

$services = [ordered]@{
    CatalogService = "http://127.0.0.1:5180/health"
    CartService = "http://127.0.0.1:5200/health"
    OrderService = "http://127.0.0.1:5210/health"
    PaymentService = "http://127.0.0.1:5220/health"
    UserService = "http://127.0.0.1:5230/health"
}

foreach ($service in $services.GetEnumerator()) {
    Add-Check $service.Key {
        $response = Invoke-WebRequest -Uri $service.Value
        if ($response.StatusCode -ne 200) { throw "HTTP $($response.StatusCode)" }
    }
}

Add-Check "ApiGateway" {
    $response = Invoke-WebRequest -Uri "$GatewayUrl/health"
    if ($response.StatusCode -ne 200) { throw "HTTP $($response.StatusCode)" }
}

Add-Check "ApiGateway service health" {
    $response = Invoke-WebRequest -Uri "$GatewayUrl/health/services"
    $json = $response.Content | ConvertFrom-Json
    if ($response.StatusCode -ne 200 -or $json.status -ne "Healthy") {
        throw "One or more downstream services are unhealthy"
    }
}

Add-Check "Gateway Catalog route" {
    $response = Invoke-WebRequest -Uri "$GatewayUrl/api/catalog/products?page=1&pageSize=1" -Headers $apiHeaders
    if ($response.StatusCode -ne 200 -or -not $response.Headers["X-Yuki-Gateway"]) {
        throw "Catalog route did not pass through Gateway"
    }
}

Add-Check "Gateway Cart route" {
    $body = @{ items = @(); couponCode = $null; couponDiscount = 0 } | ConvertTo-Json
    $response = Invoke-WebRequest -Uri "$GatewayUrl/api/cart/totals" -Method Post -ContentType "application/json" -Body $body -Headers $apiHeaders
    if ($response.StatusCode -ne 200 -or -not $response.Headers["X-Yuki-Gateway"]) {
        throw "Cart route did not pass through Gateway"
    }
}

Add-Check "Gateway Order route" {
    $response = Invoke-WebRequest -Uri "$GatewayUrl/api/orders/user/0" -Headers $apiHeaders
    if ($response.StatusCode -ne 200 -or -not $response.Headers["X-Yuki-Gateway"]) {
        throw "Order route did not pass through Gateway"
    }
}

Add-Check "Gateway Payment route" {
    $body = @{ orderId = 0; gateway = "cod"; amount = 0 } | ConvertTo-Json
    $response = Invoke-WebRequest -Uri "$GatewayUrl/api/payments" -Method Post -ContentType "application/json" -Body $body -Headers $apiHeaders
    $json = $response.Content | ConvertFrom-Json
    if ($response.StatusCode -ne 200 -or $json.success -or -not $response.Headers["X-Yuki-Gateway"]) {
        throw "Payment validation route did not behave as expected"
    }
}

Add-Check "Gateway User route" {
    $body = @{ email = "smoke-test-not-found@example.com"; password = "Password@123" } | ConvertTo-Json
    $response = Invoke-WebRequest -Uri "$GatewayUrl/api/users/login" -Method Post -ContentType "application/json" -Body $body -Headers $apiHeaders
    $json = $response.Content | ConvertFrom-Json
    if ($response.StatusCode -ne 200 -or $json.success -or -not $response.Headers["X-Yuki-Gateway"]) {
        throw "User validation route did not behave as expected"
    }
}

Add-Check "Gateway rejects calls without internal key" {
    $response = Invoke-WebRequest -Uri "$GatewayUrl/api/users/1" -SkipHttpErrorCheck
    if ($response.StatusCode -ne 401) {
        throw "Expected 401 without X-Internal-Api-Key, got HTTP $($response.StatusCode)"
    }
}

Add-Check "WebMvc products" {
    $response = Invoke-WebRequest -Uri "$WebUrl/products" -SkipCertificateCheck
    if ($response.StatusCode -ne 200 -or $response.Headers["X-Catalog-Source"] -ne "ApiGateway") {
        throw "Products page is not using ApiGateway"
    }
}

Add-Check "WebMvc cart" {
    $response = Invoke-WebRequest -Uri "$WebUrl/gio-hang" -SkipCertificateCheck
    if ($response.StatusCode -ne 200 -or $response.Headers["X-Cart-Source"] -ne "ApiGateway") {
        throw "Cart page is not using ApiGateway"
    }
}

$results | Format-Table -AutoSize
$failed = @($results | Where-Object Result -eq "FAIL")
if ($failed.Count -gt 0) {
    Write-Error "$($failed.Count) smoke test(s) failed."
    exit 1
}

Write-Host "All microservices smoke tests passed." -ForegroundColor Green
