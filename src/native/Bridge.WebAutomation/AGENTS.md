# Native isolated Google Translate Web provider

Scope: files under `src/native/Bridge.WebAutomation`.

This is the only production subtree allowed to use Microsoft Playwright for .NET. Use the exact pinned package version, installed Microsoft Edge Stable via channel `msedge`, headless mode, and a product-owned non-persistent browser context. Do not install or bundle a Playwright-downloaded browser.

Allowed:
- consumer `https://translate.google.com/` text-page navigation and visible DOM interaction;
- browser-level `FillAsync`/bounded keyboard input with exact source readback;
- a separately selected and gated consumer-page `text=` URL-state strategy inside the disposable context;
- strict source/target pane locators, rendered language controls, mutation/stability observation, and a separately implemented witness;
- synthetic-case screenshots or sanitized DOM structure for evidence;
- bounded launch recovery, request deadlines, cancellation, kill switch, idle cleanup, and context recycling.

Forbidden:
- the owner’s main browser profile or any imported/exported storage state;
- cookies, passwords, tokens, history, account/session inspection, or arbitrary profile paths;
- exposed remote-debugging TCP ports, direct private translation RPCs/endpoints, response interception used to copy RPCs, Cloud Translation, Gemini, or third-party relays;
- stealth/evasion, automation-marker hiding, user-agent spoofing, CAPTCHA solving, proxy/account rotation, fingerprint spoofing, or automatic continuation through manual gates;
- silent provider or input-strategy fallback, bulk/background scraping, and source/result/source-bearing URLs in normal logs.

Every successful result requires exact source readback, rendered `ru`/`en` verification, one unambiguous primary target result, independent witness equality, and current-generation provenance. Any ambiguity fails closed.
