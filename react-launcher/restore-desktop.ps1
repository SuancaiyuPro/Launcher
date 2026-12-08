param([Parameter(Mandatory)][string]$BuildDirectory)

$ErrorActionPreference = 'Stop'
$BuildDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($BuildDirectory)
[void][IO.Directory]::CreateDirectory($BuildDirectory)
$sdk = 'Microsoft.Web.WebView2.1.0.4370.26'
$package = Join-Path $BuildDirectory "$sdk.nupkg"
$setup = Join-Path $BuildDirectory 'MicrosoftEdgeWebview2Setup.exe'

function Get-PinnedFile($Uri, $Destination, $Sha256) {
    if ((Test-Path -LiteralPath $Destination) -and (Get-FileHash -LiteralPath $Destination).Hash -eq $Sha256) { return }
    $part = "$Destination.part"
    try {
        Invoke-WebRequest -Uri $Uri -OutFile $part -TimeoutSec 120
        if ((Get-FileHash -LiteralPath $part).Hash -ne $Sha256) { throw "SHA-256 verification failed for $Uri" }
        Move-Item -LiteralPath $part -Destination $Destination -Force
    } finally {
        if (Test-Path -LiteralPath $part) { Remove-Item -LiteralPath $part }
    }
}

Get-PinnedFile 'https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/1.0.4370.26/microsoft.web.webview2.1.0.4370.26.nupkg' `
    $package '1C0DACAC84B70109B3FD42F90C53A0BA942ABC3A87590D7A4E0CCD86E4A06CF4'
Get-PinnedFile 'https://msedge.sf.dl.delivery.mp.microsoft.com/filestreamingservice/files/7f8d8b9e-ec50-49d5-8c71-dd24b007cb3e/MicrosoftEdgeWebview2Setup.exe' `
    $setup '10FD2720374297D03886C70BB3EF26DCDF985D55B30EF885DA05233037FA0375'

$target = Join-Path $BuildDirectory $sdk
if (!(Test-Path -LiteralPath $target)) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $stage = "$target.$([Guid]::NewGuid().ToString('N'))"
    [IO.Compression.ZipFile]::ExtractToDirectory($package, $stage)
    [IO.Directory]::Move($stage, $target)
}
