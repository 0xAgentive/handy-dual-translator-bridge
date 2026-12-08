# Third-Party Notices

## Redistributed runtime components

- Microsoft .NET 8.0.28 self-contained Windows runtime and WindowsDesktop runtime. Applicable Microsoft/.NET license and third-party notices must be preserved with the distribution.
- Microsoft.Playwright for .NET 1.61.0 (NuGet license expression MIT), including Playwright driver/core and bundled Node.js 24.16.0.
- Playwright core carries Apache-2.0/NOTICE material and bundled-library sidecar licenses.

The packaged runtime preserves upstream notices at:

- `.playwright/package/LICENSE`;
- `.playwright/package/NOTICE`;
- `.playwright/package/ThirdPartyNotices.txt`;
- `.playwright/package/lib/*.LICENSE`;
- `.playwright/node/LICENSE`.

NuGet transitive libraries `Microsoft.Bcl.AsyncInterfaces 6.0.0`, `System.ComponentModel.Annotations 5.0.0`, `System.Text.Json 6.0.10`, `System.Text.Encodings.Web 6.0.0` and `System.Runtime.CompilerServices.Unsafe 6.0.0` are .NET Foundation MIT components.

## Not redistributed

Microsoft Edge Stable and Google Chrome are external installed browsers. Handy 0.9.4 is external; only the source patch is distributed. The patch targets the MIT-licensed upstream project by CJ Pais. Google Translate is accessed only through its consumer page; no Google client library or browser binary is bundled.

See `LICENSES/` and `SBOM.cdx.json` for inventory. The exact upstream license files embedded under `.playwright` take precedence over this summary.
