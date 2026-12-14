param([string]$EngineArchive, [string]$WebViewPackage)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$root = Split-Path $PSScriptRoot
$cache = Join-Path $root '.deps'
$null = New-Item -Path $cache -ItemType Directory -Force

function Get-VerifiedPackage([string]$Source, [string]$Url, [string]$Expected) {
    if (!$Source) {
        $Source = Join-Path $cache ($Url.Split('/')[-1])
        if (!(Test-Path -LiteralPath $Source)) {
            $temp = "$Source.$([guid]::NewGuid().ToString('N')).part"
            try {
                Write-Host "Downloading $Url"
                $client = [Net.WebClient]::new()
                try {
                    $client.Headers['User-Agent'] = 'IPA-Downloader-Mono-Build'
                    $client.DownloadFile($Url,$temp)
                } finally { $client.Dispose() }
                if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $Expected) { throw "SHA-256 mismatch for $Url" }
                [IO.File]::Move($temp, $Source)
            } finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp } }
        }
    }
    $Source = (Get-Item -LiteralPath $Source).FullName
    if ((Get-FileHash -LiteralPath $Source -Algorithm SHA256).Hash -ne $Expected) { throw "SHA-256 mismatch for $Source" }
    return $Source
}

function Copy-PackageEntry($Package, [string]$Entry, [string]$Destination) {
    $part = $Package.GetEntry($Entry)
    if (!$part) { throw "Missing dependency $Entry" }
    $folder = Split-Path $Destination
    $null = New-Item -Path $folder -ItemType Directory -Force
    if (Test-Path -LiteralPath $Destination) {
        $sha = [Security.Cryptography.SHA256]::Create()
        $stream = $part.Open()
        try { $expected = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
        finally { $stream.Dispose(); $sha.Dispose() }
        if ((Get-FileHash -LiteralPath $Destination -Algorithm SHA256).Hash -ne $expected) { throw "Existing file differs from $Entry at $Destination" }
        return
    }
    [IO.Compression.ZipFileExtensions]::ExtractToFile($part,$Destination)
}

$engine = Get-VerifiedPackage $EngineArchive 'https://github.com/kda2495/IPA_Downloader/releases/download/4.6.5/IPA_Downloader_4.6.5.zip' '4f61caad3af6392c5f3dc68483c99837d086be67ea3ff54d95a6693f300f585e'
$webview = Get-VerifiedPackage $WebViewPackage 'https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/1.0.3719.77/microsoft.web.webview2.1.0.3719.77.nupkg' '2f6be3a10a1a8d6d1fde986af4131dab344f8181fffe75590824e0f4b037ed73'
$zip = [IO.Compression.ZipFile]::OpenRead($engine)
try {
    $prefix = 'IPA_Downloader_4.6.5'
    foreach ($name in 'idevice_id.exe','ideviceinfo.exe','ideviceinstaller.exe','libimobiledevice-1.0.dll','libplist-2.0.dll','ipatool-cpp-1.3.8-windows-amd64.exe') {
        Copy-PackageEntry $zip "$prefix/MainApp/windows_amd64/$name" "$root\MainApp\windows_amd64\$name"
    }
    Copy-PackageEntry $zip "$prefix/Files/Warning.txt" "$root\Files\Warning.txt"
    Copy-PackageEntry $zip "$prefix/Files/AppsList.txt" "$PSScriptRoot\UpstreamApps.txt"
    Copy-PackageEntry $zip "$prefix/IPA_Downloader.ps1" "$PSScriptRoot\Upstream.ps1"
} finally { $zip.Dispose() }
$zip = [IO.Compression.ZipFile]::OpenRead($webview)
try {
    foreach ($entry in 'lib/net462/Microsoft.Web.WebView2.Core.dll','lib/net462/Microsoft.Web.WebView2.WinForms.dll','build/native/x64/WebView2Loader.dll') {
        Copy-PackageEntry $zip $entry (Join-Path "$cache\WebView2\1.0.3719.77" $entry)
    }
} finally { $zip.Dispose() }
Write-Output 'Verified IPA Downloader 4.6.5, ipatool 1.3.8 and WebView2 1.0.3719.77.'
