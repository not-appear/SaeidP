# SaeidP

**SaeidP — Windows PC client for free internet**, built on **PattN 8.0.6-P56** with two layers on top:

1. **SaeidN extras** (from `not-appear/saeidn`, 8.0.6-S36): Per-App bypass (hot toggle), network diagnostics, smart select + auto-fallback + Iran preset, Favorites, subscription categories, Own List (direct exceptions), resilient subscription update, custom config inbound injector, legacy outbound migrator, download/upload speed test with history, in-app self-update with SHA-256 verification, Decoy222/SNI spoofing logic, core routing, orphan core reaper.
2. **SaeidPG design & features**:
   - **AMOLED Dark + Emerald Mint theme** (Sp3 redesign) — base `#0B0F14`, cards `#111820`, hairlines `#1E293B`, emerald accent `#10B981` (`#34D399` light / `#059669` dark) reserved for live/connected and selection, amber `#F59E0B/#FBBF24` for connecting, muted cool gray `#94A3B8` for secondary labels; opaque `#0B0F14` bottom status bar, card-framed toolbar and profile grid, thin per-group colored borders (8-colour SaeidPG palette); shield icon.
   - **Reversible Cloudflare `dialMode` preset** (per config & per subscription):
     - **Mode 1 (default)** — IPv4 Decoy222: editable IPv4 (default `188.114.99.0`) + editable decoy domain (default `chatgpt.com` → `Decoy222.auto.<domain>`), `finalMask` & `echConfigList` cleared, fingerprint `chrome`.
     - **Mode 2** — IPv6 oob.0: editable Cloudflare IPv6 (default `2606:4700:3030::6815:1001`), `dialMode = oob.0`, `finalMask`/`echConfigList`/fingerprint kept.
     - Byte-for-byte snapshot/restore on OFF, `PROFILE` overrides `SUBSCRIPTION`, preserved across subscription refreshes, amber/cyan markers on active configs.
   - **DNS / IPv6 leak guard** — TUN DNS hijack rule enforced ahead of catch-all rules, DNS module queries proxied, IPv6 status verified.
   - **In-app updater** pointed to `not-appear/SaeidP/releases/latest` (asset digest SHA-256 verified).
   - **Sp3 stability & speed**: editor save paths hardened (no unhandled exceptions from config editors, invalid core names refused with a message), streaming backup archive (no temp folder copy, `CompressionLevel.Optimal`, sub-folders preserved on restore, stage timings logged).
   - **Sp4 startup hotfix**: the MaterialDesign `BundledTheme` secondary colour is now a real `SecondaryColor` member (`Cyan` — `Grey` only exists in `PrimaryColor` and crashed `App.InitializeComponent()` in Sp3), unhandled exceptions before the normal log is ready are appended to `startup-error.log` next to `SaeidP.exe`, and a reflection test guards the `App.xaml` theme colours against the MaterialDesignColors enums.
   - **Sp5 polish & Decoy222/TUN alignment with PattN**: bright readable tooltips (`#16202B` surface, `#E6EDF3` text, `#334155` hairline, 8px corners) and snackbars (`#18232F` surface, bright text, up to 820 wide wrapping in full instead of being clipped at 568×36); the active/selected profile row is one seamless emerald band (no per-cell green boxes: the row carries the tint plus top/bottom hairlines, the row header carries a 4px emerald accent bar and bold emerald number); sing-box `tls.spoof` (WinDivert) is used strictly in proxy mode as administrator and every other Decoy222 case on Windows goes straight to Xray with `streamSettings.sockopt.dialMode` unchanged like upstream PattN (bundled Xray pinned to `v26.12.27`, which runs Decoy222 on Windows), with a core's own concise startup error surfaced in the wrapping snackbar.

- Version: **8.0.6-Sp5**
- Upstream base: `patterniha/PattN` `8.0.6-P56` (`928e7b9b`)
- Bundled Xray core: `patterniha/Xray-core` `v26.12.27`
- Repository: https://github.com/not-appear/SaeidP
