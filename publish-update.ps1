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
$zipPath = Join-Path $env:TEMP "ExilePulse2-win-x64.zip"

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
    dotnet publish src\ExilePulse2.App\ExilePulse2.App.csproj -c Release -o bin-app --no-self-contained

    Write-Host "3/4 Сборка автономного архива ExilePulse2-win-x64.zip (не требует .NET у пользователей)..." -ForegroundColor Cyan
    dotnet publish src\ExilePulse2.App\ExilePulse2.App.csproj `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:Version=$cleanVer `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -o $tempPublish

    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path "$tempPublish\*" -DestinationPath $zipPath -Force

    Write-Host "4/4 Отправка кода и публикация GitHub Release $tag..." -ForegroundColor Cyan
    git add -A
    git commit -m "Release $tag - $Notes"
    git tag -f $tag
    git push origin main
    git push origin $tag --force

    $existing = gh release view $tag 2>$null
    if ($LASTEXITCODE -eq 0) {
        gh release upload $tag $zipPath --clobber
    } else {
        gh release create $tag $zipPath --title "ExilePulse 2 $tag" --notes $Notes
    }

    Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{
        CommandLine      = (Join-Path $PSScriptRoot "bin-app\ExilePulse2.exe")
        CurrentDirectory = (Join-Path $PSScriptRoot "bin-app")
    } | Out-Null

    Write-Host "Готово! Релиз $tag опубликован — у всех пользователей сработает автообновление." -ForegroundColor Green
}
finally {
    if (Test-Path $tempPublish) { Remove-Item $tempPublish -Recurse -Force -ErrorAction SilentlyContinue }
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force -ErrorAction SilentlyContinue }
    Pop-Location
}
