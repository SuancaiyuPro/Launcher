$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$catalog = Get-Content (Join-Path $root 'larp-versions.json') -Raw | ConvertFrom-Json
$version = $catalog.versions | Where-Object tag -eq $catalog.stable
$name = "larp-$($version.tag)-windows-FULL.zip"
$build = [IO.Directory]::CreateDirectory((Join-Path $root '.build')).FullName
$archive = Join-Path $build $name
Invoke-WebRequest "https://github.com/larpcity/larp/releases/download/$($version.tag)/$name" -OutFile $archive -TimeoutSec 150
if ((Get-FileHash -LiteralPath $archive).Hash -ne $version.archiveSha -or
    (Get-Item -LiteralPath $archive).Length -ne $version.length) { throw 'Pinned Larp archive verification failed.' }
$archive
