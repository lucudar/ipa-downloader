param([Parameter(Mandatory)][string]$Executable)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
$project = Split-Path $PSScriptRoot
$exe = Get-Item -LiteralPath $Executable
$assembly = [Reflection.Assembly]::ReflectionOnlyLoad([IO.File]::ReadAllBytes($exe.FullName))
$zip = [IO.Compression.ZipArchive]::new($assembly.GetManifestResourceStream('Bundle.zip'),[IO.Compression.ZipArchiveMode]::Read)
$sha = [Security.Cryptography.SHA256]::Create()
try {
    $entries = @{}
    foreach ($part in $zip.Entries) {
        if (!$part.Name) {continue}
        $key = $part.FullName.Replace('/','\')
        $stream = $part.Open()
        try { $entries.Add($key, [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')) }
        finally { $stream.Dispose() }
    }
    function Read-BundleText([string]$Name) {
        $item = $zip.Entries | Where-Object { $_.FullName.Replace('/','\') -eq $Name } | Select-Object -First 1
        $reader = [IO.StreamReader]::new($item.Open())
        try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
    }
    $version = Read-BundleText 'embedded.version'
    $engine = "Engine\$version"
    $manifest = ConvertFrom-Json -InputObject (Read-BundleText "$engine\hashes.json")
    $source = Join-Path $project 'Mono'
    $verified = 0
    foreach ($record in $manifest.PSObject.Properties) {
        $path = $record.Name
        if ($entries["$engine\$path"] -ne $record.Value) { throw "Unexpected engine file $path" }
        if ($path -eq 'Library.ps1') {continue}
        $original = if ($path.StartsWith('MainApp\')) { Join-Path $project $path } else { Join-Path $source $path }
        if ((Get-FileHash -LiteralPath $original).Hash -ne $record.Value) { throw "Source mismatch $path" }
        $verified++
    }
    $tools = @($entries.Keys | Where-Object { $_ -like '*\ipatool*.exe' })
    if ($tools.Count -ne 1 -or $entries[$tools[0]] -ne 'E54BAFF25E21734B977433116FB05EA04AE497528B4E70564094F6928A5B4BA5') { throw 'Expected original ipatool 1.3.8' }
    if ($entries.ContainsKey('Web\catalog.js') -or $entries.ContainsKey('Verify.cs')) { throw 'Unexpected development file' }
    foreach ($path in 'Worker.ps1','Import-Core.ps1','Web\index.html','Web\style.css','Web\app.js','Web\store.js','Web\artwork.js','Runtime\WebView2Loader.dll','Runtime\Microsoft.Web.WebView2.Core.dll','Runtime\Microsoft.Web.WebView2.WinForms.dll') {
        if (!$entries.ContainsKey($path)) {throw "Missing required file $path"}
    }
    foreach ($path in $entries.Keys) {
        if ($path.StartsWith('Web\') -or $path.StartsWith('Notices\') -or $path.EndsWith('.ps1') -and !$path.StartsWith('Engine\')) {
            if ((Get-FileHash -LiteralPath (Join-Path $source $path)).Hash -ne $entries[$path]) { throw "Unexpected content $path" }
            $verified++
        }
    }
    $art = @($entries.Keys | Where-Object { $_ -like 'Web\covers\*.webp' })
    $icons = ConvertFrom-Json -InputObject ((Read-BundleText 'Web\covers.js') -replace '^const covers = ','' -replace ';\s*$','')
    if ($art.Count -ne @($icons.PSObject.Properties).Count) {throw 'Icon count mismatch'}
    foreach ($id in $icons.PSObject.Properties.Name) {
        if (!$entries.ContainsKey("Web\covers\$id.webp")) { throw "Icon missing for $id" }
    }
    Write-Output "Mono $($exe.VersionInfo.ProductVersion) / IPA Downloader $version / $($tools[0])"
    Write-Output "Verified $verified source files, including $($art.Count) icons. All engine checksums match."
    Write-Output "Size $($exe.Length) bytes"
    Write-Output "SHA256 $((Get-FileHash -LiteralPath $exe.FullName).Hash)"
} finally { $sha.Dispose(); $zip.Dispose() }
