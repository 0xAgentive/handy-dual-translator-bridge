# ADR-007: Native Isolated Edge Provider

Status: **accepted for 0.4.0 implementation**.

Google Translate Web is implemented by `GoogleTranslateWebIsolatedProvider` in the only subtree authorized to reference Microsoft.Playwright. The provider launches installed Edge Stable through channel `msedge`, headless, with a non-persistent BrowserContext and no owner profile or storage state.

Only the consumer text page is allowed. A success requires exact source readback, rendered `ru/en`, one strict primary result, independent witness equality and current-generation provenance. Manual gates, ambiguity, timeout, cancellation and integrity mismatch are terminal and block insertion.

One input strategy is selected per configuration. `browser_input` is the default. `url_query` is permitted only as a separately gated bounded strategy in the disposable context; there is no automatic fallback between them.

The optional extension remains local-provider-only. Rollback disables/kills the isolated runtime and restores exact Handy/config state; it never silently changes the provider for an active request.
