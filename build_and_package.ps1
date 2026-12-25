$ErrorActionPreference = 'Stop'

$Root = 'D:\server panal'
$SrcRoot = 'C:\Users\vn215\.gemini\antigravity\scratch\LocalServer'
$DistRoot = Join-Path $Root 'dist'
$OldAppDist = Join-Path $DistRoot 'LocalServer'
$AppDist = Join-Path $DistRoot 'vngpServer'
$Downloads = Join-Path $Root 'downloads'
$BillCraftSrc = 'D:\BillCraft_Pro'

Write-Host "=== Syncing source, installer, docs, tests, licenses to $Root ==="
foreach ($folder in @('src', 'installer', 'docs', 'tests', 'LICENSES')) {
    $src = Join-Path $SrcRoot $folder
    $dst = Join-Path $Root $folder
    if (Test-Path $src) {
        New-Item -ItemType Directory -Path $dst -Force | Out-Null
        Copy-Item -Path "$src\*" -Destination $dst -Recurse -Force
    }
}
Copy-Item (Join-Path $SrcRoot 'build_and_package.ps1') -Destination (Join-Path $Root 'build_and_package.ps1') -Force

# Reuse already-extracted server runtime directories if migrating from dist\LocalServer
if ((Test-Path $OldAppDist) -and -not (Test-Path $AppDist)) {
    Write-Host "=== Migrating dist\LocalServer -> dist\vngpServer ==="
    Move-Item -Path $OldAppDist -Destination $AppDist
    foreach ($oldBin in @('LocalServer.exe','LocalServer.dll','LocalServer.deps.json','LocalServer.pdb','LocalServer.runtimeconfig.json')) {
        $p = Join-Path $AppDist $oldBin
        if (Test-Path $p) { Remove-Item $p -Force }
    }
}

$dotnetSys = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
$dotnetUser = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnet = if (Test-Path $dotnetSys) { $dotnetSys } elseif (Test-Path $dotnetUser) { $dotnetUser } else { 'dotnet' }

Write-Host "=== Publishing vngpServer WPF (.NET 8 self-contained win-x64) ==="
New-Item -ItemType Directory -Path $AppDist -Force | Out-Null
& $dotnet publish (Join-Path $Root 'src\LocalServer\LocalServer.csproj') -c Release -r win-x64 --self-contained true -p:DebugType=none -p:DebugSymbols=false -o $AppDist
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

Write-Host "=== Extracting bundled server binaries (if needed) ==="
$tempExtract = Join-Path $Root 'temp_extract'
if (Test-Path $tempExtract) { Remove-Item $tempExtract -Recurse -Force }
New-Item -ItemType Directory -Path $tempExtract -Force | Out-Null

$apacheZip = Get-ChildItem $Downloads -Filter 'httpd-*.zip' | Select-Object -First 1
if ($apacheZip) {
    $apTarget = Join-Path $AppDist 'apache'
    if (-not (Test-Path (Join-Path $apTarget 'bin\httpd.exe'))) {
        Write-Host "Extracting $($apacheZip.Name)..."
        $apStage = Join-Path $tempExtract 'apache'
        Expand-Archive -Path $apacheZip.FullName -DestinationPath $apStage -Force
        $apInner = Get-ChildItem $apStage -Directory | Where-Object { $_.Name -like 'Apache*' } | Select-Object -First 1
        if (-not $apInner) { $apInner = Get-Item $apStage }
        New-Item -ItemType Directory -Path $apTarget -Force | Out-Null
        Copy-Item "$($apInner.FullName)\*" -Destination $apTarget -Recurse -Force
    }
}

$phpZips = Get-ChildItem $Downloads -Filter 'php-*.zip' | Sort-Object Name
$phpVersionsDir = Join-Path $AppDist 'php-versions'
New-Item -ItemType Directory -Path $phpVersionsDir -Force | Out-Null
$latestPhpDir = $null
foreach ($pz in $phpZips) {
    if ($pz.Name -match 'php-(\d+\.\d+)') {
        $ver = $Matches[1]
        $verDir = Join-Path $phpVersionsDir $ver
        if (-not (Test-Path (Join-Path $verDir 'php.exe'))) {
            Write-Host "Extracting PHP $ver ($($pz.Name))..."
            New-Item -ItemType Directory -Path $verDir -Force | Out-Null
            Expand-Archive -Path $pz.FullName -DestinationPath $verDir -Force
        }
        $latestPhpDir = $verDir
    }
}
if ($latestPhpDir -and -not (Test-Path (Join-Path $AppDist 'php\php.exe'))) {
    $phpActive = Join-Path $AppDist 'php'
    New-Item -ItemType Directory -Path $phpActive -Force | Out-Null
    Copy-Item "$latestPhpDir\*" -Destination $phpActive -Recurse -Force
}

$mysqlZip = Get-ChildItem $Downloads -Filter 'mysql-*.zip' | Select-Object -First 1
if ($mysqlZip) {
    $myTarget = Join-Path $AppDist 'mysql'
    if (-not (Test-Path (Join-Path $myTarget 'bin\mysqld.exe'))) {
        Write-Host "Extracting $($mysqlZip.Name)..."
        $myStage = Join-Path $tempExtract 'mysql'
        Expand-Archive -Path $mysqlZip.FullName -DestinationPath $myStage -Force
        $myInner = Get-ChildItem $myStage -Directory | Select-Object -First 1
        New-Item -ItemType Directory -Path $myTarget -Force | Out-Null
        Copy-Item "$($myInner.FullName)\*" -Destination $myTarget -Recurse -Force
    }
}

$pmaZip = Get-ChildItem $Downloads -Filter 'phpMyAdmin-*.zip' | Select-Object -First 1
if ($pmaZip) {
    $pmaTarget = Join-Path $AppDist 'phpmyadmin'
    if (-not (Test-Path (Join-Path $pmaTarget 'index.php'))) {
        Write-Host "Extracting $($pmaZip.Name)..."
        $pmaStage = Join-Path $tempExtract 'pma'
        Expand-Archive -Path $pmaZip.FullName -DestinationPath $pmaStage -Force
        $pmaInner = Get-ChildItem $pmaStage -Directory | Select-Object -First 1
        New-Item -ItemType Directory -Path $pmaTarget -Force | Out-Null
        Copy-Item "$($pmaInner.FullName)\*" -Destination $pmaTarget -Recurse -Force
    }
}

if (Test-Path $tempExtract) { Remove-Item $tempExtract -Recurse -Force }

foreach ($d in @('htdocs', 'data\mysql', 'config', 'logs', 'temp\sessions', 'backups')) {
    New-Item -ItemType Directory -Path (Join-Path $AppDist $d) -Force | Out-Null
}

Write-Host "=== Populating htdocs with BillCraft_Pro ==="
$htdocsDist = Join-Path $AppDist 'htdocs'
Get-ChildItem $htdocsDist -Force | Remove-Item -Recurse -Force
if (Test-Path $BillCraftSrc) {
    Get-ChildItem $BillCraftSrc -Force | Where-Object { $_.Name -ne '.git' } | ForEach-Object {
        Copy-Item -Path $_.FullName -Destination $htdocsDist -Recurse -Force
    }
    $accCfg = Join-Path $htdocsDist 'bill\account_db_config.php'
    if (Test-Path $accCfg) {
        $cfgText = Get-Content $accCfg -Raw -Encoding UTF8
        if ($cfgText -match "'localhost'" -and $cfgText -match '20184') {
            $cfgText = $cfgText -replace "(\?\:\s*)20184\b", '${1}3306'
            [IO.File]::WriteAllText($accCfg, $cfgText, (New-Object System.Text.UTF8Encoding($false)))
        }
    }
}

Copy-Item (Join-Path $Root 'LICENSES\THIRD_PARTY_LICENSES.txt') -Destination (Join-Path $AppDist 'THIRD_PARTY_LICENSES.txt') -Force

Write-Host "=== Stripping debug symbols, static libs & runtime test leftovers ==="
foreach ($oldBin in @('createdump.exe')) {
    $p = Join-Path $AppDist $oldBin
    if (Test-Path $p) { Remove-Item $p -Force }
}
foreach ($lang in @('cs','de','es','fr','it','ja','ko','pl','pt-BR','ru','tr','zh-Hans','zh-Hant')) {
    $lp = Join-Path $AppDist $lang
    if (Test-Path $lp) { Remove-Item $lp -Recurse -Force }
}
# Remove MySQL debug PDBs, debug plugins, headers, and C/C++ static compile-time libs (not needed at runtime)
Get-ChildItem -Path $AppDist -Recurse -File -Filter '*.pdb' -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
foreach ($deadDir in @('mysql\lib\plugin\debug', 'mysql\include')) {
    $dp = Join-Path $AppDist $deadDir
    if (Test-Path $dp) { Remove-Item $dp -Recurse -Force -ErrorAction SilentlyContinue }
}
foreach ($deadLib in @('mysql\lib\mysqlclient.lib', 'mysql\lib\libmysql.lib', 'mysql\lib\mysqlservices.lib')) {
    $dlp = Join-Path $AppDist $deadLib
    if (Test-Path $dlp) { Remove-Item $dlp -Force -ErrorAction SilentlyContinue }
}
Write-Host "=== Building Slim On-Demand Folder (no bundled Apache/PHP/MySQL/phpMyAdmin) ==="
$SlimDist = Join-Path $DistRoot 'vngpServer-Slim'
if (Test-Path $SlimDist) { Remove-Item $SlimDist -Recurse -Force }
New-Item -ItemType Directory -Path $SlimDist -Force | Out-Null
$skipDirs = @('apache','php','php-versions','mysql','phpmyadmin','data','backups','logs','temp','tools','cs','de','es','fr','it','ja','ko','pl','pt-BR','ru','tr','zh-Hans','zh-Hant')
Get-ChildItem -Path $AppDist -Force | ForEach-Object {
    if ($_.PSIsContainer) {
        if ($skipDirs -notcontains $_.Name) {
            Copy-Item -Path $_.FullName -Destination (Join-Path $SlimDist $_.Name) -Recurse -Force
        }
    } elseif ($_.Name -ne 'settings.json' -and $_.Name -ne 'createdump.exe' -and $_.Extension -ne '.pdb') {
        Copy-Item -Path $_.FullName -Destination (Join-Path $SlimDist $_.Name) -Force
    }
}
foreach ($d in @('apache','php','php-versions','mysql','phpmyadmin','tools','data\mysql','config','logs','temp\sessions','temp\opcache','backups')) {
    New-Item -ItemType Directory -Path (Join-Path $SlimDist $d) -Force | Out-Null
}

Write-Host "=== Creating Slim Portable ZIP (On-Demand Downloader Edition) ==="
$slimZip = Join-Path $DistRoot 'vngpServer-Slim-1.0.0.zip'
if (Test-Path $slimZip) { Remove-Item $slimZip -Force }
Push-Location $DistRoot
try {
    & tar.exe -a -c -f $slimZip vngpServer-Slim
} finally {
    Pop-Location
}

Write-Host "=== Building Slim Setup Installer via Inno Setup ==="
$isccSys = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
$isccUser = Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'
$iscc = if (Test-Path $isccSys) { $isccSys } elseif (Test-Path $isccUser) { $isccUser } else { $null }
if ($iscc -and (Test-Path $iscc)) {
    & $iscc (Join-Path $Root 'installer\LocalServer.iss')
    if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE" }
    $setupBuilt = Join-Path $DistRoot 'vngpServer-Setup-1.0.0.exe'
    if (Test-Path $setupBuilt) {
        Copy-Item $setupBuilt (Join-Path $DistRoot 'Setup.exe') -Force
    }
} else {
    Write-Warning "Inno Setup 6 not found at $iscc; skipping Setup.exe build."
}

Write-Host "=== Build Complete ==="
Get-ChildItem $DistRoot | Select-Object Name, Length
