<#
.SYNOPSIS
  Lets Dispatch send mail through your own Microsoft 365 tenant, as the mailboxes you name and no others.

.DESCRIPTION
  Creates an app registration for Dispatch and gives it permission to send through Exchange Online's role-based
  access for applications, limited to the members of one security group. It never grants the tenant-wide
  Mail.Send permission, which would let the app send as anyone.

  Run it again with other mailboxes to add them. To remove one, take it out of the group.

  You need to be able to register apps in Microsoft Entra and be an Exchange administrator (Organization
  Management). A Global Administrator can do both.

.PARAMETER Mailbox
  The mailboxes Dispatch may send as, separated by commas. Shared mailboxes work and need no license.

.PARAMETER AllowLargeMessages
  Also allows messages over about 3 MB. Microsoft requires Mail.ReadWrite for these, so the app can then read the
  named mailboxes too. Use a mailbox that holds nothing private.

.PARAMETER RenewSecret
  Creates a new client secret for the existing app and changes nothing else.

.EXAMPLE
  .\connect-microsoft-365.ps1 -Mailbox alerts@example.com,scanner@example.com
#>
[CmdletBinding()]
param(
    [string[]]$Mailbox,
    [switch]$AllowLargeMessages,
    [switch]$RenewSecret,
    [string]$AppName = 'Dispatch SMTP Relay',
    [ValidateRange(1, 24)][int]$SecretMonths = 12
)

$ErrorActionPreference = 'Stop'

# "powershell -File" passes a,b as one string.
$Mailbox = @($Mailbox | ForEach-Object { "$_" -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if (-not $RenewSecret -and $Mailbox.Count -eq 0) {
    throw 'Name at least one mailbox, for example: -Mailbox alerts@example.com'
}

$modules = @('Microsoft.Graph.Authentication', 'Microsoft.Graph.Applications')
if (-not $RenewSecret) { $modules = @('ExchangeOnlineManagement') + $modules }
foreach ($name in $modules) {
    if (-not (Get-Module -ListAvailable -Name $name)) {
        Write-Host "Installing the PowerShell module $name for your user..."
        Install-Module $name -Scope CurrentUser -Force -AllowClobber
    }
}

# Sign in to both before changing anything. Exchange goes first because loading the Graph module first can break it.
if (-not $RenewSecret) {
    Write-Host 'Sign in to Exchange Online...'
    Connect-ExchangeOnline -ShowBanner:$false
}
Write-Host 'Sign in to Microsoft Entra...'
Connect-MgGraph -Scopes 'Application.ReadWrite.All' -NoWelcome
$tenantId = (Get-MgContext).TenantId
if (-not $RenewSecret) {
    $exchangeTenant = (Get-ConnectionInformation | Where-Object { $_.State -eq 'Connected' } | Select-Object -Last 1).TenantID
    if ("$exchangeTenant" -ne "$tenantId") {
        throw "You signed in to two different tenants ($exchangeTenant and $tenantId). Run this again and use the same one."
    }
    foreach ($m in $Mailbox) { $null = Get-Mailbox -Identity $m }   # stops here if one isn't a mailbox
}

# --- App registration ---------------------------------------------------------------------------
$filterName = $AppName -replace "'", "''"
$apps = @(Get-MgApplication -Filter "displayName eq '$filterName'")
if ($apps.Count -gt 1) { throw "There are $($apps.Count) apps named '$AppName'. Delete the extra ones or pass -AppName." }
if ($apps.Count -eq 0) {
    if ($RenewSecret) { throw "No app named '$AppName' was found in this tenant." }
    $app = New-MgApplication -DisplayName $AppName -SignInAudience 'AzureADMyOrg'
} else {
    $app = $apps[0]
}

if (-not $RenewSecret) {
    $sp = Get-MgServicePrincipal -Filter "appId eq '$($app.AppId)'" | Select-Object -First 1
    if (-not $sp) { $sp = New-MgServicePrincipal -AppId $app.AppId }

    # --- Exchange: who the app may send as ------------------------------------------------------
    if ((Get-OrganizationConfig).IsDehydrated) {
        Write-Host 'Preparing this tenant for custom permissions (first time only)...'
        Enable-OrganizationCustomization
    }

    $groupName = "$AppName senders"
    $group = Get-DistributionGroup -Identity $groupName -ErrorAction SilentlyContinue
    if (-not $group) {
        $group = New-DistributionGroup -Name $groupName -Type Security
        Set-DistributionGroup -Identity $groupName -HiddenFromAddressListsEnabled $true
    }
    $members = @(Get-DistributionGroupMember -Identity $groupName -ResultSize Unlimited | ForEach-Object { "$($_.ExternalDirectoryObjectId)" })
    foreach ($m in $Mailbox) {
        if ($members -notcontains "$((Get-Mailbox -Identity $m).ExternalDirectoryObjectId)") {
            Add-DistributionGroupMember -Identity $groupName -Member $m
        }
    }

    if (-not (Get-ManagementScope -Identity $groupName -ErrorAction SilentlyContinue)) {
        $dn = $group.DistinguishedName -replace "'", "''"
        $null = New-ManagementScope -Name $groupName -RecipientRestrictionFilter "MemberOfGroup -eq '$dn'"
    }

    if (-not (Get-ServicePrincipal -Identity $sp.Id -ErrorAction SilentlyContinue)) {
        # Exchange can take a moment to see an app that was only just registered.
        for ($try = 1; ; $try++) {
            try { $null = New-ServicePrincipal -AppId $app.AppId -ObjectId $sp.Id -DisplayName $AppName; break }
            catch { if ($try -ge 6) { throw }; Start-Sleep -Seconds 10 }
        }
    }

    $roles = @('Application Mail.Send')
    if ($AllowLargeMessages) { $roles += 'Application Mail.ReadWrite' }
    foreach ($role in $roles) {
        $assignment = "$AppName - $($role -replace '^Application ', '')"
        if (-not (Get-ManagementRoleAssignment -Identity $assignment -ErrorAction SilentlyContinue)) {
            $null = New-ManagementRoleAssignment -Name $assignment -App $sp.Id -Role $role -CustomResourceScope $groupName
        }
    }

    # A tenant-wide grant adds to the limited one and would cancel the limit.
    $graphGrants = @(Get-MgServicePrincipalAppRoleAssignment -ServicePrincipalId $sp.Id)
    if ($graphGrants.Count -gt 0) {
        Write-Warning "'$AppName' also has permissions granted in Microsoft Entra. If one of them is Mail.Send, the app can send as anyone. Remove it under Enterprise applications, Permissions."
    }

    Write-Host ''
    Write-Host 'Mailboxes checked (InScope should be True; a mailbox added just now can take a while to show it):'
    foreach ($m in $Mailbox) {
        Test-ServicePrincipalAuthorization -Identity $sp.Id -Resource $m |
            Select-Object @{ n = 'Mailbox'; e = { $m } }, RoleName, InScope | Format-Table -AutoSize | Out-Host
    }
}

# --- Client secret ------------------------------------------------------------------------------
# No secret yet also covers a first run that stopped halfway.
if ($RenewSecret -or @($app.PasswordCredentials).Count -eq 0) {
    $expires = (Get-Date).ToUniversalTime().AddMonths($SecretMonths)
    $secret = Add-MgApplicationPassword -ApplicationId $app.Id -PasswordCredential @{ displayName = 'Dispatch'; endDateTime = $expires }
    Write-Host ''
    Write-Host 'Enter these in Dispatch. The secret is shown only this once.'
    Write-Host "  Tenant ID:      $tenantId"
    Write-Host "  Client ID:      $($app.AppId)"
    Write-Host "  Client secret:  $($secret.SecretText)"
    Write-Host ''
    Write-Host "The secret stops working on $($expires.ToString('yyyy-MM-dd')). Before then, run this script with -RenewSecret."
} else {
    Write-Host ''
    Write-Host 'Done. Dispatch keeps using the client secret it already has. If you no longer have it, run this with -RenewSecret.'
}
if (-not $RenewSecret) { Write-Host 'New access can take up to 2 hours to start working.' }
