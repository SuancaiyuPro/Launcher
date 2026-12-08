param([switch]$Apply, [switch]$VerifyCurrent, [string]$DownloadDirectory)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$catalogPath = Join-Path $root 'larp-versions.json'
if (!$DownloadDirectory) { $DownloadDirectory = Join-Path $root '.build/upstream' }
$catalog = Get-Content -LiteralPath $catalogPath -Raw | ConvertFrom-Json
$headers = @{ 'User-Agent' = 'xbox-compatibility-launcher'; Accept = 'application/vnd.github+json' }
$release = Invoke-RestMethod 'https://api.github.com/repos/larpcity/larp/releases/latest' -Headers $headers -TimeoutSec 30
$tag = $release.tag_name
if ($release.draft -or $release.prerelease -or $tag -cnotmatch '^v[0-9]+\.[0-9]+\.[0-9]+$') { throw 'The latest release is not a stable numbered release.' }
if ([version]$tag.Substring(1) -le [version]$catalog.stable.Substring(1) -and !$VerifyCurrent) {
    Write-Output "Pinned stable version is $($catalog.stable). Upstream reports $tag."
    return
}
$name = "larp-$tag-windows-FULL.zip"
$asset = @($release.assets | Where-Object { $_.name -ceq $name })
$url = "https://github.com/larpcity/larp/releases/download/$tag/$name"
if ($asset.Count -ne 1 -or $asset[0].state -ne 'uploaded' -or $asset[0].browser_download_url -cne $url -or
    $asset[0].digest -notmatch '^sha256:[0-9a-f]{64}$' -or $asset[0].size -le 0) {
    throw "The expected Windows NVIDIA full release and digest are missing for $tag."
}
$publishedHash = $asset[0].digest.Substring(7).ToUpperInvariant()
[void][IO.Directory]::CreateDirectory($DownloadDirectory)
$archive = Join-Path $DownloadDirectory $name
if (!(Test-Path -LiteralPath $archive)) {
    $partial = "$archive.part"
    try {
        Invoke-WebRequest -Uri $url -OutFile $partial -TimeoutSec 180
        Move-Item -LiteralPath $partial -Destination $archive
    } finally {
        if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial }
    }
}
if ((Get-Item -LiteralPath $archive).Length -ne $asset[0].size -or (Get-FileHash -LiteralPath $archive).Hash -ne $publishedHash) {
    throw "The downloaded archive did not match GitHub's release digest. Check $archive."
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    foreach ($nameInZip in 'Larp/bin/larp.exe','Larp/bin/D3D12/D3D12Core.dll','Larp/bin/dlss/nvngx_dlss.dll') {
        if (!$zip.GetEntry($nameInZip)) { throw "The archive is missing $nameInZip." }
    }
    if (!($zip.Entries | Where-Object { $_.FullName.StartsWith('Larp/bin/shader-replace/') } | Select-Object -First 1)) {
        throw 'The archive is missing the shader replacement files.'
    }
    $stream = $zip.GetEntry('Larp/bin/larp.exe').Open()
    try { $runnerHash = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
} finally { $zip.Dispose() }

if ($Apply -and [version]$tag.Substring(1) -gt [version]$catalog.stable.Substring(1)) {
    $catalog.stable = $tag
    $catalog.versions = @([ordered]@{ tag = $tag; length = $asset[0].size; archiveSha = $publishedHash; runnerSha = $runnerHash }) +
        @($catalog.versions | Where-Object tag -ne $tag)
    $catalog | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $catalogPath -Encoding utf8NoBOM
} elseif ($tag -eq $catalog.stable) {
    $entry = $catalog.versions | Where-Object tag -eq $tag
    if ($entry.archiveSha -ne $publishedHash -or $entry.runnerSha -ne $runnerHash -or $entry.length -ne $asset[0].size) {
        throw "The published artifact no longer matches the pinned values for $tag."
    }
}
[pscustomobject]@{ Tag = $tag; Archive = $archive; SHA256 = $publishedHash; RunnerSHA256 = $runnerHash }
