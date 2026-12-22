# Microsoft 365 DNS snapshot — 2026-12-22

Captured at approximately 00:35 UTC (December 21 Pacific time) after adding DMARC. Source: the Microsoft 365 admin center record lists for both domains, cross-checked against public DNS (Cloudflare resolver `1.1.1.1`). This is a read-only inventory and a **redacted backup**, not an importable zone file or authorization to change DNS. Verification values are deliberately omitted; obtain them from the Microsoft 365 DNS export or reissue them from the verifying service when restoring. Provider-managed SOA and zone metadata are not included.

## Records common to both zones

Names in the table are relative to each zone; `@` is the zone apex. TTLs are configured values from Microsoft 365, not the remaining TTL reported by a resolver. Targets are fully qualified.

| Name | Type | Value | TTL (seconds) |
| --- | --- | --- | ---: |
| `@` | NS | `ns1.bdm.microsoftonline.com.` | 3600 |
| `@` | NS | `ns2.bdm.microsoftonline.com.` | 3600 |
| `@` | NS | `ns3.bdm.microsoftonline.com.` | 3600 |
| `@` | NS | `ns4.bdm.microsoftonline.com.` | 3600 |
| `_dmarc` | TXT | `v=DMARC1; p=none;` | 3600 |
| `s` | CNAME | `jamula-links.pages.dev.` | 43200 |
| `autodiscover` | CNAME | `autodiscover.outlook.com.` | 3600 |
| `enterpriseenrollment` | CNAME | `enterpriseenrollment-s.manage.microsoft.com.` | 3600 |
| `enterpriseregistration` | CNAME | `enterpriseregistration.windows.net.` | 3600 |
| `lyncdiscover` | CNAME | `webdir.online.lync.com.` | 3600 |
| `sip` | CNAME | `sipdir.online.lync.com.` | 3600 |
| `_sip._tls` | SRV | `100 1 443 sipdir.online.lync.com.` | 3600 |
| `_sipfederationtls._tcp` | SRV | `100 1 5061 sipfed.online.lync.com.` | 3600 |

DMARC is non-enforcing (`p=none`), with no aggregate or forensic report destination. A DNS lookup confirms publication, not outbound mail alignment or delivery.

## `jamula.net`

| Name | Type | Value or record description | TTL (seconds) |
| --- | --- | --- | ---: |
| `@` | A | `20.109.133.32` | 3600 |
| `@` | MX | `0 jamula-net.mail.protection.outlook.com.` | 3600 |
| `@` | TXT | `v=spf1 include:spf.protection.outlook.com -all` | 1800 |
| `@` | TXT | Microsoft verification (two records; values omitted) | 1800 |
| `@` | TXT | Google site verification (two records; values omitted) | 1800 |
| `_dnsauth` | TXT | Domain validation (value omitted) | 3600 |
| `_dnsauth.www` | TXT | Domain validation (value omitted) | 3600 |
| `_github-pages-challenge-jamula` | TXT | GitHub Pages verification (value omitted) | 86400 |
| `asuid.wp` | TXT | Azure App Service verification (value omitted) | 3600 |
| `selector1._domainkey` | CNAME | `selector1-jamula-net._domainkey.jamulacom.onmicrosoft.com.` | 3600 |
| `selector2._domainkey` | CNAME | `selector2-jamula-net._domainkey.jamulacom.onmicrosoft.com.` | 3600 |
| `wp` | CNAME | `jampres.azurewebsites.net.` | 3600 |
| `www` | CNAME | `victorious-ocean-0d4abea1e.3.azurestaticapps.net.` | 3600 |

## `jamula.com`

| Name | Type | Value or record description | TTL (seconds) |
| --- | --- | --- | ---: |
| `@` | A | `20.252.61.163` | 3600 |
| `@` | MX | `0 jamula-com.mail.protection.outlook.com.` | 3600 |
| `@` | TXT | `v=spf1 include:spf.protection.outlook.com -all` | 3600 |
| `@` | TXT | Google site verification (value omitted) | 3600 |
| `_dnsauth` | TXT | Domain validation (value omitted) | 3600 |
| `_dnsauth.www` | TXT | Domain validation (value omitted) | 3600 |
| `_github-pages-challenge-jamula` | TXT | GitHub Pages verification (value omitted) | 86400 |
| `selector1._domainkey` | CNAME | `selector1-jamula-com._domainkey.jamulacom.onmicrosoft.com.` | 3600 |
| `selector2._domainkey` | CNAME | `selector2-jamula-com._domainkey.jamulacom.onmicrosoft.com.` | 3600 |
| `www` | CNAME | `icy-ocean-051fbab1e.5.azurestaticapps.net.` | 3600 |

## App hostnames not configured at capture

Public DNS returned `NXDOMAIN` for `travel.jamula.net`, `travel.jamula.com`, `games.jamula.net`, and `games.jamula.com`. These are planned exact hostnames, not wildcard records. The `/travel` paths on `s.jamula.net` and `www.jamula.net` are HTTP routing, not DNS; see the [URL routing inventory](url-routing.md).
