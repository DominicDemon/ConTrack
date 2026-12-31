# Format the whole project with the shared rules (.editorconfig). See DINH-DANG-CODE.md.
#   .\scripts\format.ps1          rewrite the files
#   .\scripts\format.ps1 -Check   only report files that are not formatted (exit code 1)
param([switch]$Check)

$source = Split-Path $PSScriptRoot -Parent
Push-Location $source
$failed = @()
try {
    Write-Host '== Backend (CSharpier)'
    dotnet tool restore | Out-Null
    $mode = if ($Check) { 'check' } else { 'format' }
    dotnet csharpier $mode .
    if ($LASTEXITCODE -ne 0) { $failed += 'Backend' }

    Write-Host '== Web (Prettier)'
    $prettier = Join-Path $source 'SystemAdmin\node_modules\prettier\bin\prettier.cjs'
    if (Test-Path $prettier) {
        $mode = if ($Check) { '--list-different' } else { '--write' }
        node $prettier $mode --log-level warn 'SystemAdmin/**/*.{ts,tsx,mjs,css}' 'Frontend/**/*.{ts,tsx,mjs,css}' 'Shared/**/*.{ts,tsx,css}'
        if ($LASTEXITCODE -ne 0) { $failed += 'Web' }
    }
    else {
        Write-Host 'Prettier is missing: run "npm install" in SystemAdmin first.'
        $failed += 'Web'
    }

    Write-Host '== App (dart format)'
    if (Get-Command dart -ErrorAction SilentlyContinue) {
        Push-Location flutter
        if ($Check) { dart format --output=none --set-exit-if-changed lib test } else { dart format lib test }
        if ($LASTEXITCODE -ne 0) { $failed += 'App' }
        Pop-Location
    }
    else { Write-Host 'Flutter is not installed on this machine, skipped.' }

    if ($Check) {
        Write-Host '== Code map (BAN-DO-CODE.md)'
        node scripts/check-code-map.mjs
        if ($LASTEXITCODE -ne 0) { $failed += 'Code map' }
    }
}
finally { Pop-Location }

if ($failed) { Write-Host "Not done: $($failed -join ', ')"; exit 1 }
Write-Host 'Done.'
