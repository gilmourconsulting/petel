---
name: aws-ip-access
description: >-
  Check and fix client IP access to the Petel AWS servers (ath.petel.site,
  meitar.petel.site, ath-test.petel.site), which only accept HTTPS from an
  Israeli CIDR allowlist. Use when the user says an IP or client cannot connect,
  is blocked, or times out, asks whether an IP is open or allowed, or asks to
  add an IP or range to the allowlist.
---

# AWS IP access

Go straight to AWS (`il-central-1`). The Azure scripts in the repo root (`Apply-AppService-IP-Restrictions.ps1`, `Fix-API-Security.ps1`) and the Azure edge-security docs are obsolete for this.

Run from the repo root. The scripts handle the Norton TLS certificate workaround themselves.

## 1. Check

```powershell
./infra/aws/Resolve-Aws-IpAccess.ps1 -IpAddress <ip>
```

Read-only. Reports live access on prod and test, the provider, the country, and a suggested range.

If the provider or country lookup failed, fetch these with the web fetch tool:

- `https://stat.ripe.net/data/prefix-overview/data.json?resource=<ip>` (provider and announced range)
- `https://stat.ripe.net/data/maxmind-geo-lite/data.json?resource=<ip-or-range>`
- `https://ipinfo.io/<ip>/json`

## 2. Already allowed

The allowlist is not the cause. Check, in order:

- The user's current public IP, and whether a VPN or proxy is on.
- DNS for the hostname against the instance's public IP.
- Services over SSM on `petel-prod-app` (`ath-api`, `ath-blazor`, `nginx`) or `petel-test-app` (also `assist-api`, `assist-blazor`). See `docs/aws-setup.md`.

## 3. Blocked

Use `SuggestedCidr`:

- Israeli ISP: the provider's announced range.
- Cloud, hosting, or VPN provider, or a range partly outside Israel: only the Israeli `/24`. Review the provider name yourself, since the script matches on keywords.
- Outside Israel, or sources disagree: report it and add nothing without explicit approval.
- Already in the file but not live: run `./infra/aws/Sync-Aws-Israeli-Cidrs.ps1`.

## 4. Apply

Apply only when the user asked to add, allow, open, or fix access. Otherwise show the proposal and wait.

```powershell
./infra/aws/Resolve-Aws-IpAccess.ps1 -Add -Cidr <range> -Note "<provider> (AS<n>), <city> / IL; covers <ip>"
```

This appends to `infra/aws/israeli-cidrs.txt` and syncs prod and test. Separate several ranges with commas. No redeploy is needed. Keep the file change on `main` or a branch that will be merged soon, so the file matches the live rules.

## 5. Verify and reply

Re-run the check, then reply briefly with the IP, provider, range added (or proposed), and the result for each environment.
