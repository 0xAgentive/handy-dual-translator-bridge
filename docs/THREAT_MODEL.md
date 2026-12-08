# Threat Model

## Assets

- dictated source and translated result;
- local bearer token;
- Handy settings/binary/backup and target focus;
- Native Messaging origin and pipe session;
- release artifacts/evidence integrity.

## Boundaries and controls

- Handy → HTTP: exact `127.0.0.1`, bearer auth, strict model/request/size/deadline.
- App → isolated Edge: private Playwright transport, installed `msedge`, non-persistent context, no profile/storage import or exposed debug port.
- App ↔ Native Messaging: exact extension origin, protocol v2, current-user named-pipe ACL and authenticated handshake.
- Extension → Translator API: only `nativeMessaging` and `offscreen`; no page permissions.
- Setup/Handy mutation: explicit confirmation, exact paths/hashes, product marker, reparse refusal, atomic write/rollback.

## Protected failures

Manual gates, wrong origin/language/source, ambiguous/missing/stale result, witness mismatch, cancellation, timeout, queue saturation, local pack failure, host disconnect and protected-span corruption must all end terminally with zero insertion under the patched Handy `block` policy.

## Residual risks

- Consumer-page DOM and service availability can change without notice.
- Google receives web-provider text and may apply its own telemetry/policies.
- An equally privileged process in the same Windows user session can inspect memory, modify HKCU/files or race local operations; total same-user isolation is not claimed.
- Unsigned Setup can be replaced or trigger publisher warnings; SHA-256 verification is required until signing exists.
- Offscreen/local and actual Handy insertion remain unproven until live tests.
