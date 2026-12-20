# Jellyfin Pause Timeout Plugin

A Jellyfin **12.x** plugin (`net10.0`, `targetAbi: 12.0.0.0`) that monitors active playback sessions in-process and stops sessions that remain paused longer than a configured timeout, with on-screen client messages, flexible filtering/overrides, schedules, a live dashboard view, and multi-channel notifications.

## Features

- **In-process session monitoring** via `ISessionManager` (no external script, cron job, API key, or state file required).
- **Core controls**: configurable `PauseLimitSeconds` (default `180`), `PollIntervalSeconds` (default `15`, min `5`), `OnlyTranscoding`, `DryRun` (with `DryRunLogOncePerPause` and optional `DryRunSendNotifications`), and `VerboseLogging`.
- **Media type & Live TV filtering**: individual toggles for Movies, TV Episodes, Other Videos, Live TV, Audio, and Other Media, plus a dedicated `LiveTvPauseLimitSeconds` override to quickly free tuner slots.
- **On-screen client messages**: optional pre-stop warning message (`SendMessageCommand`) with configurable lead time, and optional message shown when playback is stopped.
- **User / Client / Device filters**: per-dimension `Disabled` / `Exclude` / `Include` lists (case-insensitive).
- **Per-target timeout overrides**: rule table with precedence `Device` → `Client` → `User` → `Live TV override` → default limit.
- **Schedule & quiet hours**: optional enforcement window (`EnforceOnlyDuringWindow` or `PauseEnforcementDuringWindow`) plus separate notification quiet hours (supports overnight wrap-around such as `23:00` → `07:00`).
- **Multi-channel notifications**:
  - Customizable title & message templates (`{user}`, `{item}`, `{device}`, `{client}`, `{elapsed}`, `{elapsed_min}`, `{remaining}`, `{limit}`, `{server}`, `{media_type}`, `{play_method}`).
  - **ntfy** (priority, tags, `None` / `Bearer` / `Basic` auth, custom headers).
  - **Telegram** (HTML-escaped, optional forum `message_thread_id`).
  - **Generic Webhook / JSON** (method, content type, custom body template with automatic JSON escaping, custom headers).
  - **Discord** (embed webhook).
  - **Gotify** (`X-Gotify-Key` header, priority `0–10`).
  - **Pushover** (app token, user key, priority `-2..2`, optional device).
  - **Send Test Notification** button in the dashboard showing per-channel status.
- **Active paused sessions dashboard**: live table with auto-refresh, elapsed/limit/remaining timers, status badges, **Reset Timer**, and **Stop Now** actions.

## Admin API Endpoints

All endpoints require administrator authorization (`RequiresElevation`):

| Method | Route | Description |
| --- | --- | --- |
| `GET` | `/PauseTimeout/Sessions` | List currently tracked paused sessions |
| `POST` | `/PauseTimeout/Sessions/{sessionId}/Reset` | Reset the pause timer for a tracked session |
| `POST` | `/PauseTimeout/Sessions/{sessionId}/Stop` | Stop a session immediately |
| `POST` | `/PauseTimeout/TestNotification` | Send a test notification to all enabled channels |

## Building

Requires the **.NET 10 SDK**.

```bash
dotnet build Jellyfin.Plugin.PauseTimeout.sln -c Release
```

Output assembly:

```text
Jellyfin.Plugin.PauseTimeout/bin/Release/net10.0/Jellyfin.Plugin.PauseTimeout.dll
```

## Installing

1. Create a folder in your Jellyfin plugins directory (e.g. `/config/plugins/Pause Timeout/` or `%ProgramData%\Jellyfin\Server\plugins\Pause Timeout\`).
2. Copy `Jellyfin.Plugin.PauseTimeout.dll` into that folder.
3. Restart Jellyfin.
4. Configure under **Dashboard → Plugins → Pause Timeout**.

## GitLab CI & Publishing

The repository includes [.gitlab-ci.yml](.gitlab-ci.yml) and [scripts/package_plugin.py](scripts/package_plugin.py) to compile, package, and publish the plugin automatically:

1. **`build`** (`mcr.microsoft.com/dotnet/sdk:10.0`): Restores and compiles `Jellyfin.Plugin.PauseTimeout.sln` in `Release`. On version tags (`vX.Y.Z` or `vX.Y.Z.W`), overrides `Version`, `AssemblyVersion`, and `FileVersion` to match the tag.
2. **`package`** (`python:3.12-alpine`): Generates `meta.json`, builds `jellyfin-plugin-pausetimeout_<version>.zip`, computes its MD5 checksum, and merges the release into `manifest.json`.
3. **`publish_package`** (`curlimages/curl:latest`): Uploads the `.zip`, `meta.json`, and `latest/manifest.json` to the **GitLab Generic Package Registry** using `CI_JOB_TOKEN` (automatic on `v*` tags, manual on the default branch).
4. **`pages`** (`alpine:latest`): Publishes `manifest.json` to **GitLab Pages** (automatic on `v*` tags, manual on the default branch).
5. **`release`** (`release-cli`): Creates a GitLab Release on `v*` tags with links to the zip, `meta.json`, and `manifest.json`.

### Publishing a Release

```bash
git tag v1.1.0
git push origin v1.1.0
```

Once published on a **public** GitLab project, add either URL under **Dashboard → Plugins → Repositories**:

- **GitLab Pages**: `https://<namespace>.gitlab.io/<project>/manifest.json`
- **Generic Package Registry**: `https://gitlab.com/api/v4/projects/<project-id>/packages/generic/jellyfin-plugin-pausetimeout/latest/manifest.json`
