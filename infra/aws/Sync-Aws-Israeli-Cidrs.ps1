# ============================================
# Add missing Israeli CIDRs to live AWS HTTP/HTTPS security groups
# ============================================
# Setup scripts only fill the first 60 rules of a new group.
# Re-run this after israeli-cidrs.txt changes.
# Additive only: existing rules are never removed. A range already covered by a
# wider live rule is skipped. HTTPS overflows into <base>-2, <base>-3, ... groups
# when a group reaches the rules-per-group quota.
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
. (Join-Path $PSScriptRoot 'Aws-Cidr-Common.ps1')

$targets = @(
    @{ Role = 'http'; Port = 80; Overflow = $false }
    @{ Role = 'https'; Port = 443; Overflow = $true }
)

function Write-Step([string]$Message) {
    Write-Host ""
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Get-VpcQuota([string]$Code, [int]$Default) {
    $result = Invoke-AwsCli @('service-quotas', 'get-service-quota', '--region', $Region, '--service-code', 'vpc', '--quota-code', $Code, '--query', 'Quota.Value', '--output', 'text')
    if ($result.Code -ne 0) {
        Write-Warning "Could not read quota $Code; assuming $Default. $($result.Err)"
        return $Default
    }
    return [int][double]$result.Out
}

function Add-CidrBatch([string]$GroupId, [string]$GroupName, [int]$Port, [string[]]$Cidrs) {
    $permissions = @(@{
            IpProtocol = 'tcp'
            FromPort   = $Port
            ToPort     = $Port
            IpRanges   = @($Cidrs | ForEach-Object { @{ CidrIp = $_ } })
        })
    $path = Join-Path ([System.IO.Path]::GetTempPath()) "petel-cidr-$([guid]::NewGuid()).json"
    try {
        [System.IO.File]::WriteAllText($path, (ConvertTo-Json -InputObject $permissions -Depth 6))
        $uri = 'file://' + ($path -replace '\\', '/')
        Invoke-Aws @('ec2', 'authorize-security-group-ingress', '--region', $Region, '--group-id', $GroupId, '--ip-permissions', $uri) | Out-Null
    }
    catch { throw "Failed to add $($Cidrs.Count) rules to ${GroupName}: $_" }
    finally { Remove-Item $path -ErrorAction SilentlyContinue }
}

Initialize-AwsCli $Region

# Broadest first, so a wider range in the file also covers narrower ones.
$cidrs = @(Get-AllowlistRanges | Sort-Object Prefix, Start)
$envs = if ($Environment -eq 'both') { @('prod', 'test') } else { @($Environment) }
$maxRules = Get-VpcQuota 'L-0EA8095F' 60
$maxGroups = Get-VpcQuota 'L-2AFB9258' 5

Write-Host "Petel AWS Israeli CIDR sync  |  $Region  |  $($cidrs.Count) CIDRs  |  quota $maxRules rules x $maxGroups groups" -ForegroundColor Cyan
if ($DryRun) { Write-Host "DRY RUN" -ForegroundColor Yellow }

# Plan every environment before changing anything, so a capacity problem stops the whole run.
$plans = @()
foreach ($envName in $envs) {
    $instance = Get-RunningInstance $envName $Region
    $vpcGroups = @(Get-VpcSecurityGroups $instance.VpcId $Region)
    $attached = @($instance.SecurityGroups.GroupId)
    $groupTotal = $attached.Count

    foreach ($target in $targets) {
        Write-Step "$envName $($target.Role) port $($target.Port)"
        $baseName = "petel-$envName-sg-$($target.Role)"
        $groups = @(Get-GroupFamily $vpcGroups $baseName)
        if ($groups.Count -eq 0) { throw "No security groups found for $envName $($target.Role)" }
        Write-Host "Groups: $($groups.GroupName -join ', ')"

        $existing = @($groups | ForEach-Object { Get-PortCidrs $_ $target.Port } | Select-Object -Unique)
        if ($existing -contains '0.0.0.0/0') {
            Write-Host "Port $($target.Port) is already open to the world; skipping CIDR sync"
            continue
        }

        $covering = New-Object System.Collections.ArrayList
        foreach ($c in $existing) { [void]$covering.Add((ConvertTo-CidrRange $c)) }
        $missing = @()
        foreach ($c in $cidrs) {
            if (-not (Test-CidrCovered $c $covering)) {
                $missing += $c.Cidr
                [void]$covering.Add($c)
            }
        }
        Write-Host "Live CIDRs: $($existing.Count); missing: $($missing.Count)"

        $slots = @()
        foreach ($sg in $groups) {
            $isAttached = $attached -contains $sg.GroupId
            if (-not $isAttached) { $groupTotal++ }
            $slots += [pscustomobject]@{ Name = $sg.GroupName; Id = $sg.GroupId; Attach = -not $isAttached; Free = $maxRules - (Get-RuleCount $sg); Add = @() }
        }

        $offset = 0
        $next = $groups.Count + 1
        while ($groups.GroupName -contains "$baseName-$next") { $next++ }
        foreach ($slot in $slots) {
            if ($offset -ge $missing.Count) { break }
            if ($slot.Free -le 0) { continue }
            $take = [Math]::Min($slot.Free, $missing.Count - $offset)
            $slot.Add = @($missing[$offset..($offset + $take - 1)])
            $offset += $take
        }
        while ($offset -lt $missing.Count) {
            if (-not $target.Overflow) {
                throw "No free rule slots on $($target.Role) groups for $envName, and overflow is not configured"
            }
            $take = [Math]::Min($maxRules, $missing.Count - $offset)
            $slots += [pscustomobject]@{ Name = "$baseName-$next"; Id = $null; Attach = $true; Free = $maxRules; Add = @($missing[$offset..($offset + $take - 1)]) }
            $offset += $take
            $next++
            $groupTotal++
        }
        if ($groupTotal -gt $maxGroups) {
            throw "$envName would need $groupTotal security groups on one instance; the quota is $maxGroups. Nothing was changed."
        }

        $work = @($slots | Where-Object { $_.Add.Count -gt 0 -or $_.Attach })
        if ($work.Count -eq 0) { Write-Host "Already up to date"; continue }
        foreach ($slot in $work) {
            $state = if (-not $slot.Id) { ' (new group)' } elseif ($slot.Attach) { ' (not attached yet)' } else { '' }
            Write-Host "  $($slot.Name)${state}: +$($slot.Add.Count) rules"
            if ($slot.Add.Count -le 10) { $slot.Add | ForEach-Object { Write-Host "    $_" } }
        }
        Write-Host "Security groups on instance after sync: $groupTotal of $maxGroups"
        $plans += [pscustomobject]@{ Env = $envName; Port = $target.Port; Instance = $instance; Slots = $work }
    }
}

if ($DryRun) {
    Write-Host ""
    Write-Host "Dry run complete. Nothing was changed." -ForegroundColor Green
    return
}

$attachedByInstance = @{}
foreach ($plan in $plans) {
    Write-Step "Applying $($plan.Env) port $($plan.Port)"
    $instanceId = $plan.Instance.InstanceId
    if (-not $attachedByInstance.ContainsKey($instanceId)) {
        $attachedByInstance[$instanceId] = @($plan.Instance.SecurityGroups.GroupId)
    }
    foreach ($slot in $plan.Slots) {
        if (-not $slot.Id) {
            $slot.Id = Invoke-Aws @('ec2', 'create-security-group', '--region', $Region, '--group-name', $slot.Name, '--description', 'Petel overflow HTTPS from Israel', '--vpc-id', $plan.Instance.VpcId, '--tag-specifications', "ResourceType=security-group,Tags=[{Key=Name,Value=$($slot.Name)}]", '--query', 'GroupId', '--output', 'text')
            Write-Host "Created $($slot.Name) ($($slot.Id))"
        }
        if ($slot.Add.Count -gt 0) {
            Add-CidrBatch $slot.Id $slot.Name $plan.Port $slot.Add
            Write-Host "Added $($slot.Add.Count) rules to $($slot.Name)"
        }
        if ($slot.Attach) {
            $attachedByInstance[$instanceId] = @($attachedByInstance[$instanceId]) + $slot.Id
            Invoke-Aws (@('ec2', 'modify-instance-attribute', '--region', $Region, '--instance-id', $instanceId, '--groups') + $attachedByInstance[$instanceId]) | Out-Null
            Write-Host "Attached $($slot.Name) to $instanceId"
        }
    }
}

Write-Host ""
Write-Host "Done." -ForegroundColor Green
