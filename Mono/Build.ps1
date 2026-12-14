param([string]$Output = (Join-Path (Split-Path $PSScriptRoot) 'IPA Downloader.exe'), [switch]$Verify)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$webview = Join-Path $root '.deps\WebView2\1.0.3719.77'
if (!(Test-Path -LiteralPath $webview)) { $webview = Join-Path $HOME '.nuget\packages\microsoft.web.webview2\1.0.3719.77' }
$framework = "${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8"
$compiler = Get-ChildItem "$env:ProgramFiles\dotnet\sdk\*\Roslyn\bincore\csc.dll" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (!$compiler -or !(Test-Path $framework)) {throw 'Для сборки нужны .NET SDK и .NET Framework 4.8 Targeting Pack.'}
if (!(Test-Path -LiteralPath $webview) -or !(Test-Path -LiteralPath "$root\MainApp\windows_amd64\ipatool-cpp-1.3.8-windows-amd64.exe")) {throw 'Сначала запустите Mono\Restore-Dependencies.ps1.'}
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$temp = Join-Path ([IO.Path]::GetTempPath()) ('MonoBuild-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -Path $temp -ItemType Directory
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $src = Join-Path $temp 'src'
    $engineVersion = [regex]::Match([IO.File]::ReadAllText("$PSScriptRoot\Upstream.ps1"),'(?m)^\$ScriptVersion\s*=\s*"([\d.]+)"').Groups[1].Value
    $engine = Join-Path $src "Engine\$engineVersion"
    $bin = Join-Path $engine 'MainApp\windows_amd64'
    $null = New-Item -Path $bin,"$src\Files","$src\Runtime" -ItemType Directory -Force
    foreach ($name in 'idevice_id.exe','ideviceinfo.exe','ideviceinstaller.exe','libimobiledevice-1.0.dll','libplist-2.0.dll') {
        Copy-Item -LiteralPath "$root\MainApp\windows_amd64\$name" -Destination $bin
    }
    $tool = Get-Item -LiteralPath "$root\MainApp\windows_amd64\ipatool-cpp-1.3.8-windows-amd64.exe"
    $fixture = Join-Path $bin $tool.Name
    Copy-Item -LiteralPath "$PSScriptRoot\Upstream.ps1","$PSScriptRoot\UpstreamApps.txt" -Destination $engine
    & "$PSScriptRoot\Import-Core.ps1" -Folder $engine -Version $engineVersion
    [IO.File]::WriteAllText("$src\embedded.version",$engineVersion)
    if ($Verify) {
        & dotnet.exe $compiler.FullName /nologo /target:exe /platform:x64 /nostdlib+ "/reference:$framework\mscorlib.dll" "/out:$fixture" "$root\Verification\ToolFixture.cs"
        if ($LASTEXITCODE -ne 0) {throw 'Fixture build failed'}
    } else { Copy-Item -LiteralPath $tool.FullName -Destination $fixture }
    $hashes = [ordered]@{}
    foreach ($file in Get-ChildItem -LiteralPath $engine -File -Recurse | Sort-Object FullName) {
        $relative = $file.FullName.Substring($engine.Length+1)
        $hashes[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    [IO.File]::WriteAllText("$engine\hashes.json",(ConvertTo-Json -InputObject $hashes -Compress))
    Copy-Item -LiteralPath "$root\Files\Warning.txt" -Destination "$src\Files"
    Copy-Item -LiteralPath "$PSScriptRoot\Import-Core.ps1","$PSScriptRoot\Worker.ps1","$PSScriptRoot\Notices","$PSScriptRoot\Web" -Destination $src -Recurse
    $assemblies = @("$webview\lib\net462\Microsoft.Web.WebView2.Core.dll","$webview\lib\net462\Microsoft.Web.WebView2.WinForms.dll")
    Copy-Item -LiteralPath $assemblies -Destination "$src\Runtime"
    Copy-Item -LiteralPath "$webview\build\native\x64\WebView2Loader.dll" -Destination "$src\Runtime"
    # The original menu keeps its own text list. The desktop catalog uses the Apple feed.
    Remove-Item -LiteralPath "$src\Web\catalog.js" -ErrorAction SilentlyContinue
    $zip = Join-Path $temp 'Bundle.zip'
    # ZIP records store local modification times, including files created during the build.
    Get-ChildItem -LiteralPath $src -Recurse -File | ForEach-Object { $_.LastWriteTime = [datetime]::new(2000,1,1) }
    [IO.Compression.ZipFile]::CreateFromDirectory($src,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
    $opts = @('/nologo','/optimize+','/target:winexe','/platform:x64','/langversion:latest','/nostdlib+','/utf8output','/deterministic+',"/out:$Output","/resource:$zip,Bundle.zip","/win32icon:$PSScriptRoot\Mono.ico","/win32manifest:$PSScriptRoot\app.manifest")
    foreach ($lib in 'mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.Net.Http','System.IO.Compression','System.Web.Extensions','System.ServiceProcess','System.Xml') {
        $opts += "/reference:$framework\$lib.dll"
    }
    foreach ($lib in $assemblies) { $opts += "/reference:$lib" }
    $opts += @("$PSScriptRoot\Program.cs","$PSScriptRoot\Backend.cs","$PSScriptRoot\SignIn.cs","$PSScriptRoot\Transfer.cs","$PSScriptRoot\Components.cs","$PSScriptRoot\Accounts.cs","$PSScriptRoot\DeviceIcons.cs","$PSScriptRoot\CoreUpdates.cs","$PSScriptRoot\Artwork.cs")
    if ($Verify) { $opts += @('/define:VERIFY',"$PSScriptRoot\Verify.cs") }
    & dotnet.exe $compiler.FullName @opts
    if ($LASTEXITCODE -ne 0) {throw "csc.exe returned $LASTEXITCODE"}
    Get-Item -LiteralPath $Output | Select-Object FullName, Length
} finally { Remove-Item -LiteralPath $temp -Recurse -Force }
