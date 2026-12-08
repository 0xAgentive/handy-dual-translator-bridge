# Единый статус кандидата 0.5.0-rc.2

Этот файл — канонический источник текущего статуса. Идентичность версии уже повышена до RC, но `DELIVERED_OWNER_RC` ещё не утверждается. До завершения физической приёмки допустим только предварительный `candidate-package-manifest.json` с `release_authority=false`; финальный `release-manifest.json` создаёт только `Finalize-OwnerRelease.ps1` после 40/40.

## Идентичность

- продукт: `0.5.0-rc.2`;
- native/Setup file и assembly version: `0.5.0.2`;
- MV3 extension version: `0.5.0.2`, стабильный ID `onmgjhfgdnlociaogdkfmgmcmfnbjgeh`;
- Handy upstream: `v0.9.4`, commit `17d6c763413e3e29ec5cee76aa19ad01eccb73b2`, tree `741615b433d5722e19a52180a1dd11b4150f4c90`;
- fail-closed + acceptance patch SHA-256: `09382c904045de28a25540e66bad58c29ad066605549de9b48fd6a12711f6a01`;
- exact clean-wrapper patched `handy.exe`: 48 686 080 байт, SHA-256 `96679925b012697e3e9908fecc4452a5531ba6ba1b19546342ea7119d6041b6c`, file/product `0.9.4`, Authenticode `NotSigned`;
- acceptance-integrity handoff v4 SHA-256: `4aeb7e78669ecd6f1e60349fb9d0b9f0eb84080dd5ceeab6544d068439083796`;
- exact alpha.3 donor ZIP SHA-256: `774a6b5107dc0dbd4667f060e83af4a60ee2b3281b7b19e8eedd833be7d28465`;
- immutable imported baseline commit: `90912833b9be193e2a1e61964ccdf3b4de3704b6`, tree `9ed10f2926e8e62162508058593ad36126cc2752`, annotated tag `audit-0.5.0-alpha.3-import`.

Точные commit/tree/tag RC, patched `handy.exe`, Source/Portable/Setup/Extension и schema hashes появятся в `CANDIDATE_FREEZE.json` после окончательного commit/tag/package. Неизвестные до freeze хэши здесь не угадываются.

## Архитектура и безопасность

Google Translate Web работает только в native isolated runtime: pinned Microsoft.Playwright 1.61.0, установленный Edge Stable, отдельный browser process и непостоянный context. Разрешены только DOM-действия на consumer-странице, exact source readback, rendered-language verification, strict primary result и независимый witness. Профиль владельца, cookies, OAuth, history, storage state, private endpoints, Cloud/Gemini, stealth, CAPTCHA bypass и silent fallback запрещены.

HTTP слушает только `127.0.0.1`, требует bearer auth, модель — `translated-dictation-selected-ru-en`, prompt — `${output}`, failure policy — `block`. Обычные логи и evidence не содержат transcript/translation text.

## Acceptance authority

Patched Handy в acceptance-mode отправляет в current-user IPC только HMAC-связанные metadata events: trigger, audio/ASR, единственный post request, terminal result, paste attempt/completion либо notification/recovery. Insertion Probe независимо фиксирует foreground trace и HMAC target delta. Кнопки оператора выбирают кейс, но не могут создать PASS.

Физический wizard имеет власть только над P0-10, P0-17, P0-18 и P0-20..P0-35. Остальные 21 gate остаются `not_evaluated` до объединения с hash-bound web/build/install/rollback evidence. Финализатор принимает только полный locator-backed набор P0-01..P0-40.

## Текущий этап

Статические integrity-изменения реализованы. Полный repository contract: native 65/65, extension 21/21, semantic evidence self-test, source/security и secret scans — PASS. Handy patch применён к exact upstream: Rust tests 136/136, frontend lint/build и Tauri release build — PASS. Production Bridge build и предварительная reproducible/deterministic упаковка также PASS. До финального статуса остаются clean commit/tag/freeze, live Google comparison, физическая owner-приёмка и rollback/final restore на окончательных RC-байтах.

Любое изменение production-байтов после freeze требует нового `rc.N`. Handy release build не объявляется byte-reproducible между разными абсолютными source paths: первая ручная сборка имела другой hash при том же размере, поэтому authority принадлежит только clean-wrapper output `966799…1b6c`, зафиксированному freeze. Distribution gates (code signing, clean-account/multi-version matrix, публичный extension/update channel) ведутся отдельно и не могут маскировать незавершённый owner flow.
