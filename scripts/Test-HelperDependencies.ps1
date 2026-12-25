<#
.SYNOPSIS
    Checks that every assembly the helper references can be found at runtime.

.DESCRIPTION
    Reads the references of each managed .exe/.dll in the folder and looks for
    them in the same folder or in the .NET Framework / GAC. Honours the binding
    redirects in XboxGamingBarHelper.exe.config. The helper itself is not run.
    Exits with an error if anything is missing.

    Must run in Windows PowerShell 5.1 (Build.ps1 starts it that way).

.PARAMETER Path
    Folder with the built helper.
#>
param([Parameter(Mandatory = $true)][string]$Path)

$ErrorActionPreference = 'Stop'
$Path = (Resolve-Path $Path).Path

$redirects = @{}
$config = Join-Path $Path 'XboxGamingBarHelper.exe.config'
if (Test-Path $config) {
    [xml]$xml = Get-Content $config
    foreach ($d in $xml.GetElementsByTagName('dependentAssembly')) {
        if ($d.bindingRedirect) { $redirects[$d.assemblyIdentity.name] = [version]$d.bindingRedirect.newVersion }
    }
}

$local = @{}
foreach ($file in Get-ChildItem $Path -File | Where-Object { $_.Extension -in '.dll', '.exe' }) {
    try { $local[[Reflection.AssemblyName]::GetAssemblyName($file.FullName).Name] = $file.FullName }
    catch [BadImageFormatException] { } # native binary
}

$problems = @()
foreach ($name in $local.Keys) {
    $assembly = [Reflection.Assembly]::ReflectionOnlyLoad([IO.File]::ReadAllBytes($local[$name]))
    foreach ($ref in $assembly.GetReferencedAssemblies()) {
        if ($ref.ContentType -eq 'WindowsRuntime' -or $ref.Name -eq 'Windows') { continue }
        $wanted = if ($redirects.ContainsKey($ref.Name)) { $redirects[$ref.Name] } else { $ref.Version }
        if ($local.ContainsKey($ref.Name)) {
            $have = [Reflection.AssemblyName]::GetAssemblyName($local[$ref.Name]).Version
            if ($have -eq $wanted -or -not $ref.GetPublicKeyToken()) { continue }
        }
        else { $have = 'missing' }
        $full = New-Object Reflection.AssemblyName $ref.FullName
        $full.Version = $wanted
        # A normal load applies .NET Framework version unification, like the helper does at runtime.
        # It searches the GAC and powershell.exe's own folder, never the helper folder.
        try { [void][Reflection.Assembly]::Load($full.FullName); continue } catch { }
        $problems += [pscustomobject]@{ Assembly = $ref.Name; Wanted = $wanted; Have = $have; NeededBy = $name }
    }
}

if ($problems) {
    $problems | Sort-Object Assembly, NeededBy | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
    Write-Host "$($problems.Count) unresolved assembly reference(s)." -ForegroundColor Red
    exit 1
}
Write-Host "All references of $($local.Count) managed assemblies resolve." -ForegroundColor Green
exit 0
