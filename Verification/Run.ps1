param([string]$EngineArchive)
$ErrorActionPreference='Stop'
$root = Split-Path $PSScriptRoot
if (!$EngineArchive) { $EngineArchive = Join-Path $root '.deps\IPA_Downloader_4.6.5.zip' }
$EngineArchive = (Get-Item -LiteralPath $EngineArchive).FullName
$run = Join-Path $root ('artifacts\verify-' + [guid]::NewGuid().ToString('N'))
$online = Join-Path $run 'Online'
$offline = Join-Path $run 'Offline'
$null = New-Item -Path "$online\VerifyData\Apps","$offline\VerifyData" -ItemType Directory
Write-Output "Verification artifacts in $run"

# A tiny synthetic IPA containing only binary Info.plist metadata for iOS 16.4.
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$plist = [Convert]::FromBase64String('YnBsaXN0MDDUAQIDBAUGBwhcQ0ZCdW5kbGVOYW1lXxAaQ0ZCdW5kbGVTaG9ydFZlcnNpb25TdHJpbmdeRFRQbGF0Zm9ybU5hbWVfEBBNaW5pbXVtT1NWZXJzaW9uWU1vbm8gdGVzdFUxLjIuM1hpcGhvbmVvc1QxNi40CBEeO0pdZ212AAAAAAAAAQEAAAAAAAAACQAAAAAAAAAAAAAAAAAAAHs=')
$zip = [IO.Compression.ZipFile]::Open("$online\VerifyData\Apps\Binary.ipa",[IO.Compression.ZipArchiveMode]::Create)
try {
    $stream = $zip.CreateEntry('Payload/Test.app/Info.plist').Open()
    try { $stream.Write($plist,0,$plist.Length) } finally { $stream.Dispose() }
} finally { $zip.Dispose() }

function Invoke-WindowCheck([string]$Folder) {
    $process = Start-Process -FilePath "$Folder\Verify.exe" -PassThru -Wait
    $checks = Get-Content -LiteralPath "$Folder\VerifyData\checks.txt" -Encoding UTF8
    if ($process.ExitCode -ne 0 -or $checks[-1] -ne 'PASS') {
        $checks | Select-Object -Last 6
        Get-Content -LiteralPath "$Folder\VerifyData\error.txt" -Encoding UTF8 -ErrorAction SilentlyContinue
        throw "Verification failed in $Folder (exit $($process.ExitCode))"
    }
    Write-Output "$(Split-Path $Folder -Leaf) passed $(@($checks | Where-Object { $_ -like 'OK *' }).Count) checks (exit $($process.ExitCode))"
}

& "$root\Mono\Build.ps1" -Verify -Output "$online\Verify.exe"
$originalArchive = $env:IPA_VERIFY_ARCHIVE
$originalOffline = $env:IPA_VERIFY_OFFLINE
try {
    $env:IPA_VERIFY_ARCHIVE = $EngineArchive
    $env:IPA_VERIFY_OFFLINE = '0'
    Invoke-WindowCheck $online
    Copy-Item -LiteralPath "$online\Verify.exe" -Destination $offline
    Copy-Item -LiteralPath "$online\VerifyData\Artwork" -Destination "$offline\VerifyData" -Recurse
    $env:IPA_VERIFY_OFFLINE = '1'
    Invoke-WindowCheck $offline
} finally {
    $env:IPA_VERIFY_ARCHIVE = $originalArchive
    $env:IPA_VERIFY_OFFLINE = $originalOffline
}
