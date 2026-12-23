[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [string]$Repository = 'TheVSAKeeper/SpaceSnoop',
    [string]$Dist,
    [string]$Preview,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$lock = Get-Content "$PSScriptRoot/../SpaceSnoop.Wpf/packages.lock.json" -Raw | ConvertFrom-Json -AsHashtable
$tool = @($lock.dependencies.Values | ForEach-Object { $_['KeepShell.ReleaseNotes'] })[0]
if ($tool.resolved -notmatch '^\d+\.\d+\.\d+$') { throw 'Missing release tool version.' }
$archive = "$PSScriptRoot/../packages/KeepShell.ReleaseNotes.$($tool.resolved).nupkg"
$stream = [IO.File]::OpenRead($archive)
try {
  $hash = [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData($stream))
  if ($hash -cne $tool.contentHash) { throw 'Release tool hash mismatch.' }
  $stream.Position = 0
  $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read)
  try {
    $module = $zip.GetEntry('tools/KeepShell.ReleaseNotes.psm1')
    $temp = [IO.Directory]::CreateTempSubdirectory('spacesnoop-notes-')
    try {
      $path = Join-Path $temp.FullName 'KeepShell.ReleaseNotes.psm1'
      [IO.Compression.ZipFileExtensions]::ExtractToFile($module, $path)
      Import-Module $path -Force -Scope Local
    } finally { $temp.Delete($true) }
  } finally { $zip.Dispose() }
} finally { $stream.Dispose() }

$journals = [ordered]@{ ru = "$root/CHANGELOG.md" }
$english = "$root/CHANGELOG.en.md"
if ((Test-Path -LiteralPath $english) -and
    (Select-String -LiteralPath $english -Pattern ("^##\s+" + [regex]::Escape($Version) + "\s*$") -Quiet)) {
    $journals.en = $english
}
foreach ($journal in $journals.Values) {
    $section = Get-ReleaseSection -Path $journal -Version $Version
    if (!$section.StartsWith('### ')) { throw "$journal must start the release with a topic." }
}
$assets = if ($Dist) {
    Get-ChildItem -LiteralPath $Dist -File -Name
} else {
    foreach ($stem in "SpaceSnoop-v$Version", "SpaceSnoop-Net11-v$Version") {
        foreach ($suffix in '.exe','.zip','-portable.zip') { $stem + $suffix }
    }
    'SHA256SUMS.txt'
    'update-manifest.json'
}
$options = @{
    Version = $Version
    Repository = $Repository
    Journals = $journals
    Downloads = Get-Content -LiteralPath "$PSScriptRoot/release-body.md" -Raw
    Assets = $assets
}
if (!$CheckOnly) {
    $versions = git -C $root log --first-parent --format='%H %s' --extended-regexp --grep='^Версия [0-9]+\.[0-9]+\.[0-9]+$' -2
    if ($LASTEXITCODE) { throw 'Cannot read release history.' }
    $previous = $versions | Where-Object { !$_.EndsWith(" Версия $Version") } | Select-Object -First 1
    $range = 'HEAD'
    if ($previous) {
        $sha, $label, $number = $previous -split ' '
        $range = "$sha..HEAD"
        $tags = git -C $root tag --points-at $sha
        if ($LASTEXITCODE) { throw 'Cannot read release tags.' }
        $options.PreviousTag = if ("v$number" -cin $tags) { "v$number" } else { $sha }
    }
    $subjects = git -C $root log --no-merges --format='%s' $range
    if ($LASTEXITCODE) { throw 'Cannot read release commits.' }
    $options.Commits = @($subjects | Where-Object { $_ -notmatch '^Версия ' })
}
$body = New-ReleaseBody @options
if ($Preview) { Export-ReleasePreview -Body $body -Title "SpaceSnoop $Version" -Path $Preview }
if (!$CheckOnly) { $body }
