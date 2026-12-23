$ErrorActionPreference = 'Stop'
$directory = [IO.Directory]::CreateTempSubdirectory('spacesnoop-manifest-')
try {
    $current = ([xml](Get-Content "$PSScriptRoot/../Directory.Build.props" -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
    $stems = @{ 10 = "SpaceSnoop-v$current"; 11 = "SpaceSnoop-Net11-v$current" }
    $checksums = foreach ($stem in $stems.Values) {
        foreach ($name in "$stem.exe", "$stem.zip", "$stem-portable.zip") {
            $path = Join-Path $directory.FullName $name
            $content = if ($name.EndsWith('.exe')) { "unpacked $name" } else { $name }
            [IO.File]::WriteAllText($path, $content)
            "$((Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant())  $name"
        }
    }

    & "$PSScriptRoot/release-assets.ps1" -Manifest -Version $current -Dist $directory.FullName
    $sums = Get-Content -LiteralPath (Join-Path $directory.FullName 'SHA256SUMS.txt')
    if (Compare-Object $checksums $sums -CaseSensitive) { throw 'Expected checksums for all six downloads.' }
    $manifest = Get-Content -LiteralPath (Join-Path $directory.FullName 'update-manifest.json') -Raw | ConvertFrom-Json
    if ($manifest.variants.Count -ne 4) { throw 'Expected four update variants.' }
    foreach ($major in $stems.Keys) {
        foreach ($portable in $false, $true) {
            $variants = @($manifest.variants | Where-Object { $_.runtimeMajor -eq $major -and $_.selfContained -eq $portable })
            $suffix = if ($portable) { '-portable.zip' } else { '.zip' }
            $name = $stems[$major] + $suffix
            $variant = $variants[0]
            $asset = Get-Item -LiteralPath (Join-Path $directory.FullName $name)
            if ($variants.Count -ne 1 -or $variant.asset -cne $name -or $variant.size -ne $asset.Length -or
                "$($variant.sha256)  $name" -cnotin $checksums) {
                throw "Expected one update with the name, size and SHA-256 of $name."
            }
        }
    }
    & "$PSScriptRoot/release-notes.ps1" -Version $current -CheckOnly -Dist $directory.FullName
    $missing = "SpaceSnoop-Net11-v$current-portable.zip"
    [IO.File]::Delete((Join-Path $directory.FullName $missing))
    try {
        & "$PSScriptRoot/release-notes.ps1" -Version $current -CheckOnly -Dist $directory.FullName
        throw 'Accepted an unavailable download.'
    } catch {
        if (!$_.Exception.Message.Contains($missing)) { throw }
    }
}
finally {
    foreach ($file in $directory.EnumerateFiles()) { $file.Delete() }
    $directory.Delete()
}
