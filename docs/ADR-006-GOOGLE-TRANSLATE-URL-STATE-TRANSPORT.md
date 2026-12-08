# ADR-006: Extension-Owned URL-State Transport

Status: **rejected product candidate; historical evidence only**.

`0.3.0-rc.1` Route A succeeded only with an active Google Translate tab and failed inactive/no-focus 0/5. It must not appear in the production extension, permissions, manifest or runtime routing.

Historical evidence is retained under `archive/rejected-routes/0.3.0-route-a` and legacy evidence files. The current native provider may evaluate bounded `text=` URL state only inside its own disposable Edge context, as a separately selected strategy with separate evidence and privacy disclosure; that does not revive extension Route A.
