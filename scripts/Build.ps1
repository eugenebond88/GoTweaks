<#
.SYNOPSIS
    Builds the signed GoTweaks x64 package. Does not install anything.

.DESCRIPTION
    Needs Visual Studio or Build Tools with the UWP workload and the
    Windows 10.0.26100 SDK. The .NET Framework 4.8 Developer Pack, the ADLX
    submodule and a .pfx file are not required.

    The package is signed with a self-signed certificate kept in the current
    user's certificate store (created on first use, private key not exportable).
    Its subject must match the Publisher in Package.appxmanifest.

.PARAMETER Configuration
    Release (default) or Debug.

.PARAMETER BumpVersion
    Increment the build number in Package.appxmanifest. Needed when installing
    over a build that has the same version.

.PARAMETER Installer
    Also build and sign GoTweaksSetup_<version>.exe (needs Inno Setup 6), the file
    for a GitHub release. It ends up in the dist folder.

.PARAMETER HelperOnly
    Only compile the helper (fast check, no package).

.EXAMPLE
    .\scripts\Build.ps1
    .\scripts\Build.ps1 -BumpVersion -Installer
    .\scripts\Build.ps1 -HelperOnly
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [switch]$BumpVersion,
    [switch]$Installer,
    [switch]$HelperOnly
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$helperProject = Join-Path $repoRoot 'XboxGamingBarHelper\XboxGamingBarHelper.csproj'
$packageProject = Join-Path $repoRoot 'XboxGamingBarPackage\XboxGamingBarPackage.wapproj'
$manifestPath = Join-Path $repoRoot 'XboxGamingBarPackage\Package.appxmanifest'

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) { throw 'Visual Studio or Build Tools not found (vswhere.exe is missing).' }
$msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\amd64\MSBuild.exe' |
    Select-Object -First 1
if (-not $msbuild) { throw 'MSBuild not found.' }

if ($Installer) {
    $iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe" |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup' }
}

$common = @(
    "-p:SolutionDir=$repoRoot\",
    "-p:Configuration=$Configuration",
    '-p:Platform=x64',
    '-nologo', '-m', '-v:quiet', '-clp:ErrorsOnly;Summary'
)

function Invoke-MSBuild([string]$Step, [string[]]$Arguments) {
    Write-Host "== $Step" -ForegroundColor Cyan
    & $msbuild @Arguments @common | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$Step failed (exit code $LASTEXITCODE)." }
}

# Separate run: the helper project imports a targets file that this restore provides.
Invoke-MSBuild 'Restore helper packages' @($helperProject, '-t:Restore', '-p:RestorePackagesConfig=true')

function Test-HelperFolder([string]$Folder) {
    Write-Host '== Check helper dependencies' -ForegroundColor Cyan
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'Test-HelperDependencies.ps1') `
        -Path $Folder | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'The helper is missing assemblies it needs at runtime.' }
}

# Checks the files inside the finished package, not the build folder: the two can differ.
function Test-PackagedHelper([string]$BundlePath) {
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $temp = Join-Path ([IO.Path]::GetTempPath()) "GoTweaksPackageCheck_$([Guid]::NewGuid().ToString('N'))"
    $helper = Join-Path $temp 'helper'
    New-Item -ItemType Directory $helper -Force | Out-Null
    try {
        $bundle = [IO.Compression.ZipFile]::OpenRead($BundlePath)
        try {
            $msix = $bundle.Entries | Where-Object { $_.Name -like '*_x64.msix' } | Select-Object -First 1
            if (-not $msix) { throw "No x64 package inside $BundlePath." }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($msix, "$temp\app.msix")
        }
        finally { $bundle.Dispose() }

        $package = [IO.Compression.ZipFile]::OpenRead("$temp\app.msix")
        try {
            foreach ($entry in $package.Entries) {
                if ($entry.FullName -notmatch '^XboxGamingBarHelper/[^/]+$') { continue }
                $target = Join-Path $helper ([Uri]::UnescapeDataString($entry.Name))
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target)
            }
        }
        finally { $package.Dispose() }

        if (-not (Test-Path "$helper\XboxGamingBarHelper.exe")) { throw 'The package contains no helper.' }
        Test-HelperFolder $helper
    }
    finally { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue }
}

if ($HelperOnly) {
    Invoke-MSBuild 'Build helper' @($helperProject, '-t:Build')
    Test-HelperFolder (Join-Path $repoRoot "XboxGamingBarHelper\bin\x64\$Configuration")
    return
}

# Signing certificate
[xml]$manifest = Get-Content $manifestPath
$publisher = $manifest.Package.Identity.Publisher
$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.Subject -eq $publisher -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(1) } |
    Sort-Object NotAfter -Descending | Select-Object -First 1
if (-not $cert) {
    Write-Host "== Creating signing certificate ($publisher)" -ForegroundColor Cyan
    $cert = New-SelfSignedCertificate -Type Custom -Subject $publisher -FriendlyName 'GoTweaks local build' `
        -KeyUsage DigitalSignature -KeyExportPolicy NonExportable -CertStoreLocation Cert:\CurrentUser\My `
        -NotAfter (Get-Date).AddYears(5) `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
}

# Done here because the project's own IncrementBuildNumber target runs after MSBuild
# has already read the version, so its new number only applies to the next build.
if ($BumpVersion) {
    $old = [version]$manifest.Package.Identity.Version
    $new = "$($old.Major).$($old.Minor).$($old.Build + 1).$($old.Revision)"
    $manifest.Package.Identity.Version = $new
    $manifest.Save($manifestPath)
    Write-Host "== Version $old -> $new" -ForegroundColor Cyan
}

# The packaging step reuses its file lists from the previous build and then leaves out
# files that were added since, so always start it without them.
foreach ($folder in 'obj', 'bin') {
    $stale = Join-Path $repoRoot "XboxGamingBarPackage\$folder\x64\$Configuration"
    if (Test-Path -LiteralPath $stale) { Remove-Item -LiteralPath $stale -Recurse -Force }
}

Invoke-MSBuild 'Build and sign package' @(
    $packageProject, '-restore', '-t:Build',
    '-p:GenerateAppxPackageOnBuild=true',
    '-p:UapAppxPackageBuildMode=SideloadOnly',
    '-p:AppxBundle=Always', '-p:AppxBundlePlatforms=x64',
    '-p:AppxSymbolPackageEnabled=false',
    '-p:GenerateTemporaryStoreCertificate=false',
    '-p:AppxPackageSigningEnabled=true',
    '-p:PackageCertificateKeyFile=',
    "-p:PackageCertificateThumbprint=$($cert.Thumbprint)",
    '-p:SkipInstallExe=true',
    '-p:SkipVersionBump=true'
)

[xml]$manifest = Get-Content $manifestPath
$version = $manifest.Package.Identity.Version
$output = Get-ChildItem (Join-Path $repoRoot 'XboxGamingBarPackage\AppPackages') -Directory |
    Where-Object { $_.Name -like "*_${version}_*Test" } |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $output) { throw "Build reported success but no package folder for $version was found." }

$bundlePath = Get-ChildItem $output.FullName -Filter '*.msixbundle' | Select-Object -First 1 -ExpandProperty FullName
if (-not $bundlePath) { throw "No .msixbundle in $($output.FullName)." }
Test-PackagedHelper $bundlePath

Copy-Item (Join-Path $repoRoot 'XboxGamingBarPackage\InstallTemplate\Install GoTweaks.ps1') $output.FullName -Force
Write-Host "Built $version`: $($output.FullName)" -ForegroundColor Green

if ($Installer) {
    Write-Host '== Build installer' -ForegroundColor Cyan
    $dist = Join-Path $repoRoot 'dist'
    New-Item -ItemType Directory $dist -Force | Out-Null
    & $iscc /Qp "/DAppVersion=$version" "/DPackageDir=$($output.FullName)" "/O$dist" (Join-Path $repoRoot 'installer\GoTweaks.iss') | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Building the installer failed (exit code $LASTEXITCODE)." }

    # The update inside the app only runs a setup that is signed with the same key as the
    # installed version (UpdateSignature.cs).
    $setup = Join-Path $dist "GoTweaksSetup_$version.exe"
    Set-AuthenticodeSignature -LiteralPath $setup -Certificate $cert -HashAlgorithm SHA256 | Out-Null
    $signature = Get-AuthenticodeSignature -LiteralPath $setup
    if ($signature.Status -in 'NotSigned', 'HashMismatch' -or $signature.SignerCertificate.Thumbprint -ne $cert.Thumbprint) {
        throw "The setup could not be signed ($($signature.Status))."
    }
    Write-Host "Release file: $setup" -ForegroundColor Green
}