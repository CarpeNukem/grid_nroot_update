# Copies the VFX project's stage effects (beams, lasers, lens glow, haze) into the deck, so they ship inside it.
# Reads VFX/build/stage_rig/handoff/files.json beside this repository, and the files.json of each folder in it that
# has one (handoff/speakers: the speakers' rings and ripples, 2026-12-11), gzips each file they list into
# WorldProps/Assets/Stage/Effects, and writes effects.json there: game path -> embedded file. The deck embeds that
# folder (Debug builds, see the .csproj) and serves the files through Penumbra (Stage/StageEffectFiles.cs).
#
# Run it again whenever the VFX project hands over new effects. The game keeps an effect it has loaded by its game
# path until it restarts, so a changed effect needs a new name (or a game restart) to show.
param(
    [string]$HandOff = (Join-Path $PSScriptRoot '..\..\VFX\build\stage_rig\handoff'),
    [string]$Out = (Join-Path $PSScriptRoot '..\WorldProps\Assets\Stage\Effects')
)
$ErrorActionPreference = 'Stop'
$list = Join-Path $HandOff 'files.json'
if (-not (Test-Path $list)) { throw "No hand-off at $list." }
# Each list's folder, with its files: the hand-off's own first, then its folders' in name order.
$lists = @($list) + @(Get-ChildItem $HandOff -Directory | Sort-Object Name | ForEach-Object { Join-Path $_.FullName 'files.json' } | Where-Object { Test-Path $_ })

New-Item -ItemType Directory -Force $Out | Out-Null
Get-ChildItem $Out -File | Remove-Item

$manifest = [ordered]@{}
foreach ($one in $lists) {
  $folder = Split-Path $one -Parent
  $files = (Get-Content $one -Raw | ConvertFrom-Json).files
  foreach ($entry in $files.PSObject.Properties) {
    if ($manifest.Contains($entry.Name.Replace('\', '/'))) { throw "$($entry.Name) is in two hand-offs." }
    $source = Join-Path $folder $entry.Value
    if (-not (Test-Path $source)) { throw "$($entry.Name): $source is missing." }
    $name = Split-Path $entry.Value -Leaf
    if ($manifest.Values -contains $name) { throw "Two effect files are both called $name." }
    $bytes = [IO.File]::ReadAllBytes((Resolve-Path $source))
    $zipped = [IO.File]::Create((Join-Path $Out "$name.gz"))
    try {
        $gzip = [IO.Compression.GZipStream]::new($zipped, [IO.Compression.CompressionLevel]::SmallestSize)
        $gzip.Write($bytes, 0, $bytes.Length)
        $gzip.Dispose()
    }
    finally { $zipped.Dispose() }
    $manifest[$entry.Name.Replace('\', '/')] = $name
  }
}

$from = (Get-Item $list).LastWriteTime.ToString('yyyy-MM-dd HH:mm')
[ordered]@{ from = "VFX/build/stage_rig/handoff, files.json of $from"; files = $manifest } |
    ConvertTo-Json | Set-Content (Join-Path $Out 'effects.json') -Encoding utf8NoBOM
"Embedded $($manifest.Count) effect file(s) into $((Resolve-Path $Out).Path)."
