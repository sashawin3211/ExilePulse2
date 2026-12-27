param(
    [Parameter(Mandatory = $true)]
    [string]$Version,

    [string]$Notes = "Обновление ExilePulse 2"
)

$ErrorActionPreference = "Stop"
$cleanVer = $Version.TrimStart('v', 'V')
$tag = "v$cleanVer"

Push-Location $PSScriptRoot
$tempPublish = Join-Path $env:TEMP ("ExilePulse2_Release_" + [Guid]::NewGuid().ToString("N"))
$tempDelta = Join-Path $env:TEMP ("ExilePulse2_Delta_" + [Guid]::NewGuid().ToString("N"))
$tempFxDep = Join-Path $env:TEMP ("ExilePulse2_FxDep_" + [Guid]::NewGuid().ToString("N"))
$zipPath = Join-Path $env:TEMP "ExilePulse2-win-x64.zip"
$deltaZipPath = Join-Path $env:TEMP "delta-patch-net10.zip"
$fxDepZipPath = Join-Path $env:TEMP "fxdep-patch-net10.zip"

try {
    foreach ($proj in @("src\ExilePulse2.Core\ExilePulse2.Core.csproj", "src\ExilePulse2.App\ExilePulse2.App.csproj")) {
        $xml = Get-Content $proj -Raw
        $xml = $xml -replace '<Version>[^<]+</Version>', "<Version>$cleanVer</Version>"
        $xml = $xml -replace '<AssemblyVersion>[^<]+</AssemblyVersion>', "<AssemblyVersion>$cleanVer.0</AssemblyVersion>"
        $xml = $xml -replace '<FileVersion>[^<]+</FileVersion>', "<FileVersion>$cleanVer.0</FileVersion>"
        Set-Content $proj $xml -Encoding UTF8 -NoNewline
    }

    Write-Host "1/4 Запуск тестов..." -ForegroundColor Cyan
    dotnet test ExilePulse2.sln -c Release --filter "FullyQualifiedName!~LiveApi_Integration"

    Write-Host "2/4 Обновление локального bin-app..." -ForegroundColor Cyan
    Stop-Process -Name "ExilePulse2" -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 400
    dotnet publish src\ExilePulse2.App\ExilePulse2.App.csproj `
        -c Release `
        -p:Version=$cleanVer `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -p:SatelliteResourceLanguages=en%3Bru `
        -o bin-app `
        --no-self-contained

    Write-Host "3/4 Сборка полного архива (для новых установок) и лёгких дельта-патчей (~0.4 МБ для автообновления)..." -ForegroundColor Cyan
    dotnet publish src\ExilePulse2.App\ExilePulse2.App.csproj `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:Version=$cleanVer `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -p:SatelliteResourceLanguages=en%3Bru `
        -o $tempPublish

    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path "$tempPublish\*" -DestinationPath $zipPath -CompressionLevel Optimal -Force

    # Build ~400 KB delta patch for existing self-contained installs (already have .NET 10 runtime DLLs on disk)
    New-Item -ItemType Directory -Path $tempDelta | Out-Null
    Get-ChildItem -Path $tempPublish -Filter "ExilePulse2*" -File | Where-Object { $_.Extension -ne ".pdb" } | Copy-Item -Destination $tempDelta
    if (Test-Path $deltaZipPath) { Remove-Item $deltaZipPath -Force }
    Compress-Archive -Path "$tempDelta\*" -DestinationPath $deltaZipPath -CompressionLevel Optimal -Force

    # Build ~400 KB delta patch for framework-dependent installs
    New-Item -ItemType Directory -Path $tempFxDep | Out-Null
    Get-ChildItem -Path "bin-app" -Filter "ExilePulse2*" -File | Where-Object { $_.Extension -ne ".pdb" } | Copy-Item -Destination $tempFxDep
    if (Test-Path $fxDepZipPath) { Remove-Item $fxDepZipPath -Force }
    Compress-Archive -Path "$tempFxDep\*" -DestinationPath $fxDepZipPath -CompressionLevel Optimal -Force

    Write-Host "4/4 Отправка кода и публикация GitHub Release $tag..." -ForegroundColor Cyan
    git add -A
    git commit -m "Release $tag - $Notes"
    git tag -f $tag
    git push origin main
    git push origin $tag --force

    $existing = gh release view $tag 2>$null
    if ($LASTEXITCODE -eq 0) {
        gh release upload $tag $zipPath $deltaZipPath $fxDepZipPath --clobber
    } else {
        gh release create $tag $zipPath $deltaZipPath $fxDepZipPath --title "ExilePulse 2 $tag" --notes $Notes
    }

    Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{
        CommandLine      = (Join-Path $PSScriptRoot "bin-app\ExilePulse2.exe")
        CurrentDirectory = (Join-Path $PSScriptRoot "bin-app")
    } | Out-Null

    $fullMb = [Math]::Round((Get-Item $zipPath).Length / 1MB, 1)
    $deltaKb = [Math]::Round((Get-Item $deltaZipPath).Length / 1KB, 0)
    Write-Host "Готово! Релиз $tag опубликован (полный архив: $fullMb МБ, дельта-автоапдейт: $deltaKb КБ)." -ForegroundColor Green
}
finally {
    foreach ($p in @($tempPublish, $tempDelta, $tempFxDep, $zipPath, $deltaZipPath, $fxDepZipPath)) {
        if (Test-Path $p) { Remove-Item $p -Recurse -Force -ErrorAction SilentlyContinue }
    }
    Pop-Location
}
