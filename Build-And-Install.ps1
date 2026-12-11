param(
    [Parameter(Mandatory=$true)][string]$GameDir,
    [switch]$Install
)
$ErrorActionPreference = 'Stop'
$GameDir = (Resolve-Path -LiteralPath $GameDir).Path
$managed = Join-Path $GameDir 'ShrimpBattle_Data\Managed'
$core = Join-Path $GameDir 'BepInEx\core'
$required = @(
    (Join-Path $GameDir 'ShrimpBattle.exe'),
    (Join-Path $managed 'Assembly-CSharp.dll'),
    (Join-Path $managed 'UnityEngine.CoreModule.dll'),
    (Join-Path $managed 'UnityEngine.IMGUIModule.dll'),
    (Join-Path $managed 'UnityEngine.Physics2DModule.dll'),
    (Join-Path $managed 'Unity.InputSystem.dll'),
    (Join-Path $core 'BepInEx.dll'),
    (Join-Path $core '0Harmony.dll')
)
# ゲームの版と依存DLLが一致しているかを確認する。
foreach ($path in $required) { if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing: $path" } }
$hash = (Get-FileHash -LiteralPath (Join-Path $managed 'Assembly-CSharp.dll') -Algorithm SHA256).Hash.ToLowerInvariant()
# 実行時と同じ定義から許可ハッシュを読み取る。未解析版のチェックを解除しない。
$compatibilitySource = Join-Path $PSScriptRoot 'src\GameCompatibility.cs'
$source = Get-Content -LiteralPath $compatibilitySource -Raw
$supportedHashes = @([regex]::Matches($source, 'public const string (?:PreviousHash|CurrentHash) = "([0-9a-f]{64})";') |
    ForEach-Object { $_.Groups[1].Value })
if ($supportedHashes.Count -ne 2 -or $hash -notin $supportedHashes) { throw "Unsupported game DLL: $hash" }
Write-Host "Verified supported game DLL: $hash"
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '.NET SDK is required.' }
# ルールの単体テストに通ったときだけMODをビルドする。
$testProject = Join-Path $PSScriptRoot 'tests\Rules.Tests.csproj'
& dotnet run --project $testProject -c Release
if ($LASTEXITCODE -ne 0) { throw 'Rules tests failed.' }
$project = Join-Path $PSScriptRoot 'src\BattleShrimpPlus.csproj'
& dotnet build $project -c Release "-p:GameDir=$GameDir"
if ($LASTEXITCODE -ne 0) { throw 'MOD build failed.' }
$dll = Join-Path $PSScriptRoot 'src\bin\Release\netstandard2.1\BattleShrimpPlus.dll'
if (-not (Test-Path -LiteralPath $dll)) { throw 'Build output missing.' }
if ($Install) {
    if (Get-Process ShrimpBattle -ErrorAction SilentlyContinue) { throw 'Close ShrimpBattle first.' }
    $target = Join-Path $GameDir 'BepInEx\plugins\BattleShrimpPlus'
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    $dest = Join-Path $target 'BattleShrimpPlus.dll'
    if (Test-Path -LiteralPath $dest) { Copy-Item -LiteralPath $dest -Destination "$dest.bak" -Force }
    Copy-Item -LiteralPath $dll -Destination $dest -Force
    Write-Host "Installed: $dest"
} else { Write-Host "Built: $dll" }
