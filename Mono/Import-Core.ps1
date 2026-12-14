param(
    [Parameter(Mandatory)][string]$Folder,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(?:\.\d+)?$')][string]$Version
)
$ErrorActionPreference='Stop'
# The repository ships a standalone menu. Import its declarations without running
# the startup wizard, update requests, console setup, cleanup or interactive loop.
$source = Join-Path $Folder 'Upstream.ps1'
$errors = $null
$tree = [Management.Automation.Language.Parser]::ParseFile($source,[ref]$null,[ref]$errors)
if ($errors.Count -or $tree.ParamBlock) { throw 'Unsupported script layout' }
$functions = @{}
$lines = foreach ($node in $tree.EndBlock.Statements) {
    $text = $node.Extent.Text
    if ($node -is [Management.Automation.Language.FunctionDefinitionAst]) {
        $functions[$node.Name] = $node
        $text
    } elseif ($node -is [Management.Automation.Language.AssignmentStatementAst]) {
        if ($text -match '^\[Console\]::' -or $text -match '^\$script:SystemProxyUrl\s*=\s*Get-SystemProxyUrl') {continue}
        if ($text -match '^\$(FilesFolderPath|AppsFolderPath)\s*=') {
            $text = $text.Replace('$PSScriptRoot','$MonoRoot')
        }
        $text
    } elseif ($text -match '^if\s*\(\$PSVersionTable\.PSEdition\b' -or $text -match '^Add-Type -AssemblyName System\.IO\.Compression\.FileSystem$') {
        $text
    }
}
foreach ($name in 'Get-Settings','Get-Current-AppleAccount','Get-SystemProxyUrl','Invoke-ipatool','Set-ipatoolBinaryPaths','Get-Purchased-Apps','Get-ConnectedDevices','Read-DeviceApps','Get-IPA-Metadata','Read-ZipEntryBytes','Get-PlistValues','Get-AppReference','Read-CustomIOSVersionMap','Invoke-InstallerMode','Invoke-DownloaderMenu','Invoke-LoginMenu','Show-ModeBanner','Initialize-KeychainPassphrase','ConvertTo-iOSVersion','Get-NetworkArgs','Convert-DateText','Save-Purchased-App','Initialize-Custom-List-File') {
    if (!$functions.ContainsKey($name)) { throw "Missing function $name" }
}
$output = $lines -join "`r`n"
$declared = [regex]::Match($output,'(?m)^\$ScriptVersion\s*=\s*"([\d.]+)"').Groups[1].Value
if ($declared -ne $Version -or !$output.Contains('$MonoRoot') -or !$output.Contains('$script:BinaryFolderPath')) {throw 'Incompatible repository version'}
$null = [Management.Automation.Language.Parser]::ParseInput($output,[ref]$null,[ref]$errors)
if ($errors.Count) {throw 'Invalid library syntax'}
[IO.File]::WriteAllText((Join-Path $Folder 'Library.ps1'),$output,[Text.UTF8Encoding]::new($true))
