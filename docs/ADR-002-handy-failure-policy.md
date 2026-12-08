# ADR-002: Handy Failure Policy

Status: **patch prepared; installed behavior not evaluated**.

Handy 0.9.4 normally preserves the original transcription when post-processing fails. Therefore an explicit bridge error cannot by itself guarantee zero insertion.

`patches/handy-fail-closed.patch` targets exact tag `v0.9.4`, commit `17d6c763413e3e29ec5cee76aa19ad01eccb73b2`, and adds a `post_processing_failure_policy` with `insert_original`, `block` and `copy_original`. Patch SHA-256: `06190c5484f6085a79fc9336bebe56f8b0a10f88cc7f084276c5dde4f6e82093`.

Translated dictation requires `block`. The companion/readiness UI must not claim fail-closed until the exact patched binary is built, installed in the authorized phase and passes protected failure insertion tests. Until then the release state is `PARTIAL_BLOCKED`.
