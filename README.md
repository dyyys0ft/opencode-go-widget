# OpenCode Go Widget

A tiny native Windows tray widget (C# / .NET 9 WinForms) that shows your
**OpenCode Go** plan usage at a glance — a small always-on-top circular widget plus a
taskbar tray icon.

![screenshot](docs/screenshot.png)

- **Tray icon** = a ring gauge with the **current (used) % of the 5-hour window**
- **Click the icon** → a compact rounded widget with three circular ring gauges, each labelled:
  - the small **OPENCODE GO** wordmark runs vertically along the left edge (reading bottom-to-top)
  - **5h** — rolling 5-hour window (% used)
  - **Week** — weekly limit, resets Monday 00:00 UTC
  - **Month** — monthly limit, billing period
  - The number shown is the **current usage (%)**; the ring arc fills with that same % used
  - **Colour by usage:** green when used is under 15% · yellow 15–80% · red above 80%
- **Month resets** line under the rings shows when the monthly allowance resets, in your
  local time (for example `Month resets Jan 8, 2027 · 2:44 AM`).
- **Pin button** (top-right, tiny pushpin) → keeps the widget **always on screen** and always on top.
  Click it again to unpin; unpinned the widget hides as soon as it loses focus.
  While pinned you can drag it anywhere by its background; its position is remembered.
- **Refresh button** (top-right, tiny ↻) → spins all three rings with a sky-blue orbiting loading
  animation (values dimmed) while fresh usage is fetched, then shows the updated numbers.
- **Tooltip** shows all three: `OpenCode Go · 5h 89% left · Wk 90% left · Mo 87% left`
- Polls every 60 s, updates the icon and widget live, and works with **either**:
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
4. The icon shows your 5h remaining %; click it for the tiny circular widget with all three meters.
5. Tap the **pin** in the widget's top-right corner to keep it on screen permanently.

Right-click menu: **Show usage · Refresh now · Pin widget on screen · Settings… · Open OpenCode Console · Open widget log · Quit**.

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

`--popup` opens the widget right after startup (handy for a shortcut or a first run).

## Config & logs

- Settings: `%APPDATA%\OpenCodeGoWidget\config.json` — includes `Pinned`, `WidgetX`, `WidgetY`
  so the pinned widget reopens where you left it. The API key is stored there in plain text — as
  with any CLI config; you can also use the local login and skip the key.
- Log: `%LOCALAPPDATA%\OpenCodeGoWidget\widget.log`

## License

MIT — see [LICENSE](LICENSE).
