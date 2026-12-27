# ============================================
# Add missing Israeli CIDRs to live AWS HTTP/HTTPS security groups
# ============================================
# Setup scripts only populate a group when it has fewer than 10 rules.
# Re-run this after israeli-cidrs.txt changes.
# Prod HTTPS is split across overflow groups when a group hits the 60-rule quota.
#
# Examples:
#   .\infra\aws\Sync-Aws-Israeli-Cidrs.ps1
#   .\infra\aws\Sync-Aws-Israeli-Cidrs.ps1 -Environment prod
#   .\infra\aws\Sync-Aws-Israeli-Cidrs.ps1 -DryRun
# ============================================

param(
    [ValidateSet('test', 'prod', 'both')]
    [string]$Environment = 'both',

    [string]$Region = 'il-central-1',

    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$CidrFile = Join-Path $Here 'israeli-cidrs.txt'
$MaxRulesPerGroup = 60

$targetsByEnv = @{
    test = @(
        @{ Role = 'http'; Port = 80; Names = @('petel-test-sg-http'); Instance = 'petel-test-app'; OverflowPrefix = $null }
        @{ Role = 'https'; Port = 443; Names = @('petel-test-sg-https'); Instance = 'petel-test-app'; OverflowPrefix = 'petel-test-sg-https' }
    )
    prod = @(
        @{ Role = 'http'; Port = 80; Names = @('petel-prod-sg-http'); Instance = 'petel-prod-app'; OverflowPrefix = $null }
        @{ Role = 'https'; Port = 443; Names = @('petel-prod-sg-https', 'petel-prod-sg-https-2', 'petel-prod-sg-https-3', 'petel-prod-sg-https-4'); Instance = 'petel-prod-app'; OverflowPrefix = 'petel-prod-sg-https' }
    )
}

function Write-Step([string]$Message) {
    Write-Host ""
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Get-CidrList {
    $cidrs = Get-Content $CidrFile | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') }
    if ($cidrs.Count -lt 20) { throw "Israeli CIDR list looks too short: $($cidrs.Count)" }
    return $cidrs
}

function Get-SecurityGroup([string]$Name) {
    $json = aws ec2 describe-security-groups --region $Region --filters "Name=group-name,Values=$Name" --output json
    if ($LASTEXITCODE -ne 0) { throw "Failed to describe security group $Name" }
    $parsed = $json | ConvertFrom-Json
    return ($parsed.SecurityGroups | Select-Object -First 1)
}

function Get-PortCidrs($SecurityGroup, [int]$Port) {
    $found = @()
    foreach ($perm in @($SecurityGroup.IpPermissions)) {
        if ($perm.IpProtocol -ne 'tcp') { continue }
        if ([int]$perm.FromPort -ne $Port -or [int]$perm.ToPort -ne $Port) { continue }
        foreach ($range in @($perm.IpRanges)) {
            if ($range.CidrIp) { $found += $range.CidrIp }
        }
    }
    return $found
}

function Get-RuleCount($SecurityGroup) {
    $count = 0
    foreach ($perm in @($SecurityGroup.IpPermissions)) {
        $count += @($perm.IpRanges).Count
        $count += @($perm.Ipv6Ranges).Count
        $count += @($perm.UserIdGroupPairs).Count
        $count += @($perm.PrefixListIds).Count
    }
    return $count
}

function Get-RunningInstance([string]$NameTag) {
    $json = aws ec2 describe-instances --region $Region --filters "Name=tag:Name,Values=$NameTag" "Name=instance-state-name,Values=running" --output json
    if ($LASTEXITCODE -ne 0) { throw "Failed to describe instance $NameTag" }
    $parsed = $json | ConvertFrom-Json
    $instance = $parsed.Reservations.Instances | Select-Object -First 1
    if (-not $instance) { throw "Running instance not found: $NameTag" }
    return $instance
}

function Get-NextOverflowName([string]$Prefix, [string[]]$ExistingNames) {
    $n = 2
    while ($ExistingNames -contains "$Prefix-$n") { $n++ }
    return "$Prefix-$n"
}

function Add-OverflowGroup {
    param(
        [string]$Name,
        [string]$VpcId,
        [string]$InstanceId,
        [string[]]$CurrentGroupIds
    )
    if ($DryRun) {
        Write-Host "Would create and attach $Name"
        return [pscustomobject]@{
            GroupId        = 'dry-run'
            GroupName      = $Name
            IpPermissions  = @()
        }
    }

    $sgId = aws ec2 create-security-group --region $Region --group-name $Name --description "Petel overflow HTTPS from Israel" --vpc-id $VpcId --query GroupId --output text
    if ($LASTEXITCODE -ne 0) { throw "Failed to create security group $Name" }
    aws ec2 create-tags --region $Region --resources $sgId --tags "Key=Name,Value=$Name" | Out-Null
    $newIds = @($CurrentGroupIds + $sgId)
    aws ec2 modify-instance-attribute --region $Region --instance-id $InstanceId --groups $newIds | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Failed to attach $Name to $InstanceId" }
    Write-Host "Created and attached $Name ($sgId)"
    return (Get-SecurityGroup $Name)
}

$cidrs = Get-CidrList
$envs = if ($Environment -eq 'both') { @('test', 'prod') } else { @($Environment) }

Write-Host "Petel AWS Israeli CIDR sync  |  $Region  |  $($cidrs.Count) CIDRs" -ForegroundColor Cyan
if ($DryRun) { Write-Host "DRY RUN" -ForegroundColor Yellow }

foreach ($envName in $envs) {
    foreach ($target in $targetsByEnv[$envName]) {
        Write-Step "$envName $($target.Role) port $($target.Port)"

        $groups = @()
        foreach ($name in $target.Names) {
            $sg = Get-SecurityGroup $name
            if ($sg) { $groups += $sg }
        }
        if ($groups.Count -eq 0) { throw "No security groups found for $envName $($target.Role)" }

        $existing = @()
        foreach ($sg in $groups) {
            $existing += @(Get-PortCidrs $sg $target.Port)
        }
        $existing = @($existing | Select-Object -Unique)
        Write-Host "Groups: $($groups.GroupName -join ', ')"

        if ($existing -contains '0.0.0.0/0') {
            Write-Host "Port $($target.Port) is already open to the world; skipping CIDR sync"
            continue
        }

        $missing = @($cidrs | Where-Object { $existing -notcontains $_ })
        Write-Host "Covered CIDRs: $($existing.Count); missing: $($missing.Count)"

        if ($missing.Count -eq 0) {
            Write-Host "Already up to date"
            continue
        }

        $pendingCounts = @{}
        foreach ($sg in $groups) {
            $pendingCounts[$sg.GroupId] = Get-RuleCount $sg
        }

        foreach ($cidr in $missing) {
            $dest = $null
            foreach ($sg in $groups) {
                if ($pendingCounts[$sg.GroupId] -lt $MaxRulesPerGroup) {
                    $dest = $sg
                    break
                }
            }

            if (-not $dest) {
                if (-not $target.OverflowPrefix) {
                    throw "No free rule slots on $($target.Role) groups for $envName, and overflow is not configured"
                }
                $instance = Get-RunningInstance $target.Instance
                $overflowName = Get-NextOverflowName $target.OverflowPrefix @($groups.GroupName)
                $dest = Add-OverflowGroup -Name $overflowName -VpcId $groups[0].VpcId -InstanceId $instance.InstanceId -CurrentGroupIds @($instance.SecurityGroups.GroupId)
                $groups += $dest
                $pendingCounts[$dest.GroupId] = 0
            }

            if ($DryRun) {
                Write-Host "Would add $cidr to $($dest.GroupName)"
                $pendingCounts[$dest.GroupId]++
                continue
            }

            aws ec2 authorize-security-group-ingress --region $Region --group-id $dest.GroupId --protocol tcp --port $target.Port --cidr $cidr | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "Failed to add $cidr to $($dest.GroupName)" }
            Write-Host "Added $cidr to $($dest.GroupName)"
            $pendingCounts[$dest.GroupId]++
        }
    }
}

Write-Host ""
Write-Host "Done." -ForegroundColor Green
