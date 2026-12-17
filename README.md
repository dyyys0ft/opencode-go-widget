# OpenCode Go Widget

A tiny native Windows tray widget (C# / .NET 9 WinForms, single ~200 KB exe) that shows your
**OpenCode Go** plan usage at a glance and lives in the **taskbar system tray**.

![screenshot](docs/screenshot.png)

- **Tray icon** = a ring gauge with the **remaining % of the 5-hour window** (green → amber → red as you approach the limit)
- **Click the icon** → a rounded dark popup with the three Go meters:
  - **5-Hour Limit** (rolling window) — % left, $ used, progress bar, reset countdown
  - **Weekly Limit** — resets Monday 00:00 UTC
  - **Monthly Limit** — billing period
- **Tooltip** shows all three: `OpenCode Go · 5h 89% left · Wk 90% left · Mo 87% left`
- Polls every 60 s, updates the icon live, and works with **either**:
  - an **OpenCode Go API key** (paste it in Settings), or
  - the **local OpenCode login** (reads `~/.local/share/opencode/opencode.db`, no key needed)

## For anyone (global use)

1. Download the exe from [Releases](../../releases) (or build from source below).
2. Run `OpenCodeGoWidget.exe`. It sits in the system tray.
3. Right-click the tray icon → **Settings…**
   - **OpenCode Go API key**: create one at <https://opencode.ai/console/api> and paste it here.
     This calls the public usage endpoint `GET https://opencode.ai/zen/go/v1/usage`
     (`Authorization: Bearer <key>`).
   - Or leave the key empty if you have OpenCode signed in on the same machine — the widget
     reads your Console OAuth credential from `opencode.db` and calls
     `GET https://opencode.ai/console/api/go/status`.
4. The icon will show your 5h remaining %; click it to see all three meters.

Right-click menu: **Show usage · Refresh now · Settings… · Open OpenCode Console · Open widget log · Quit**.

> The tray icon is promoted to the always-visible area of the Windows 11 taskbar automatically
> (via `HKCU\Control Panel\NotifyIconSettings`).

## Where it gets the data

| Source | Endpoint | Auth |
|---|---|---|
| API key | `GET https://opencode.ai/zen/go/v1/usage` | `Authorization: Bearer <api key>` |
| Local OpenCode login | `GET https://opencode.ai/console/api/go/status` | OAuth access token from `opencode.db` + `x-org-id` |

The API-key response is percent-based (`usage.rolling/weekly/monthly.{percent,resetsAt}`);
the Console response is micro-cent based (`access.meters.{fiveHour,week,month}.{usedMicroCents,limitMicroCents,resetsAt}`).
Both are mapped to the same 5h / weekly / monthly meters.

## Build from source

Requires the .NET 9 SDK on Windows.

```sh
dotnet build -c Release
bin/Release/net9.0-windows/OpenCodeGoWidget.exe
```

Single-file self-contained publish (no .NET runtime needed on the target machine):

```sh
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

`--popup` opens the details popup right after startup (handy for a shortcut or a first run).

## Config & logs

- Settings: `%APPDATA%\OpenCodeGoWidget\config.json` (the API key is stored there in plain text — as
  with any CLI config; you can also use the local login and skip the key)
- Log: `%LOCALAPPDATA%\OpenCodeGoWidget\widget.log`

## License

MIT — see [LICENSE](LICENSE).
