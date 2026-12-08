# Fail-closed и acceptance patch для Handy 0.9.4

Патч: `patches/handy-fail-closed.patch`.

- upstream tag: `v0.9.4`;
- commit: `17d6c763413e3e29ec5cee76aa19ad01eccb73b2`;
- tree: `741615b433d5722e19a52180a1dd11b4150f4c90`;
- SHA-256 патча: `09382c904045de28a25540e66bad58c29ad066605549de9b48fd6a12711f6a01`;
- exact clean-wrapper release `handy.exe`: 48 686 080 байт, SHA-256 `96679925b012697e3e9908fecc4452a5531ba6ba1b19546342ea7119d6041b6c`;
- file/product version: `0.9.4`; Authenticode: `NotSigned`.

Fail-closed часть добавляет `post_processing_failure_policy = insert_original | block | copy_original`. Companion разрешает только `block`: при ошибке постобработки вставки нет, исходный текст не попадает в history/log, UI показывает ошибку и явное recovery-действие. Пустой, whitespace-only, zero-width или некорректный structured result блокируется до единственного paste.

Acceptance-модуль полностью инертен без четырёх специально переданных environment-параметров. В активном режиме он подключается только к current-user named pipe, выполняет role-HMAC handshake и публикует content-free события реального lifecycle: trigger, audio, ASR, post request/terminal, paste attempt/completion либо notification/recovery. Transcript, translation, token и HMAC key не пишутся на диск или в обычные логи; ключи очищаются.

На exact checkout: четыре focused acceptance tests PASS; полный `cargo test --locked --all-targets` — 136/136 PASS; Bun frozen install, ESLint, frontend production build и `tauri build --no-bundle` — PASS. Патч regenerated с включённым новым `acceptance.rs`, `git apply --check`, clean apply и `git diff --check` прошли.

Этот binary hash должен быть перенесён в `CANDIDATE_FREEZE.json`. Первая ручная сборка из другого абсолютного checkout дала иной hash при одинаковом размере, поэтому межпутевая byte-reproducibility не утверждается. Замена установленного binary разрешена после защищённого backup; rollback и final restore фиксируются отдельным hash-bound отчётом.
