param([switch]$Uninstall)

$ErrorActionPreference = 'Stop'
$HostName = 'vn.socialinbox.bridge'
$Root = Join-Path $env:LOCALAPPDATA 'SocialInbox'
$AppPath = Join-Path $Root 'App'
$AppExe = Join-Path $AppPath 'SocialInbox.exe'
$BridgeExe = Join-Path $AppPath 'SocialInboxBridge.exe'
$RunKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$HostKeys = @(
    "Software\Google\Chrome\NativeMessagingHosts\$HostName",
    "Software\Microsoft\Edge\NativeMessagingHosts\$HostName"
)
$StartMenu = [Environment]::GetFolderPath('Programs')
$Shortcut = Join-Path $StartMenu 'Social Inbox.lnk'
$Utf8 = New-Object System.Text.UTF8Encoding($false)

function Assert-AppClosed {
    $running = Get-Process -Name 'SocialInbox' -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -eq $AppExe }
    if ($running) {
        throw 'Hay bam phai vao Social Inbox o khay he thong, chon Thoat, roi chay lai.'
    }
}

function Assert-LocalFolder($Path) {
    $Item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($null -ne $Item -and (-not $Item.PSIsContainer -or
        ($Item.Attributes -band [IO.FileAttributes]::ReparsePoint))) {
        throw "Thu muc cai dat khong hop le: $Path"
    }
}

function Assert-InstallTree($Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) { return }
    $Pending = New-Object 'System.Collections.Generic.Stack[string]'
    $Pending.Push($Path)
    while ($Pending.Count -gt 0) {
        $Current = $Pending.Pop()
        foreach ($Item in (Get-ChildItem -LiteralPath $Current -Force)) {
            if ($Item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Thu muc cai dat chua lien ket chuyen huong: $($Item.FullName)"
            }
            if ($Item.PSIsContainer) { $Pending.Push($Item.FullName) }
        }
    }
}

function Register-Bridge($ManifestPath) {
    foreach ($Path in $HostKeys) {
        $Key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($Path)
        try { $Key.SetValue('', $ManifestPath, [Microsoft.Win32.RegistryValueKind]::String) }
        finally { $Key.Dispose() }
    }
}

function Compile-App($Compiler, $Stage, $Origin) {
    $Source = Join-Path $PSScriptRoot 'Source'
    $OriginSource = Join-Path $Stage 'BridgeOrigin.cs'
    [IO.File]::WriteAllText($OriginSource, ('namespace SocialInbox { internal static class BridgeOrigin { internal const string Value = "' + $Origin + '"; } }'), $Utf8)
    $CommonArgs = @(
        '/nologo', '/codepage:65001', '/platform:anycpu', '/optimize+',
        '/reference:System.Web.Extensions.dll', '/reference:System.Security.dll',
        (Join-Path $Source 'Common.cs'), (Join-Path $Source 'Vault.cs')
    )
    $AppArgs = @(
        '/target:winexe',
        '/reference:System.Windows.Forms.dll',
        '/reference:System.Drawing.dll',
        '/reference:System.Xml.dll',
        '/reference:System.Xml.Linq.dll',
        ('/out:' + (Join-Path $Stage 'SocialInbox.exe')),
        ('/win32icon:' + (Join-Path $Source 'App.ico')),
        ('/win32manifest:' + (Join-Path $Source 'App.manifest')),
        (Join-Path $Source 'Store.cs'),
        (Join-Path $Source 'Inbox.cs'),
        (Join-Path $Source 'ProjectPages.cs'),
        (Join-Path $Source 'App.cs')
    )
    & $Compiler @CommonArgs @AppArgs
    if ($LASTEXITCODE -ne 0) { throw 'Khong tao duoc SocialInbox.exe.' }

    $BridgeArgs = @(
        '/target:exe',
        ('/out:' + (Join-Path $Stage 'SocialInboxBridge.exe')),
        $OriginSource,
        (Join-Path $Source 'Bridge.cs')
    )
    & $Compiler @CommonArgs @BridgeArgs
    if ($LASTEXITCODE -ne 0) { throw 'Khong tao duoc SocialInboxBridge.exe.' }
    & (Join-Path $Stage 'SocialInboxBridge.exe') --kiem-tra
    if ($LASTEXITCODE -ne 0) { throw 'Kiem tra DPAPI hoac giao thuc that bai. Ban dang cai duoc giu lai.' }
}

try {
    Assert-LocalFolder $Root
    Assert-LocalFolder $AppPath
    Assert-InstallTree $AppPath
    Assert-AppClosed
    if ($Uninstall) {
        foreach ($Path in $HostKeys) {
            [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($Path, $false)
        }
        Remove-ItemProperty -LiteralPath $RunKey -Name 'SocialInbox' -ErrorAction SilentlyContinue
        if (Test-Path -LiteralPath $Shortcut) { Remove-Item -LiteralPath $Shortcut }
        if (Test-Path -LiteralPath $AppPath) { Remove-Item -LiteralPath $AppPath -Recurse }
        Write-Host 'Da go Social Inbox. Lich su duoc giu lai. Hay xoa tien ich trong Chrome hoac Edge.'
        exit 0
    }

    $Compiler = @(
        (Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
        (Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
    ) | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    if (-not $Compiler) { throw 'Khong tim thay trinh bien dich .NET Framework 4.x cua Windows.' }

    $FirstInstall = -not (Test-Path -LiteralPath $AppExe)
    New-Item -Path $Root -ItemType Directory -Force | Out-Null
    $Stage = Join-Path $Root ('Setup-' + [guid]::NewGuid().ToString('N'))
    $Incoming = Join-Path $Stage 'Incoming'
    $Backup = Join-Path $Stage 'Previous'
    $RetainStage = $false
    New-Item -Path $Stage -ItemType Directory | Out-Null
    try {
        $Extension = Join-Path $PSScriptRoot 'Extension'
        $BrowserManifest = Get-Content -LiteralPath (Join-Path $Extension 'manifest.json') -Raw | ConvertFrom-Json
        $Hasher = [Security.Cryptography.SHA256]::Create()
        try { $Digest = $Hasher.ComputeHash([Convert]::FromBase64String($BrowserManifest.key)) }
        finally { $Hasher.Dispose() }
        $Alphabet = 'abcdefghijklmnop'
        $ExtensionId = -join $(foreach ($Byte in $Digest[0..15]) {
            $Alphabet[($Byte -shr 4)]
            $Alphabet[($Byte -band 15)]
        })
        $Origin = "chrome-extension://$ExtensionId/"
        Compile-App $Compiler $Stage $Origin

        New-Item -Path $Incoming -ItemType Directory | Out-Null
        Copy-Item -LiteralPath (Join-Path $Stage 'SocialInbox.exe'), (Join-Path $Stage 'SocialInboxBridge.exe') -Destination $Incoming
        Copy-Item -LiteralPath $Extension -Destination $Incoming -Recurse
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'HuongDan.html'), (Join-Path $PSScriptRoot 'Changelog.html') -Destination $Incoming

        $BridgeManifest = [ordered]@{
            name = $HostName
            description = 'Social Inbox for Windows'
            path = $BridgeExe
            type = 'stdio'
            allowed_origins = @($Origin)
        }
        [IO.File]::WriteAllText((Join-Path $Incoming 'bridge.json'), ($BridgeManifest | ConvertTo-Json), $Utf8)

        Assert-AppClosed
        Assert-InstallTree $AppPath
        if (Test-Path -LiteralPath $AppPath) { [IO.Directory]::Move($AppPath, $Backup) }
        try {
            [IO.Directory]::Move($Incoming, $AppPath)
            Register-Bridge (Join-Path $AppPath 'bridge.json')
        }
        catch {
            try {
                if (Test-Path -LiteralPath $AppPath) { [IO.Directory]::Move($AppPath, $Incoming) }
                if (Test-Path -LiteralPath $Backup) { [IO.Directory]::Move($Backup, $AppPath) }
            }
            catch {
                $RetainStage = $true
                throw "Khong khoi phuc duoc ban cu. Du lieu cai dat van nam tai $Stage"
            }
            throw
        }

        New-Item -Path $StartMenu -ItemType Directory -Force | Out-Null
        $Shell = New-Object -ComObject WScript.Shell
        $Link = $Shell.CreateShortcut($Shortcut)
        $Link.TargetPath = $AppExe
        $Link.WorkingDirectory = $AppPath
        $Link.Description = 'Social Inbox'
        $Link.Save()
        if ($FirstInstall) {
            New-Item -Path $RunKey -ErrorAction SilentlyContinue | Out-Null
            New-ItemProperty -LiteralPath $RunKey -Name 'SocialInbox' -PropertyType String -Value ('"' + $AppExe + '" --background') -Force | Out-Null
        }

        Start-Process -FilePath $AppExe
        Invoke-Item -LiteralPath (Join-Path $AppPath 'HuongDan.html')
        Write-Host "Da cai Social Inbox. Chon thu muc nay khi nap tien ich: $(Join-Path $AppPath 'Extension')"
    }
    finally {
        if (-not $RetainStage -and (Test-Path -LiteralPath $Stage)) {
            Remove-Item -LiteralPath $Stage -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
    exit 0
}
catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    exit 1
}
