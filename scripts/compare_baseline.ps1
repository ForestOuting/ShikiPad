param(
    [string]$Baseline = "v5.6.0",
    [int]$Scenarios = 300,
    [int]$Ticks = 15000,
    # Same decision window for both builds (ms), for builds whose defaults differ.
    [int]$WindowMs = 0,
    # Keep Home and Mute released, for builds whose Home/Mute rules differ.
    [switch]$SkipHomeMute,
    # Keep R3 up while L3 is down, for builds whose L3+R3 chord rules differ.
    [switch]$SkipStickChord
)

# Replays the same seeded controller timelines through the mapper of a baseline
# release and of the current source, then compares every keyboard/mouse event.
# Modes 0 and 1 must match; mode 2 is a control that differs when hold rules change.

$ErrorActionPreference = "Stop"
$env:SHIKIPAD_REPLAY_WINDOW_MS = if ($WindowMs -gt 0) { "$WindowMs" } else { "" }
$env:SHIKIPAD_REPLAY_SKIP_HOME_MUTE = if ($SkipHomeMute) { "1" } else { "" }
$env:SHIKIPAD_REPLAY_SKIP_STICK_CHORD = if ($SkipStickChord) { "1" } else { "" }
$root = Split-Path -Parent $PSScriptRoot
$tool = Join-Path $root "tests\ShikiPad.BaselineReplay"
$work = Join-Path $tool ".work"
$baselineSource = Join-Path $work "baseline"

git -C $root rev-parse --verify --quiet "$Baseline^{commit}" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Unknown baseline: $Baseline" }

if (Test-Path $work) { Remove-Item -Recurse -Force $work }
New-Item -ItemType Directory -Force $baselineSource | Out-Null
$archive = Join-Path $work "baseline.zip"
git -C $root archive --format=zip -o $archive $Baseline ShikiPad.csproj src assets
if ($LASTEXITCODE -ne 0) { throw "git archive failed for $Baseline" }
Expand-Archive -Path $archive -DestinationPath $baselineSource

$targets = @(
    @{ Name = "baseline"; Project = Join-Path $tool "Baseline\ShikiPad.BaselineReplay.Baseline.csproj" },
    @{ Name = "current"; Project = Join-Path $tool "Current\ShikiPad.BaselineReplay.Current.csproj" }
)
foreach ($target in $targets) {
    $out = Join-Path $work ("out-" + $target.Name)
    dotnet build $target.Project -c Release -o $out --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $($target.Name)" }
    $exe = Join-Path $out "ShikiPad.LogicTests.exe"
    $log = Join-Path $work ($target.Name + ".txt")
    Write-Host ("[" + $target.Name + "] ") -NoNewline
    & $exe run $log $Scenarios $Ticks
    if ($LASTEXITCODE -ne 0) { throw "Replay failed: $($target.Name)" }
}

Write-Host "Baseline: $Baseline ($(git -C $root rev-parse --short "$Baseline^{commit}"))"
& (Join-Path $work "out-current\ShikiPad.LogicTests.exe") compare (Join-Path $work "baseline.txt") (Join-Path $work "current.txt")
exit $LASTEXITCODE
