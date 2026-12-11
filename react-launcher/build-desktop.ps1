param([switch]$Check, [switch]$Channel, [string]$BuildDirectory, [string]$ReleaseTag)

$ErrorActionPreference = 'Stop'
$work = Split-Path -Parent $PSScriptRoot
$devStage = if ($BuildDirectory) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($BuildDirectory) } else { Join-Path $work 'react-launcher-build' }
$stage = if ($BuildDirectory -or !$Channel) { $devStage } else { Join-Path $work 'release-launcher-build' }
$sdk = Join-Path $devStage 'Microsoft.Web.WebView2.1.0.4370.26'
$managed = Join-Path $sdk 'lib\net462'
$loader = Join-Path $sdk 'runtimes\win-x64\native\WebView2Loader.dll'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$dist = Join-Path $PSScriptRoot 'dist'

[void][IO.Directory]::CreateDirectory($stage)
$setup = Join-Path $stage 'MicrosoftEdgeWebview2Setup.exe'
if (!(Test-Path -LiteralPath $setup)) {
    $setup = Join-Path (Join-Path $work 'release-launcher-build') 'MicrosoftEdgeWebview2Setup.exe'
}
$modules = @{
    (Join-Path $managed 'Microsoft.Web.WebView2.Core.dll') = '43319ABB99F77A74CC7E05C987E8E3DC9029BFD95BB2BBB9EEF61C4976998313'
    (Join-Path $managed 'Microsoft.Web.WebView2.WinForms.dll') = 'AD7FA76950F997368C17E8CC83CBAA2E75F8F9B4E66AD793CED7DB82CB66CAEC'
    $loader = '37996D81F0F3A13E93549F74F722FCE25D70B00E93E4A470C34B75D7231BFD1D'
    $setup = '10FD2720374297D03886C70BB3EF26DCDF985D55B30EF885DA05233037FA0375'
}
foreach ($module in $modules.Keys) {
    $signature = Get-AuthenticodeSignature -LiteralPath $module
    if ((Get-FileHash -LiteralPath $module).Hash -ne $modules[$module] -or
        $signature.Status -ne 'Valid' -or $signature.SignerCertificate.GetNameInfo('SimpleName', $false) -ne 'Microsoft Corporation') {
        throw "The pinned WebView2 file $module could not be verified."
    }
}

$settings = @(
    '/nologo', '/platform:x64', '/optimize+', '/codepage:65001',
    '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
    '/r:System.Net.Http.dll', '/r:System.Xml.Linq.dll', '/r:System.Web.Extensions.dll',
    "/r:$managed\Microsoft.Web.WebView2.Core.dll", "/r:$managed\Microsoft.Web.WebView2.WinForms.dll",
    "/resource:$managed\Microsoft.Web.WebView2.Core.dll,LauncherSdk.Core.dll",
    "/resource:$managed\Microsoft.Web.WebView2.WinForms.dll,LauncherSdk.WinForms.dll",
    "/resource:$loader,LauncherSdk.WebView2Loader.dll",
    "/resource:$setup,LauncherSdk.Setup.exe",
    "/resource:$sdk\LICENSE.txt,LauncherSdk.LICENSE.txt",
    "/resource:$sdk\NOTICE.txt,LauncherSdk.NOTICE.txt",
    "/resource:$work\larp-versions.json,LauncherLarp.versions.json",
    "/win32manifest:$work\Launcher.manifest", "/win32icon:$work\launcher-art\coastal-launcher.ico"
)
foreach ($file in @('index.html', 'app.js', 'app.css', 'coastal-night.png', 'licenses.txt')) {
    $settings += "/resource:$dist\$file,LauncherWeb.$file"
}
$buildMetadata = Join-Path $stage 'launcher-build.json'
$metadata = @{ releaseTag = $ReleaseTag; builtAt = [DateTimeOffset]::UtcNow.ToString('o') } | ConvertTo-Json -Compress
[IO.File]::WriteAllText($buildMetadata, $metadata)
$settings += "/resource:$buildMetadata,Launcher.Build.json"
if ($Channel) {
    $settings += '/define:CHANNEL_RELEASE'
}
$sources = @('GTA6Launcher.cs', 'LarpVersions.cs', 'GitHubRelease.cs', 'LauncherUpdates.cs', 'LauncherSelfUpdate.cs', 'LauncherData.cs', 'PortableStorage.cs', 'ComponentDownloads.cs', 'LauncherPreferences.cs', 'VideoOptions.cs', 'KeyboardBindings.cs', 'SaveBackups.cs', 'NeuralRendering.cs', 'StreamlineRuntime.cs', 'GameExit.cs',
    'LauncherSession.cs', 'LauncherWebHost.cs') | ForEach-Object { Join-Path $work $_ }
$exe = if ($BuildDirectory) { 'Xbox-Compatibility-Launcher.exe' } else { 'GTA6-4060-Launcher.exe' }
& $compiler @settings /target:winexe "/out:$stage\$exe" @sources
if ($LASTEXITCODE -ne 0) { throw 'The launcher build failed.' }

if ($Check) {
    & $compiler @settings /target:exe /main:LauncherCheck "/out:$stage\LauncherCheck.exe" (Join-Path $work 'LauncherCheck.cs') @sources
    if ($LASTEXITCODE -ne 0) { throw 'The launcher test build failed.' }
}
