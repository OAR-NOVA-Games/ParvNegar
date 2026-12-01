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
  Production ownership model (review closure 2026-12-01): the Administrators group becomes the owner of the
  folder and everything in it, so no standard account keeps the implicit right to change permissions. A
  standard account that had Full control or permission-change rights on the folder keeps access, reduced to
  Modify; each one is reported. No entry is removed silently: explicit entries on subfolders are reported, and
  are reset to the inherited policy only with -ResetSubfolders.
  A junction or symbolic link is refused. The folder is not changed while ParvNegar is running
  (the data-root lock file parvnegar.lock is held).

  Membership of "ParvNegar Users" is an operating-system prerequisite only. Every user still signs in to
  ParvNegar with their own ParvNegar account and password.

.PARAMETER CreateGroup
  Create the local group "ParvNegar Users" when it does not exist.
.PARAMETER AddMember
  Windows accounts to add to the group (for example "SCHOOL-PC\Secretary"). Existing members are kept.
.PARAMETER ResetSubfolders
  Replace explicit entries on subfolders and files with the inherited policy (icacls /reset). Reported first.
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
    [switch]$ResetSubfolders,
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

    # Standard accounts with Full control, permission-change or ownership rights on the root (for example the
    # account that created the folder): they keep access, reduced to Modify.
    $excessive = [int]([Security.AccessControl.FileSystemRights]::ChangePermissions -bor [Security.AccessControl.FileSystemRights]::TakeOwnership) -bor 0x10000000
    $keepFull = @("S-1-5-18", "S-1-5-32-544")
    $downgrade = @()
    foreach ($rule in (Get-Acl -LiteralPath $Root).GetAccessRules($true, $false, [Security.Principal.SecurityIdentifier])) {
        $sid = $rule.IdentityReference.Value
        if ($rule.AccessControlType -ne [Security.AccessControl.AccessControlType]::Allow -or $keepFull -contains $sid) { continue }
        if (([int]$rule.FileSystemRights -band $excessive) -ne 0 -and $downgrade -notcontains $sid) { $downgrade += $sid }
    }
    # Explicit entries below the root (reported; reset only with -ResetSubfolders).
    $explicitBelow = @(Get-ChildItem -LiteralPath $Root -Recurse -Force -ErrorAction SilentlyContinue |
        Where-Object { -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } |
        Where-Object { @((Get-Acl -LiteralPath $_.FullName).GetAccessRules($true, $false, [Security.Principal.SecurityIdentifier])).Count -gt 0 } |
        ForEach-Object { $_.FullName })

    foreach ($sid in $downgrade) { Write-Host "Reduced to Modify (had permission-change rights): $sid" }
    foreach ($p in $explicitBelow) { Write-Host "Explicit entries below the root: $p" }
    if ($WhatIf) {
        Write-Host "WhatIf: would remove inheritance, grant $($grants -join ' '), remove $($broad -join ' '), set the owner to Administrators (whole tree)."
        if ($ResetSubfolders) { Write-Host "WhatIf: would reset explicit entries below the root." }
        & icacls $Root
        exit 0
    }
    & icacls $Root /inheritance:r | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host "icacls /inheritance:r failed; the folder content is unchanged."; exit 1 }
    & icacls $Root /grant:r @grants | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host "icacls /grant failed. Check: icacls `"$Root`""; exit 1 }
    & icacls $Root /remove:g @broad | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host "icacls /remove failed. Check: icacls `"$Root`""; exit 1 }
    foreach ($sid in $downgrade) {
        & icacls $Root /grant:r "*${sid}:(OI)(CI)M" | Out-Null
        if ($LASTEXITCODE -ne 0) { Write-Host "icacls could not reduce $sid to Modify. Check: icacls `"$Root`""; exit 1 }
    }
    & icacls $Root /setowner "*S-1-5-32-544" /T /C /Q | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host "icacls /setowner failed for some items. Check: icacls `"$Root`""; exit 1 }
    if ($ResetSubfolders -and $explicitBelow.Count -gt 0) {
        & icacls (Join-Path $Root "*") /reset /T /C /Q | Out-Null
        if ($LASTEXITCODE -ne 0) { Write-Host "icacls /reset failed for some items. Check: icacls `"$Root`""; exit 1 }
    }
    & icacls $Root
    Write-Host "DATA_FOLDER_ACL_OK"
}
finally {
    if ($lock) { $lock.Dispose() }
}
