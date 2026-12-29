# SaeidP

**SaeidP — Windows PC client for free internet**, built on **PattN 8.0.6-P56** with two layers on top:

1. **SaeidN extras** (from `not-appear/saeidn`, 8.0.6-S36): Per-App bypass (hot toggle), network diagnostics, smart select + auto-fallback + Iran preset, Favorites, subscription categories, Own List (direct exceptions), resilient subscription update, custom config inbound injector, legacy outbound migrator, download/upload speed test with history, in-app self-update with SHA-256 verification, Decoy222/SNI spoofing logic, core routing, orphan core reaper.
2. **SaeidPG design & features**:
   - **Calm AMOLED Emerald theme** — background `#0B0F14`, surface `#131922`, emerald `#2DD4A0` reserved for live/connected, amber `#F59E0B/#FBBF24` for connecting, muted cool gray `#94A3B8` for protocol labels; shield icon.
   - **Reversible Cloudflare `dialMode` preset** (per config & per subscription):
     - **Mode 1 (default)** — IPv4 Decoy222: editable IPv4 (default `188.114.99.0`) + editable decoy domain (default `chatgpt.com` → `Decoy222.auto.<domain>`), `finalMask` & `echConfigList` cleared, fingerprint `chrome`.
     - **Mode 2** — IPv6 oob.0: editable Cloudflare IPv6 (default `2606:4700:3030::6815:1001`), `dialMode = oob.0`, `finalMask`/`echConfigList`/fingerprint kept.
     - Byte-for-byte snapshot/restore on OFF, `PROFILE` overrides `SUBSCRIPTION`, preserved across subscription refreshes, amber/cyan markers on active configs.
   - **DNS / IPv6 leak guard** — TUN DNS hijack rule enforced ahead of catch-all rules, DNS module queries proxied, IPv6 status verified.
   - **In-app updater** pointed to `not-appear/SaeidP/releases/latest` (asset digest SHA-256 verified).

- Version: **8.0.6-Sp2**
- Upstream base: `patterniha/PattN` `8.0.6-P56` (`928e7b9b`)
- Repository: https://github.com/not-appear/SaeidP
