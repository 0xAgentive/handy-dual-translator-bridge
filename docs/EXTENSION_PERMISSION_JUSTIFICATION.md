# Extension Permission Justification

Manifest: `src/extension/manifest.json`.

## `nativeMessaging`

Connects to the exact host `com.handy_local_chrome_translator.bridge`. Frames are validated by protocol v2, provider/model/generation provenance and the current-user named-pipe handshake.

## `offscreen`

Provides a document context for the optional Chromium Translator API because it is unavailable in the MV3 service worker. Initialization/download requires an explicit user action.

No other permission is requested. In particular: no `storage`, `<all_urls>`, tabs, history, cookies, bookmarks, debugger, webRequest, clipboard, Google host permission or content script. Google Translate Web is native and cannot be reached by the extension.
