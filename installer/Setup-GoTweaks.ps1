<#
.SYNOPSIS
    Does the actual work for GoTweaksSetup.exe (see GoTweaks.iss) and its uninstaller.

.DESCRIPTION
    Not meant to be started by hand. The wizard runs it elevated, one action at a time:

      InstallPackage  trust the certificate, close GoTweaks and Game Bar, install the app package
      SetupHelper     put the helper in place and create its startup task
      InstallExtra    install one optional program with winget (-WingetId)
      Uninstall       restore the system, then remove the app package and the certificate

    Exit codes: 0 = done, 1 = failed, 2 = done with a warning. For 1 and 2, the
    text for the user is written to -ResultFile. Details go to
    %TEMP%\GoTweaks-Setup.log.

    Keep this file ASCII only: Windows PowerShell 5.1 reads it without a BOM.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('InstallPackage', 'SetupHelper', 'InstallExtra', 'Uninstall')]
    [string]$Action,
    [string]$SourceDir,
    [string]$Version,
    [string]$WingetId,
    [string]$ResultFile
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$PackageName = 'PlayandBuildCustom.10365195AA1EC'
$HelperExeName = 'XboxGamingBarHelper.exe'
$TaskPath = '\GoTweaks\'
$TaskName = 'GoTweaksHelper'
$UpdateTaskName = 'GoTweaksUpdate' # runs the setup for an update from inside the app
$LogFile = Join-Path $env:TEMP 'GoTweaks-Setup.log'

function Write-Log([string]$Message) {
    try { Add-Content -LiteralPath $LogFile -Value "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') [$Action] $Message" -Encoding UTF8 }
    catch { }
}

function Exit-WithResult([int]$Code, [string]$Message) {
    Write-Log "Exit $Code $Message"
    if ($Message -and $ResultFile) { [IO.File]::WriteAllText($ResultFile, $Message) }
    exit $Code
}

# The package is installed per user. If a standard user typed in another account's
# password at the admin prompt, everything here would land in that other account.
function Assert-SameUser {
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $session = (Get-Process -Id $PID).SessionId
    $shell = Get-CimInstance Win32_Process -Filter "Name='explorer.exe' AND SessionId=$session" | Select-Object -First 1
    if (-not $shell) { Write-Log 'No desktop shell found, user check skipped.'; return }
    $owner = (Invoke-CimMethod -InputObject $shell -MethodName GetOwnerSid).Sid
    if ($owner -and $owner -ne $me) {
        throw 'GoTweaks has to be installed from a Windows account that is an administrator itself. Sign in with that account and run the setup again.'
    }
}

function Install-Certificate([string]$CertificatePath, [string]$BundlePath) {
    $certificate = New-Object Security.Cryptography.X509Certificates.X509Certificate2 $CertificatePath
    $signer = (Get-AuthenticodeSignature -LiteralPath $BundlePath).SignerCertificate
    if (-not $signer -or $signer.Thumbprint -ne $certificate.Thumbprint) {
        throw 'The app package in this setup is damaged or was changed. Please download the setup again.'
    }
    if (Test-Path "Cert:\LocalMachine\TrustedPeople\$($certificate.Thumbprint)") {
        Write-Log 'Certificate is already trusted.'
        return
    }
    Import-Certificate -FilePath $CertificatePath -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
    Write-Log "Certificate $($certificate.Thumbprint) trusted."
}

function Stop-GoTweaks {
    Stop-ScheduledTask -TaskPath $TaskPath -TaskName $TaskName -ErrorAction SilentlyContinue
    # The widget restarts the helper when it disappears, so the helper goes last.
    foreach ($name in 'GameBar', 'GameBarFTServer', 'GameBarPresenceWriter', 'XboxGamingBar', 'XboxGamingBarHelper') {
        Get-Process -Name $name -ErrorAction SilentlyContinue | Close-Process
    }
    # What the helper started from its own folder (PresentMon) would keep that folder in use.
    Get-Process | Where-Object { $_.Path -like "$(Get-HelperFolder)\*" } | Close-Process
}

function Close-Process {
    process {
        try {
            $_.Kill()
            [void]$_.WaitForExit(5000)
            Write-Log "Closed $($_.ProcessName) ($($_.Id))."
        }
        catch { Write-Log "Could not close a process: $($_.Exception.Message)" }
    }
}

function Install-Package([string]$BundlePath, [string]$DependencyDir) {
    $installed = Get-AppxPackage -Name $PackageName
    if ($installed -and [version]$installed.Version -gt [version]$Version) {
        throw "A newer version of GoTweaks ($($installed.Version)) is already installed. To go back to $Version, uninstall GoTweaks first."
    }

    $options = @{ Path = $BundlePath; ForceUpdateFromAnyVersion = $true; ForceApplicationShutdown = $true }
    try {
        Add-AppxPackage @options
    }
    catch {
        # 0x80073CF3: a framework package is missing. Only then bring our own copies, so
        # versions that other apps already use are left alone.
        if ($_.Exception.Message -notmatch '0x80073CF3') { throw }
        Write-Log "Installing framework packages first: $($_.Exception.Message)"
        $dependencies = @(Get-ChildItem -LiteralPath $DependencyDir -File | Where-Object { $_.Extension -in '.appx', '.msix' })
        Add-AppxPackage @options -DependencyPath $dependencies.FullName
    }

    $installed = Get-AppxPackage -Name $PackageName
    if (-not $installed) { throw 'Windows reported success, but the GoTweaks app is not installed.' }
    Write-Log "Package $($installed.PackageFullName) installed."
}

# Only administrators can change files here. The helper runs with admin rights, so it must not
# be in a folder where any other program could replace it.
function Get-HelperFolder {
    Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'GoTweaks\Helper'
}

# Up to version 0.3.2832 the helper was in the folder of the app. The new helper deletes it.
function Get-OldHelperExe {
    Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Filter "${PackageName}_*" -ErrorAction SilentlyContinue |
        ForEach-Object { Join-Path $_.FullName "LocalCache\GoTweaks\Helper\$HelperExeName" } |
        Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}

# A file can stay locked for a moment after its process was closed.
function Invoke-WithRetry([scriptblock]$Command) {
    for ($attempt = 1; ; $attempt++) {
        try { & $Command; return }
        catch {
            if ($attempt -ge 10) { throw }
            Start-Sleep -Milliseconds 500
        }
    }
}

# Copies the helper next to the installed one and then swaps the two. If something goes wrong,
# the installed one is still complete and is started again at the end of this script.
function Copy-HelperFiles([string]$Source, [string]$Target, [string]$PackageVersion) {
    if (-not (Test-Path -LiteralPath (Join-Path $Source $HelperExeName))) { throw "The helper is missing in $Source." }
    $new = "$Target.new"
    $old = "$Target.old"
    if (-not (Test-Path -LiteralPath $Target) -and (Test-Path -LiteralPath $old)) {
        # The last setup was interrupted in the middle of the swap.
        Rename-Item -LiteralPath $old -NewName (Split-Path $Target -Leaf)
    }
    foreach ($leftover in $new, $old) {
        if (Test-Path -LiteralPath $leftover) { Invoke-WithRetry { Remove-Item -LiteralPath $leftover -Recurse -Force } }
    }

    New-Item -ItemType Directory -Path $new -Force | Out-Null
    foreach ($file in Get-ChildItem -LiteralPath $Source -File | Where-Object { $_.Extension -in '.exe', '.dll', '.config' }) {
        Copy-Item -LiteralPath $file.FullName -Destination $new
    }
    # The app and the helper compare this with the version of the app.
    [IO.File]::WriteAllText((Join-Path $new '.version'), $PackageVersion)

    if (Test-Path -LiteralPath $Target) { Invoke-WithRetry { Rename-Item -LiteralPath $Target -NewName (Split-Path $old -Leaf) } }
    try {
        Invoke-WithRetry { Rename-Item -LiteralPath $new -NewName (Split-Path $Target -Leaf) }
    }
    catch {
        if (Test-Path -LiteralPath $old) { Rename-Item -LiteralPath $old -NewName (Split-Path $Target -Leaf) }
        throw
    }
    Remove-Item -LiteralPath $old -Recurse -Force -ErrorAction SilentlyContinue
}

function Start-HelperOnce([string]$Exe, [string[]]$Arguments, [int]$TimeoutSeconds) {
    $process = Start-Process -FilePath $Exe -ArgumentList $Arguments -WorkingDirectory (Split-Path $Exe) -WindowStyle Hidden -PassThru
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
        try { $process.Kill() } catch { }
        throw "The GoTweaks helper did not finish '$Arguments' within $TimeoutSeconds seconds."
    }
}

function Install-Helper {
    $package = Get-AppxPackage -Name $PackageName
    if (-not $package) { throw 'The GoTweaks app is not installed.' }

    $target = Get-HelperFolder
    $exe = Join-Path $target $HelperExeName
    Stop-GoTweaks
    Copy-HelperFiles (Join-Path $package.InstallLocation 'XboxGamingBarHelper') $target $package.Version
    Write-Log "Helper $($package.Version) copied to $target."

    # Creates the startup task and starts the helper through it.
    Start-HelperOnce $exe @('--setup') 90

    $task = Get-ScheduledTask -TaskPath $TaskPath -TaskName $TaskName -ErrorAction SilentlyContinue
    if (-not $task -or $task.Actions[0].Execute.Trim('"') -ne $exe) {
        throw 'The startup task of GoTweaks could not be created.'
    }

    for ($i = 0; $i -lt 30; $i++) {
        if (Get-Process -Name XboxGamingBarHelper -ErrorAction SilentlyContinue) { Write-Log 'Helper is running.'; return $true }
        Start-Sleep -Milliseconds 500
    }
    return $false
}

function Install-Extra {
    $winget = Get-Command winget.exe -ErrorAction SilentlyContinue
    if (-not $winget) { throw 'winget (App Installer) was not found on this PC.' }
    $output = & $winget.Source install --id $WingetId -e --source winget --silent --accept-package-agreements --accept-source-agreements --disable-interactivity 2>&1
    $code = $LASTEXITCODE
    Write-Log "winget $WingetId exit code $code. $(($output | Out-String).Trim())"
    # 0x8A15002B: already installed and up to date. 3010: done, restart needed.
    if ($code -notin 0, -1978335189, 3010) { throw "winget exit code $code" }
}

function Uninstall-GoTweaks([string]$CertificatePath) {
    $warnings = @()
    $package = Get-AppxPackage -Name $PackageName
    $exe = Join-Path (Get-HelperFolder) $HelperExeName
    if (-not (Test-Path -LiteralPath $exe)) { $exe = Get-OldHelperExe }

    Stop-GoTweaks
    if ($exe) {
        # Makes hidden controllers visible again, removes virtual ones and the startup task.
        try { Start-HelperOnce $exe @('--uninstall') 180 }
        catch { $warnings += $_.Exception.Message; Write-Log $_.Exception.Message }
    }
    elseif ($package) {
        $warnings += 'The GoTweaks helper was missing, so hidden controllers could not be restored. If a controller is missing, clear the device list in the HidHide Configuration Client.'
    }
    Unregister-ScheduledTask -TaskPath $TaskPath -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskPath $TaskPath -TaskName $UpdateTaskName -Confirm:$false -ErrorAction SilentlyContinue

    if ($package) {
        Remove-AppxPackage -Package $package.PackageFullName
        Write-Log "Package $($package.PackageFullName) removed."
    }
    else {
        # Windows deleted the data of the app with it, but the helper needed the folder again.
        # Not Remove-Item, which can follow links out of the folder.
        foreach ($folder in Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Packages') -Directory -Filter "${PackageName}_*" -ErrorAction SilentlyContinue) {
            try { [IO.Directory]::Delete($folder.FullName, $true); Write-Log "Deleted $($folder.FullName)." }
            catch { Write-Log "Could not delete $($folder.FullName): $($_.Exception.Message)" }
        }
    }

    # Exactly the certificate this setup came with, nothing else.
    if (Test-Path -LiteralPath $CertificatePath) {
        $thumbprint = (New-Object Security.Cryptography.X509Certificates.X509Certificate2 $CertificatePath).Thumbprint
        Remove-Item -LiteralPath "Cert:\LocalMachine\TrustedPeople\$thumbprint" -Force -ErrorAction SilentlyContinue
        Write-Log "Certificate $thumbprint removed."
    }
    return ($warnings -join "`r`n`r`n")
}

try {
    Write-Log "Start. Version=$Version Windows=$([Environment]::OSVersion.Version)"
    switch ($Action) {
        'InstallPackage' {
            Assert-SameUser
            $bundle = Get-ChildItem -LiteralPath $SourceDir -Filter '*.msixbundle' -File | Select-Object -First 1
            if (-not $bundle) { throw 'The app package is missing from this setup.' }
            Install-Certificate (Join-Path $SourceDir 'GoTweaks.cer') $bundle.FullName
            Stop-GoTweaks
            Install-Package $bundle.FullName $SourceDir
        }
        'SetupHelper' {
            if (-not (Install-Helper)) {
                Exit-WithResult 2 'GoTweaks is installed, but its helper has not started yet. Restart your device if the widget does not connect.'
            }
        }
        'InstallExtra' { Install-Extra }
        'Uninstall' {
            Assert-SameUser
            $warning = Uninstall-GoTweaks (Join-Path $PSScriptRoot 'GoTweaks.cer')
            if ($warning) { Exit-WithResult 2 $warning }
        }
    }
    Exit-WithResult 0 ''
}
catch {
    $failure = $_
    Write-Log "FAILED: $($failure | Out-String) $($failure.ScriptStackTrace)"
    if ($Action -in 'InstallPackage', 'SetupHelper' -and -not (Get-Process -Name XboxGamingBarHelper -ErrorAction SilentlyContinue)) {
        # An earlier version may still be installed and was closed above.
        Start-ScheduledTask -TaskPath $TaskPath -TaskName $TaskName -ErrorAction SilentlyContinue
    }
    Exit-WithResult 1 $failure.Exception.Message
}
