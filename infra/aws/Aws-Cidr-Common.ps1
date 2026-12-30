# Shared helpers for Sync-Aws-Israeli-Cidrs.ps1 and Resolve-Aws-IpAccess.ps1.
# Dot-source this file. Works in Windows PowerShell 5.1 and PowerShell 7.

$AwsCidrFile = Join-Path $PSScriptRoot 'israeli-cidrs.txt'

function Invoke-AwsCli([string[]]$Arguments) {
    # Windows PowerShell turns redirected stderr into a terminating error under 'Stop'.
    $ErrorActionPreference = 'Continue'
    $output = & aws @Arguments 2>&1
    $code = $LASTEXITCODE
    $stdout = @($output | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] }) -join "`n"
    $stderr = @($output | Where-Object { $_ -is [System.Management.Automation.ErrorRecord] } | ForEach-Object { "$_" }) -join "`n"
    return [pscustomobject]@{ Code = $code; Out = $stdout; Err = $stderr }
}

function Invoke-Aws([string[]]$Arguments) {
    $result = Invoke-AwsCli $Arguments
    if ($result.Code -ne 0) { throw "aws $($Arguments -join ' ') failed: $($result.Err)" }
    return $result.Out
}

function Initialize-AwsCli([string]$Region) {
    $probe = @('sts', 'get-caller-identity', '--region', $Region, '--output', 'json')
    $result = Invoke-AwsCli $probe
    if ($result.Code -eq 0) { return }
    if ($result.Err -notmatch 'CERTIFICATE_VERIFY_FAILED|SSL validation failed' -or $env:AWS_CA_BUNDLE -or -not (Test-Path 'Cert:\')) {
        throw "AWS CLI check failed: $($result.Err)"
    }

    # Antivirus TLS inspection (Norton Web Shield) re-signs traffic with a root that
    # only the Windows certificate store trusts.
    $bundle = Join-Path $env:TEMP 'petel-aws-ca-bundle.pem'
    $certs = foreach ($store in 'Cert:\LocalMachine\Root', 'Cert:\LocalMachine\CA', 'Cert:\CurrentUser\Root', 'Cert:\CurrentUser\CA') {
        Get-ChildItem $store -ErrorAction SilentlyContinue
    }
    $sb = New-Object System.Text.StringBuilder
    foreach ($cert in ($certs | Sort-Object Thumbprint -Unique)) {
        [void]$sb.AppendLine('-----BEGIN CERTIFICATE-----')
        [void]$sb.AppendLine([Convert]::ToBase64String($cert.RawData, 'InsertLineBreaks'))
        [void]$sb.AppendLine('-----END CERTIFICATE-----')
    }
    [System.IO.File]::WriteAllText($bundle, $sb.ToString())
    $env:AWS_CA_BUNDLE = $bundle
    Write-Host "AWS CLI TLS check failed; using the Windows certificate store ($bundle)" -ForegroundColor DarkGray
    Invoke-Aws $probe | Out-Null
}

function ConvertTo-IpNumber([string]$Ip) {
    if ($Ip -notmatch '^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$') { throw "Invalid IPv4 address: $Ip" }
    [long]$value = 0
    for ($i = 1; $i -le 4; $i++) {
        $octet = [int]$Matches[$i]
        if ($octet -gt 255) { throw "Invalid IPv4 address: $Ip" }
        $value = $value * 256 + $octet
    }
    return $value
}

function ConvertFrom-IpNumber([long]$Value) {
    return '{0}.{1}.{2}.{3}' -f (($Value -shr 24) -band 255), (($Value -shr 16) -band 255), (($Value -shr 8) -band 255), ($Value -band 255)
}

function ConvertTo-CidrRange([string]$Cidr) {
    $parts = $Cidr.Trim() -split '/'
    if ($parts.Count -ne 2 -or $parts[1] -notmatch '^\d{1,2}$' -or [int]$parts[1] -gt 32) { throw "Invalid IPv4 CIDR: $Cidr" }
    $prefix = [int]$parts[1]
    [long]$size = [long]1 -shl (32 - $prefix)
    [long]$ip = ConvertTo-IpNumber $parts[0]
    [long]$start = $ip - ($ip % $size)
    return [pscustomobject]@{
        Cidr   = "$(ConvertFrom-IpNumber $start)/$prefix"
        Start  = $start
        End    = $start + $size - 1
        Prefix = $prefix
    }
}

function Test-CidrCovered($Range, $Covering) {
    foreach ($c in $Covering) {
        if ($c.Start -le $Range.Start -and $c.End -ge $Range.End) { return $true }
    }
    return $false
}

function Get-AllowlistRanges {
    $ranges = @(Get-Content $AwsCidrFile | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') } | ForEach-Object { ConvertTo-CidrRange $_ })
    if ($ranges.Count -lt 20) { throw "Israeli CIDR list looks too short: $($ranges.Count)" }
    return $ranges
}

function Get-RunningInstance([string]$EnvName, [string]$Region) {
    $name = "petel-$EnvName-app"
    $json = Invoke-Aws @('ec2', 'describe-instances', '--region', $Region, '--filters', "Name=tag:Name,Values=$name", 'Name=instance-state-name,Values=running', '--output', 'json')
    $instance = ($json | ConvertFrom-Json).Reservations.Instances | Select-Object -First 1
    if (-not $instance) { throw "Running instance not found: $name" }
    return $instance
}

function Get-VpcSecurityGroups([string]$VpcId, [string]$Region) {
    $json = Invoke-Aws @('ec2', 'describe-security-groups', '--region', $Region, '--filters', "Name=vpc-id,Values=$VpcId", '--output', 'json')
    return @(($json | ConvertFrom-Json).SecurityGroups)
}

# Returns the base group followed by its numbered overflow groups (<base>-2, <base>-3, ...).
function Get-GroupFamily($Groups, [string]$BaseName) {
    $pattern = '^' + [regex]::Escape($BaseName) + '(?:-(\d+))?$'
    return @($Groups | Where-Object { $_.GroupName -match $pattern } | Sort-Object {
            if ($_.GroupName -eq $BaseName) { 1 } else { [int]($_.GroupName.Substring($BaseName.Length + 1)) }
        })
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
        if (-not $perm) { continue }
        $count += @($perm.IpRanges).Count
        $count += @($perm.Ipv6Ranges).Count
        $count += @($perm.UserIdGroupPairs).Count
        $count += @($perm.PrefixListIds).Count
    }
    return $count
}
