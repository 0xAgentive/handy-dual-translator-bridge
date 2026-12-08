# ADR-003: Native Stack

Status: **selected and frozen for 0.4.0-rc.5**.

The application uses .NET 8 WinForms and is published self-contained for Windows x64. `Bridge.Host` remains a separately testable assembly, but GUI, Native Messaging stdio and Handy recovery CLI are multiplexed through one packaged `HandyLocalChromeTranslatorBridge.exe`; this avoids a duplicate self-contained host runtime.

Google web automation uses pinned `Microsoft.Playwright` 1.61.0 and its packaged driver with installed Edge Stable. No downloaded browser is redistributed.

Setup is a small per-user WinForms bootstrapper compiled with SDK Roslyn against the system .NET Framework reference set. It embeds the application payload once and is not a second self-contained .NET 8 application.
