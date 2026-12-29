[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet(10, 11)][int]$Runtime,
    [Parameter(Mandatory)][string]$Executable,
    [string]$RuntimeConfig = (Join-Path $PSScriptRoot "../SpaceSnoop.Wpf/bin/Release/net$Runtime.0-windows/win-x64/SpaceSnoop.Wpf.runtimeconfig.json"),
    [string]$DotNetRoot = (Split-Path -Parent (Get-Command dotnet.exe).Source),
    [string]$ReportDirectory
)

$ErrorActionPreference = 'Stop'
$config = (Get-Content -LiteralPath $RuntimeConfig -Raw | ConvertFrom-Json).runtimeOptions
$frameworks = @('Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App')
if ($config.tfm -ne "net$Runtime.0" -or (Compare-Object $frameworks @($config.frameworks.name))) {
    throw "Expected a framework-dependent .NET $Runtime desktop application. Found $($config.tfm) with $($config.frameworks.name -join ', ')."
}

function Remove-DesktopProbe([IO.DirectoryInfo]$Directory, [IO.FileStream]$Lease) {
    try {
        $Directory.Refresh()
        if ($Directory.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked probe: $Directory" }
        $links = @()
        $files = @()
        foreach ($item in Get-ChildItem -LiteralPath $Directory.FullName -Recurse -Force) {
            $relative = [IO.Path]::GetRelativePath($Directory.FullName, $item.FullName)
            if (!($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                if ($relative -eq '.lease') { continue }
                if ($item.PSIsContainer -and $relative -in @('gallery','host','host\fxr','shared','shared\Microsoft.NETCore.App','shared\Microsoft.WindowsDesktop.App')) { continue }
                if ($item.PSIsContainer -or [IO.Path]::GetDirectoryName($relative) -ne 'gallery') {
                    throw "Unexpected entry in Desktop Runtime probe: $item"
                }
                $item.Open('Open', 'Read', 'None').Dispose()
                $files += $item
                continue
            }
            if ($item.LinkType -ne 'Junction' -or
                $relative -notmatch '^(host\\fxr|shared\\Microsoft\.(NETCore|WindowsDesktop)\.App)\\(10|11)\.0\.\d+$' -or
                $item.LinkTarget -ne (Join-Path $DotNetRoot $relative)) {
                throw "Unexpected link in Desktop Runtime probe: $item"
            }
            $links += $item
        }
        foreach ($link in $links) { [IO.Directory]::Delete($link.FullName) }
        foreach ($file in $files) { $file.Delete() }
        foreach ($name in 'host/fxr','host','shared/Microsoft.NETCore.App','shared/Microsoft.WindowsDesktop.App','shared','gallery') {
            $path = Join-Path $Directory.FullName $name
            if ([IO.Directory]::Exists($path)) { [IO.Directory]::Delete($path) }
        }
    }
    finally { $Lease.Dispose() }
    [IO.File]::Delete($Lease.Name)
    $Directory.Delete()
}

$DotNetRoot = (Get-Item -LiteralPath $DotNetRoot).FullName
$temp = [IO.DirectoryInfo]::new([IO.Path]::GetTempPath())
for ($ancestor = $temp; $ancestor; $ancestor = $ancestor.Parent) {
    if ($ancestor.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked temporary path: $ancestor" }
}
foreach ($old in $temp.EnumerateDirectories('spacesnoop-desktop-*')) {
    if ($old.Name -cnotmatch '^spacesnoop-desktop-[0-9a-f]{32}$' -or $old.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
    $marker = [IO.FileInfo]::new((Join-Path $old.FullName '.lease'))
    if (!$marker.Exists -or $marker.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
    try { $lease = $marker.Open('Open', 'Read', 'None') }
    catch [IO.IOException] { continue }
    catch [UnauthorizedAccessException] { continue }
    try {
        $owner = [Text.Encoding]::ASCII.GetBytes($old.Name)
        if ($lease.Length -ne $owner.Length) { continue }
        $lease.ReadExactly($owner, 0, $owner.Length)
        if ([Text.Encoding]::ASCII.GetString($owner) -ceq $old.Name) { Remove-DesktopProbe $old $lease }
    }
    catch { Write-Warning "Preserving $old. $_" }
    finally { $lease.Dispose() }
}

$root = $temp.CreateSubdirectory("spacesnoop-desktop-$([guid]::NewGuid().ToString('N'))")
$lease = [IO.File]::Open((Join-Path $root.FullName '.lease'), 'CreateNew', 'Write', 'Inheritable')
try {
    $lease.Write([Text.Encoding]::ASCII.GetBytes($root.Name))
    $lease.Flush()
    foreach ($folder in @('host/fxr') + ($frameworks | ForEach-Object { "shared/$_" })) {
        $marker = if ($folder -eq 'host/fxr') { 'hostfxr.dll' } else { "$(Split-Path -Leaf $folder).deps.json" }
        $version = Get-ChildItem -LiteralPath (Join-Path $DotNetRoot $folder) -Directory |
            Where-Object Name -Match "^$Runtime\.0\.\d+$" |
            Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName $marker) -PathType Leaf } |
            Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
        if (!$version) { throw "Missing $folder for .NET $Runtime in $DotNetRoot." }
        $target = $root.CreateSubdirectory($folder)
        New-Item -ItemType Junction -Path (Join-Path $target.FullName $version.Name) -Target $version.FullName | Out-Null
        Write-Host "Using $folder/$($version.Name)"
    }

    $environment = @{
        DOTNET_ROOT_X64 = $root.FullName
        DOTNET_ROOT = $root.FullName
        DOTNET_DISABLE_GUI_ERRORS = '1'
    }
    $output = Join-Path $root.FullName 'gallery'
    $arguments = '--gallery', ('"{0}"' -f $output), '--pages', 'about', '--themes', 'light', '--dialogs', 'none', '--tips', 'none'
    $process = Start-Process -FilePath (Get-Item -LiteralPath $Executable).FullName -ArgumentList $arguments -Environment $environment -WindowStyle Hidden -Wait -PassThru
    $failed = $process.ExitCode -ne 0 -or !(Test-Path -LiteralPath (Join-Path $output 'index.json') -PathType Leaf)
    if (($ReportDirectory -or $failed) -and [IO.Directory]::Exists($output)) {
        if (!$ReportDirectory) { $ReportDirectory = Join-Path $PSScriptRoot '../TestResults' }
        $report = [IO.Directory]::CreateDirectory($ReportDirectory).CreateSubdirectory($root.Name)
        foreach ($file in Get-ChildItem -LiteralPath $output -File) {
            if (!$file.LinkType) { [IO.File]::Copy($file.FullName, (Join-Path $report.FullName $file.Name)) }
        }
        Write-Host "Gallery: $report"
    }
    if ($failed) {
        throw "SpaceSnoop failed to render the About page with only .NET $Runtime Desktop Runtime (exit $($process.ExitCode))."
    }
}
finally {
    Remove-DesktopProbe $root $lease
}
