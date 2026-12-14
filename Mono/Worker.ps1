param(
    [Parameter(Mandatory)]
    [ValidateSet('signin','accountInfo','logout','devices','deviceApps','metadata','compatibility','install','versions','build','purchases','download','purchase','menu','customVersions')]
    [string]$Operation,
    [ValidatePattern('^[a-f0-9]{32}$')][string]$ProfileKey,
    [ValidatePattern('^\d+\.\d+\.\d+(?:\.\d+)?$')][string]$CoreVersion
)

$utf8 = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = $utf8
# The host attaches this process to a private job before allowing it to launch children.
if ($Operation -eq 'download' -and [Console]::ReadLine() -ne 'start') { exit 1 }
if ($ProfileKey) {
    $env:USERPROFILE = Join-Path $PSScriptRoot "Accounts\$ProfileKey"
    $env:HOME = $env:USERPROFILE
    if ($Operation -eq 'signin') { $null = [IO.Directory]::CreateDirectory($env:USERPROFILE) }
}
$MonoRoot = $PSScriptRoot
if (!$CoreVersion) { $CoreVersion = [IO.File]::ReadAllText((Join-Path $MonoRoot 'embedded.version')) }
$core = Join-Path $MonoRoot "Engine\$CoreVersion"
Set-Location -LiteralPath $core
. (Join-Path $core 'Library.ps1')
$AppsListPath = Join-Path $core 'UpstreamApps.txt'
$TempFolderPath = [IO.Path]::GetTempPath()
$TempipaFilePath = Join-Path $TempFolderPath (([guid]::NewGuid().ToString('N'))+'.ipa')
if ($Operation -eq 'menu') { Initialize-Custom-List-File }
# Keep the script's marker in the same profile as the ipatool Windows binary.
$ipatoolHomePath = Join-Path $env:USERPROFILE '.ipatool'
$LoginFilePath = Join-Path $ipatoolHomePath 'login'
if ($Operation -in @('devices','deviceApps','install','menu')) {
    Set-ipatoolBinaryPaths -FolderPath $script:BinaryFolderPath
} else {
    # Login and App Store operations only use ipatool. No device discovery here.
    $script:ipatoolFilePath = (Get-ChildItem -LiteralPath $script:BinaryFolderPath -Filter 'ipatool-cpp-*-windows-amd64.exe' -File | Select-Object -First 1).FullName
}
$script:IsDebugEnabled = $false

# Use the bundled menus and files directly, without a second window or a setup wizard.
if ($Operation -eq 'menu') {
    [Console]::InputEncoding = $utf8
    $script:SystemProxyUrl = Get-SystemProxyUrl
    $script:IsDebugEnabled = $SavedSettings['DebugEnabled'] -eq 'True'
    $script:WorkMode = 'Downloader'
    Show-ModeBanner
    if ($script:KeychainEnabled) { Initialize-KeychainPassphrase }
    if (Test-Path -LiteralPath (Join-Path $ipatoolHomePath 'account')) {
        Get-Current-AppleAccount
        if (!$script:AuthSuccess) { Write-Host 'Повторите вход в разделе «Аккаунт Apple».'; exit 1 }
        if (!(Test-Path -LiteralPath $LoginFilePath)) { $null = New-Item -Path $LoginFilePath -ItemType File }
    } elseif (Test-Path -LiteralPath $LoginFilePath) {
        Remove-Item -LiteralPath $LoginFilePath
    }
    while ($script:WorkMode) {
        if ($script:WorkMode -eq 'Downloader') {
            Invoke-LoginMenu
            if ($script:WorkMode -eq 'Downloader') { Invoke-DownloaderMenu }
        } else { Invoke-InstallerMode }
    }
    exit 0
}

# In the private terminal ipatool owns the prompts. Nothing is passed via script arguments.
if ($Operation -eq 'signin') {
    $ErrorActionPreference = 'Stop'
    [Console]::InputEncoding = $utf8
    $script:SystemProxyUrl = Get-SystemProxyUrl
    if ($script:KeychainEnabled) { Initialize-KeychainPassphrase }
    Invoke-ipatool auth login --format json
    if ($LASTEXITCODE -ne 0) { exit 1 }
    Get-Current-AppleAccount
    if (!$script:AuthSuccess) { exit 1 }
    if ($script:KeychainEnabled -and $script:Kp) {
        $path = Join-Path $ipatoolHomePath 'keychain-passphrase'
        if (!(Test-Path -LiteralPath $path)) {
            ConvertTo-SecureString $script:Kp -AsPlainText -Force | ConvertFrom-SecureString | Set-Content -LiteralPath $path
        }
    }
    $null = New-Item -Path $LoginFilePath -ItemType File -Force
    [Console]::WriteLine('MONO_SIGNIN_OK')
    exit 0
}

function Get-AccountState {
    if ($script:KeychainEnabled) { Initialize-KeychainPassphrase }
    if ($Operation -eq 'logout') {
        $null = Invoke-ipatool auth revoke 2>$null
        if ($LASTEXITCODE -ne 0) { throw 'Не удалось выйти из аккаунта Apple. Повторите попытку.' }
        Remove-Item -LiteralPath $LoginFilePath -ErrorAction SilentlyContinue
        return @{signed=$false}
    }
    Get-Current-AppleAccount
    if (!$script:AuthSuccess) { return @{signed=$false} }
    return @{signed=$true;email=$script:CurrentAppleAccount;storefront=$script:CurrentAppleAccountStorefront}
}

function Read-LocalPackage([string]$name = $env:MONO_IPA_FILENAME) {
    if (!$name -or [IO.Path]::GetFileName($name) -cne $name -or [IO.Path]::GetExtension($name) -ine '.ipa') {
        throw 'Выберите файл IPA в папке Apps.'
    }
    $path = Join-Path $AppsFolderPath $name
    $record = Get-IPA-Metadata -ipaPath $path
    # Upstream 4.6 only exposes platform and minimum OS. Keep the display name and
    # installed version for the desktop file inspector, including binary plists.
    $zip = $null
    try {
        if (!$record) { throw 'Invalid IPA' }
        $zip = [IO.Compression.ZipFile]::OpenRead($path)
        $entry = $zip.Entries | Where-Object { $_.FullName -match '^Payload/[^/]+\.app/Info\.plist$' } | Select-Object -First 1
        if (!$entry -or $entry.Length -gt 8388608) {throw 'Missing plist'}
        $values = Get-PlistValues -Bytes (Read-ZipEntryBytes -Entry $entry) -Keys @('CFBundleDisplayName','CFBundleName','CFBundleVersion','CFBundleShortVersionString')
        $title = if ($values.CFBundleDisplayName) {$values.CFBundleDisplayName} else {$values.CFBundleName}
        $version = if ($values.CFBundleShortVersionString) {$values.CFBundleShortVersionString} else {$values.CFBundleVersion}
        if (!$title -and !$version -and $record.MinIOS -eq 'NA') { throw 'Unreadable plist' }
    } catch {
        throw 'Не удалось прочитать Info.plist. Проверьте, что файл IPA загружен полностью.'
    } finally {if ($zip) {$zip.Dispose()}}
    return @{name=$title;version=$version;platform=$record.Platform;min=$(if ($record.MinIOS -ne 'NA') {$record.MinIOS})}
}

function Get-TargetDevice {
    $device = Get-ConnectedDevices | Where-Object { $_.UDID -eq $env:MONO_IPA_DEVICE } | Select-Object -First 1
    if (!$device) { throw 'Устройство отключено. Подключите его и повторите поиск.' }
    return $device
}

function Read-Phone {
    $device = Get-TargetDevice
    $result = Read-DeviceApps -Device $device
    if ($result.Status -ne 'Ok') { throw 'Разблокируйте устройство, подтвердите доверие компьютеру и повторите попытку.' }
    return ,@($result.Apps | ForEach-Object {
        @{id=[string]$_.ID;bundle=[string]$_.BundleID;name=$_.Name;installed=$_.Version;offloaded=$_.IsPlaceholder}
    })
}

function Read-Compatibility {
    return ,@(Get-ChildItem -LiteralPath $AppsFolderPath -File -Filter '*.ipa' | ForEach-Object {
        $name = $_.Name
        try { $row = Read-LocalPackage $name }
        catch { $row = @{invalid=$true} }
        $row.file = $name
        $row
    })
}

function Read-CustomVersions {
    $map = Read-CustomIOSVersionMap
    return ,@(foreach ($key in $map.VersionsByID.Keys) {
        foreach ($ios in $map.VersionsByID[$key].Keys) {
            @{id=[string]$key;ios=$ios;version=$map.VersionsByID[$key][$ios]}
        }
    })
}

function Install-LocalPackage {
    $details = Read-LocalPackage
    if ($details.platform -and $details.platform -notin @('iOS','iPadOS')) { throw "Этот файл предназначен для $($details.platform). Выберите IPA для iOS." }
    $device = Get-TargetDevice
    $required = ConvertTo-iOSVersion $details.min
    $current = ConvertTo-iOSVersion $device.iOSVersion
    if ($current -and $required -and $current -lt $required) {throw "Для установки требуется iOS $($details.min) или новее."}
    $net = @(Get-NetworkArgs -Connection $device.Connection)
    $temp = Join-Path $TempFolderPath (([Guid]::NewGuid().ToString('N')) + '.ipa')
    try {
        Copy-Item -LiteralPath (Join-Path $AppsFolderPath $env:MONO_IPA_FILENAME) -Destination $temp -ErrorAction Stop
        $null = & $script:ideviceinstallerFilePath @net --udid $device.UDID install $temp 2>$null
        if ($LASTEXITCODE -ne 0) {
            $null = & $script:ideviceinstallerFilePath @net --udid $device.UDID upgrade $temp 2>$null
            if ($LASTEXITCODE -ne 0) {throw 'Установка не удалась. Проверьте совместимость IPA, соединение и свободное место на устройстве.'}
        }
    } finally {Remove-Item -LiteralPath $temp -ErrorAction SilentlyContinue}
    return $true
}

function Read-ToolResult {
    $lastProgress = ''
    $output = Invoke-ipatool @args 2>&1 | ForEach-Object {
        $line = $_.ToString()
        if ($Operation -eq 'download' -and $line -match '^PROGRESS:[0-9]{1,3}$') {
            if ($lastProgress -ne $line) {
                $lastProgress = $line
                [Console]::WriteLine($line)
            }
        } else { $line }
    } | Out-String
    $plain = $script:reANSI.Replace($output, '')
    if ($LASTEXITCODE -ne 0 -or $plain -match 'Error:|success=false') {
        if ($plain -match 'license|purchase required|must purchase') { throw 'Сначала получите приложение в App Store или нажмите «Получить» в его карточке.' }
        if ($plain -match 'not logged|login|log in|session expired|authentication failed') { throw 'Откройте «Аккаунт Apple» и повторите вход.' }
        if ($plain -match 'not found|unavailable|empty songList') { throw 'Это приложение или версия недоступны для текущего аккаунта Apple.' }
        throw 'App Store не выполнил запрос. Проверьте подключение, вход и доступность приложения в регионе вашего аккаунта.'
    }
    return $plain
}

function Invoke-StoreTask {
    $app = $env:MONO_IPA_ID
    $build = $env:MONO_IPA_VERSION
    if ($Operation -ne 'purchases') {
        if ($app -match '^[0-9]{6,15}$') { $ref = @(Get-AppReference -AppID $app) }
        elseif ($app -match '^[A-Za-z0-9][A-Za-z0-9._-]{0,253}$') { $ref = @(Get-AppReference -BundleID $app) }
        if (!$ref.Count) {throw 'Неверный ID приложения.'}
    }
    if (($build -or $Operation -eq 'build') -and $build -notmatch '^[0-9]{1,20}$') {throw 'Неверный ID версии.'}
    if ($script:KeychainEnabled) { Initialize-KeychainPassphrase }
    Get-Current-AppleAccount
    if (!$script:AuthSuccess) {throw 'Войдите в аккаунт Apple и повторите действие.'}
    $script:SystemProxyUrl = Get-SystemProxyUrl
    switch ($Operation) {
        'purchases' {
            $opts = @()
            if ($env:MONO_IPA_FULL -eq '1') { $opts += '--all' }
            $result = Get-Purchased-Apps -ListArgs $opts
            if (!$result.Success) {throw 'Не удалось загрузить покупки. Проверьте вход в аккаунт и подключение к App Store.'}
            return ,@($result.Apps | Where-Object { $_.Kind -eq 'iOS App' } | ForEach-Object { @{id=$_.ID; name=$_.Name; date=$_.PurchaseDate} })
        }
        'versions' {
            $output = Read-ToolResult list-versions @ref
            $ids = @([regex]::Matches($output,'"([0-9]{1,20})"') | ForEach-Object {$_.Groups[1].Value})
            if (!$ids.Count) { throw 'Нет доступных версий. Проверьте, есть ли приложение в покупках.' }
            [Array]::Reverse($ids)
            return ,$ids
        }
        'build' {
            $output = Read-ToolResult get-version-metadata @ref --external-version-id $build --format json
            $result = $output | ConvertFrom-Json -ErrorAction Stop
            return @{name=$result.displayVersion;min=$result.minimumOSVersion;date=(Convert-DateText -DateText $result.releaseDate)}
        }
        'purchase' {
            $null = Read-ToolResult purchase @ref
            if ($app -match '^\d+$' -and $env:MONO_IPA_NAME) {
                try { $null = Save-Purchased-App -AppID $app -AppNameOnly $env:MONO_IPA_NAME } catch { }
            }
            return $true
        }
        'download' {
            # The host owns this directory, including cleanup after cancellation.
            $part = $env:MONO_IPA_STAGE
            if (!$part -or !(Test-Path -LiteralPath $part -PathType Container)) { throw 'Не найдена временная папка загрузки.' }
            $opts = @('download') + $ref + @('-o',$part,'--format','json')
            if ($build) { $opts += '--external-version-id',$build }
            $null = Read-ToolResult @opts
            return $true
        }
    }
}

try {
    $value = switch ($Operation) {
        'accountInfo' { Get-AccountState }
        'logout' { Get-AccountState }
        'metadata' { Read-LocalPackage }
        'compatibility' { Read-Compatibility }
        'customVersions' { Read-CustomVersions }
        'install' { Install-LocalPackage }
        'deviceApps' { Read-Phone }
        'devices' { ,@(Get-ConnectedDevices | ForEach-Object { @{id=$_.UDID; name=$_.Name; os=$_.iOSVersion; connection=$_.Connection} }) }
        default { Invoke-StoreTask }
    }
    $response = @{result=$value}
} catch {
    $response = @{error='Проверьте файлы IPA Downloader и повторите операцию.'}
    if ($_.Exception -is [System.Management.Automation.RuntimeException] -and $_.Exception.Message -match '^[А-ЯЁ]') {
        $response.error=$_.Exception.Message
    }
}
[Console]::WriteLine((ConvertTo-Json -InputObject $response -Depth 6 -Compress))
