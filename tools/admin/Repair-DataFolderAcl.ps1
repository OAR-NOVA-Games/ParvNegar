<#
.SYNOPSIS
  Administrator-controlled setup and repair of the ParvNegar data-folder ACL (SESSION-SECURITY.md section 7,
  owner decision O-ACL approved 2026-11-30). Run from an elevated Windows PowerShell 5.1 or later.

  Resulting policy (no file content is touched, nothing is deleted):
    SYSTEM                    Full control
    Administrators            Full control
    "ParvNegar Users" group   Modify  (read, write, create, rename, delete; no permission or ownership change)
    -Account (optional)       Modify  (only for an account the administrator names explicitly)
  Inheritance from %ProgramData% is removed. Everyone, Users, Authenticated Users, Interactive, Guests and
  Anonymous are removed. Grants use security identifiers, so localized Windows group names do not matter.
  A junction or symbolic link is refused. The folder is not changed while ParvNegar is running
  (the data-root lock file parvnegar.lock is held).

  Membership of "ParvNegar Users" is an operating-system prerequisite only. Every user still signs in to
  ParvNegar with their own ParvNegar account and password.

.PARAMETER CreateGroup
  Create the local group "ParvNegar Users" when it does not exist.
.PARAMETER AddMember
  Windows accounts to add to the group (for example "SCHOOL-PC\Secretary"). Existing members are kept.
.PARAMETER WhatIf
  Report what would change; change nothing.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File Repair-DataFolderAcl.ps1 -CreateGroup -AddMember "SCHOOL-PC\Secretary"
#>
param(
    [string]$Root = (Join-Path $env:ProgramData "OARNOVA\ParvNegar"),
    [string]$GroupName = "ParvNegar Users",
    [switch]$CreateGroup,
    [string[]]$AddMember = @(),
    [string[]]$Account = @(),
    [switch]$WhatIf
)
$ErrorActionPreference = "Stop"

function Resolve-Sid([string]$name) {
    try { return (New-Object Security.Principal.NTAccount($name)).Translate([Security.Principal.SecurityIdentifier]).Value }
    catch { return $null }
}

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { Write-Host "Run this script from an elevated (administrator) PowerShell."; exit 2 }
if (-not (Test-Path -LiteralPath $Root)) { Write-Host "Data folder not found: $Root"; exit 2 }
$item = Get-Item -LiteralPath $Root -Force
if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { Write-Host "Refused: the data folder is a junction or symbolic link. Move the real folder into place first."; exit 3 }

# Exclusion: never change the ACL while a ParvNegar process holds the installation-wide data-root lock.
$lockPath = Join-Path $Root "parvnegar.lock"
$lock = $null
try {
    if ((Test-Path -LiteralPath $lockPath) -and ((Get-Item -LiteralPath $lockPath -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { Write-Host "Refused: parvnegar.lock is a link."; exit 3 }
    $lock = [IO.File]::Open($lockPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
} catch [IO.IOException] {
    Write-Host "ParvNegar is running (the data folder is in use). Close ParvNegar in every Windows session, then run this script again."
    exit 4
}

try {
    $groupQualified = "$env:COMPUTERNAME\$GroupName"
    $groupSid = Resolve-Sid $groupQualified
    if (-not $groupSid -and $CreateGroup) {
        if ($WhatIf) { Write-Host "WhatIf: would create local group '$GroupName'." }
        else {
            # net.exe works on Windows 7 SP1 to Windows 11 (New-LocalGroup needs PowerShell 5.1 with the LocalAccounts module).
            & net.exe localgroup "$GroupName" /add /comment:"Windows accounts allowed to open the ParvNegar data folder" | Out-Null
            if ($LASTEXITCODE -ne 0) { Write-Host "Could not create the local group '$GroupName'."; exit 1 }
            $groupSid = Resolve-Sid $groupQualified
        }
    }
    if (-not $groupSid -and -not $WhatIf) { Write-Host "Local group '$GroupName' not found. Use -CreateGroup, or name -Account explicitly."; if ($Account.Count -eq 0) { exit 2 } }

    foreach ($m in $AddMember) {
        if (-not (Resolve-Sid $m)) { Write-Host "Unknown Windows account: $m"; exit 2 }
        if ($WhatIf) { Write-Host "WhatIf: would add '$m' to '$GroupName'."; continue }
        & net.exe localgroup "$GroupName" "$m" /add 2>$null | Out-Null # exit code 2 when already a member
    }

    $grants = @("*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F")
    if ($groupSid) { $grants += "*${groupSid}:(OI)(CI)M" }
    foreach ($a in $Account) {
        $sid = Resolve-Sid $a
        if (-not $sid) { Write-Host "Unknown Windows account: $a"; exit 2 }
        $grants += "*${sid}:(OI)(CI)M"
    }
    $broad = @("*S-1-1-0", "*S-1-5-32-545", "*S-1-5-11", "*S-1-5-4", "*S-1-5-32-546", "*S-1-5-7")

    if ($WhatIf) {
        Write-Host "WhatIf: would remove inheritance, grant $($grants -join ' '), remove $($broad -join ' ')."
        & icacls $Root
        exit 0
    }
    & icacls $Root /inheritance:r | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host "icacls /inheritance:r failed; the folder content is unchanged."; exit 1 }
    & icacls $Root /grant:r @grants | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host "icacls /grant failed. Check: icacls `"$Root`""; exit 1 }
    & icacls $Root /remove:g @broad | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host "icacls /remove failed. Check: icacls `"$Root`""; exit 1 }
    & icacls $Root
    Write-Host "DATA_FOLDER_ACL_OK"
}
finally {
    if ($lock) { $lock.Dispose() }
}
