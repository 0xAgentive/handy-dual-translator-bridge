# Security

Bridge слушает только `127.0.0.1`; OpenAI-compatible endpoints требуют bearer auth с fixed-time comparison. Token создаётся локально и хранится через DPAPI. Ограничены HTTP body/headers, concurrency, queue и deadline.

Named pipe и acceptance IPC имеют current-user ACL, handshake/session и короткоживущий acceptance token. Fault injection доступна только в acceptance mode и истекает. Run records, normal logs, Insertion Probe и support bundle содержат только метаданные, размеры и SHA-256, без transcript/translation/cookies/token/clipboard.

Google web automation разрешена только в `src/native/Bridge.WebAutomation`: pinned Playwright, Edge `msedge`, private headless process, non-persistent context, consumer DOM, browser input и двойная проверка результата. Запрещены main profile, cookies/session import, debug port, URL-source route, private RPC, Cloud/Gemini, stealth, CAPTCHA solving, proxy rotation, bulk traffic и silent fallback.

Extension имеет только `nativeMessaging` и `offscreen`; нет page access, cookies/history/bookmarks/debugger/webRequest/clipboard permissions. Setup — per-user, проверяет marker/ownership и отказывается удалять reparse/junction или широкие пути. Автозапуск использует только точное значение приложения в `HKCU Run`, управляется из главного окна и удаляется только при подтверждённом владении установкой. Setup и patched Handy неподписаны; это явно принимаемое owner-local ограничение, а не скрытая гарантия доверия.
