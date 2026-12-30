# ============================================
# Check or grant HTTPS access for a client IP on the AWS servers
# ============================================
# Without -Add this is read-only.
#
# Examples:
#   .\infra\aws\Resolve-Aws-IpAccess.ps1 -IpAddress 78.138.57.138
#   .\infra\aws\Resolve-Aws-IpAccess.ps1 -Add -Cidr 78.138.56.0/23 -Note "Exelera Telecom (AS208905), IL; covers 78.138.57.138"
# ============================================

param(
    [Parameter(Mandatory = $true, ParameterSetName = 'Check')]
    [string]$IpAddress,

    [Parameter(Mandatory = $true, ParameterSetName = 'Add')]
    [switch]$Add,

    [Parameter(Mandatory = $true, ParameterSetName = 'Add')]
    [string[]]$Cidr,

    [Parameter(Mandatory = $true, ParameterSetName = 'Add')]
    [string]$Note,

    [string]$Region = 'il-central-1'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Aws-Cidr-Common.ps1')

if ($Add) {
    $Note = ($Note -replace '[\r\n]+', ' ').Trim()
    if (-not $Note) { throw 'Provide -Note describing the provider and the IP this covers.' }
    $known = New-Object System.Collections.ArrayList
    foreach ($r in (Get-AllowlistRanges)) { [void]$known.Add($r) }
    $new = @()
    # powershell -File passes "a,b" as one string.
    foreach ($item in ($Cidr -split '[,\s]+' | Where-Object { $_ })) {
        $range = ConvertTo-CidrRange $item
        if ($range.Prefix -lt 16) { throw "$item is wider than /16. Edit israeli-cidrs.txt by hand if this is intended." }
        if (Test-CidrCovered $range $known) { Write-Host "$($range.Cidr) is already in israeli-cidrs.txt"; continue }
        $new += $range.Cidr
        [void]$known.Add($range)
    }
    Initialize-AwsCli $Region
    if ($new.Count -gt 0) {
        $text = [System.IO.File]::ReadAllText($AwsCidrFile)
        $nl = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }
        $lead = if ($text.EndsWith("`n")) { '' } else { $nl }
        [System.IO.File]::AppendAllText($AwsCidrFile, $lead + "# $Note$nl" + ($new -join $nl) + $nl)
        Write-Host "Recorded $($new -join ', ') in israeli-cidrs.txt"
    }
    & (Join-Path $PSScriptRoot 'Sync-Aws-Israeli-Cidrs.ps1') -Environment both -Region $Region
    return
}

$IpAddress = $IpAddress.Trim()
$ipNumber = ConvertTo-IpNumber $IpAddress
$single = ConvertTo-CidrRange "$IpAddress/32"

function Find-Match($Ranges) {
    return ($Ranges | Where-Object { $_.Start -le $ipNumber -and $_.End -ge $ipNumber } | Select-Object -First 1)
}

function Get-Lookup([string]$Url) {
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        return Invoke-RestMethod -Uri $Url -TimeoutSec 20 -UseBasicParsing
    }
    catch { return $null }
}

function Get-RipeGeo([string]$Resource) {
    $geo = Get-Lookup "https://stat.ripe.net/data/maxmind-geo-lite/data.json?resource=$Resource"
    if (-not $geo) { return $null }
    return , @($geo.data.located_resources | ForEach-Object { $_.locations } | Where-Object { $_ })
}

Initialize-AwsCli $Region

$status = [ordered]@{}
foreach ($envName in 'prod', 'test') {
    $instance = Get-RunningInstance $envName $Region
    $attached = @($instance.SecurityGroups.GroupId)
    $hit = $null
    foreach ($sg in (Get-VpcSecurityGroups $instance.VpcId $Region)) {
        if ($attached -notcontains $sg.GroupId) { continue }
        $match = Find-Match @(Get-PortCidrs $sg 443 | ForEach-Object { ConvertTo-CidrRange $_ })
        if ($match) { $hit = "ALLOWED by $($match.Cidr) in $($sg.GroupName)"; break }
    }
    $status[$envName] = if ($hit) { $hit } else { 'BLOCKED' }
}
$fileMatch = Find-Match (Get-AllowlistRanges)

$overview = Get-Lookup "https://stat.ripe.net/data/prefix-overview/data.json?resource=$IpAddress"
$info = Get-Lookup "https://ipinfo.io/$IpAddress/json"
$ipGeo = Get-RipeGeo $IpAddress

$asn = $null; $provider = $null; $announced = $null
if ($overview -and $overview.data.announced) {
    $announced = $overview.data.resource
    $first = @($overview.data.asns)[0]
    if ($first) { $asn = "AS$($first.asn)"; $provider = $first.holder }
}
elseif ($info -and $info.org -match '^(AS\d+)\s+(.*)$') { $asn = $Matches[1]; $provider = $Matches[2] }

$country = $null; $city = $null
if ($ipGeo) { $country = $ipGeo[0].country; $city = $ipGeo[0].city }
if (-not $country -and $info) { $country = $info.country; $city = $info.city }
$otherCountry = if ($info -and $info.country -and $info.country -ne $country) { $info.country } else { $null }

$suggested = $null; $reason = $null
$blocked = @($status.Values | Where-Object { $_ -eq 'BLOCKED' }).Count -gt 0
if ($blocked) {
    $slash24 = (ConvertTo-CidrRange "$IpAddress/24").Cidr
    $hosting = 'amazon|aws|google|microsoft|cloudflare|akamai|oracle|digitalocean|hetzner|ovh|linode|vultr|m247|datacamp|cdn77|packethub|zscaler|cisco|opendns|vpn|hosting|cloud|data ?cent|leaseweb|contabo|choopa|g-core|gcore'
    if ($fileMatch) {
        $suggested = $fileMatch.Cidr; $reason = 'Already in israeli-cidrs.txt but not live; run the sync script.'
    }
    elseif (-not $country) {
        $reason = 'Lookup services were unreachable. Look up the provider and country another way.'
    }
    elseif ($otherCountry -eq 'IL') {
        $reason = "Sources disagree ($country vs IL). Confirm the location before adding."
    }
    elseif ($country -ne 'IL') {
        $reason = "Geolocated in $country. Do not add without explicit approval."
    }
    elseif ("$provider" -match $hosting) {
        $suggested = $slash24; $reason = 'Cloud, hosting, or VPN provider: only the /24.'
    }
    elseif (-not $announced) {
        $suggested = $slash24; $reason = 'Announced range unknown: only the /24.'
    }
    else {
        $range = ConvertTo-CidrRange $announced
        $rangeGeo = Get-RipeGeo $announced
        $foreign = @($rangeGeo | Where-Object { $_.country -ne 'IL' })
        if ($range.Prefix -lt 16) {
            $suggested = $slash24; $reason = "Announced range $announced is wider than /16: only the /24."
        }
        elseif (-not $rangeGeo) {
            $suggested = $slash24; $reason = "Could not check geolocation of $announced`: only the /24."
        }
        elseif ($foreign.Count -gt 0) {
            $suggested = $slash24; $reason = "Announced range $announced is partly outside Israel: only the /24."
        }
        else {
            $suggested = $announced; $reason = 'Announced range of the provider, geolocated in Israel.'
        }
    }
}

[pscustomobject]@{
    IpAddress       = $IpAddress
    Prod            = $status['prod']
    Test            = $status['test']
    InAllowlistFile = if ($fileMatch) { $fileMatch.Cidr } else { 'no' }
    Provider        = if ($provider) { "$provider ($asn)" } else { 'unknown (lookup failed)' }
    AnnouncedRange  = if ($announced) { $announced } else { 'unknown' }
    Country         = if ($country) { "$country $city".Trim() + $(if ($otherCountry) { " (ipinfo says $otherCountry)" }) } else { 'unknown (lookup failed)' }
    SuggestedCidr   = if ($suggested) { $suggested } else { 'none' }
    Reason          = if ($reason) { $reason } else { 'Already allowed in both environments.' }
} | Format-List
