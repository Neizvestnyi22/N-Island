<div align="center">

<img src="docs/logo.png" width="220" alt="N-Island"/>

# N-Island

**Dynamic Island for Windows — plus a beginner-friendly Laptop Control Center**

**English** · [Русский](docs/readme/README.ru.md) · [Українська](docs/readme/README.uk.md)

[![Release](https://img.shields.io/github/v/release/Neizvestnyi22/N-Island?label=download&color=0A84FF)](https://github.com/Neizvestnyi22/N-Island/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/Neizvestnyi22/N-Island/total?color=30D158)](https://github.com/Neizvestnyi22/N-Island/releases)
![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
[![License: MIT](https://img.shields.io/badge/license-MIT-lightgrey)](LICENSE)

*made in TG [@Ne1zvestny1i](https://t.me/Ne1zvestny1i) & Claude*

</div>

---

An iPhone-style notch at the top of your screen that shows **music from any app with synced lyrics, calls, notifications, timers and an AI chat** — and a full **Laptop Control Center**: deep cleanup with strict safety checks, anti-tracking, fine-grained Windows optimization, an activity journal (which apps and sites used your camera, mic, location…), power, network, apps and one-click fixes.
Every option has a safety label, a plain-language explanation and an undo button. Works even on weak laptops (Lite mode) and uses about 70 MB of RAM when collapsed, up to about 105 MB with a live page open.

<p align="center">
  <img src="docs/screenshots/island.png" width="720" alt="Island with music and lyrics"/>
</p>

## ⬇️ Download

| File | For whom |
|---|---|
| [**NIsland-win-x64.zip**](https://github.com/Neizvestnyi22/N-Island/releases/latest) | **Recommended.** 64-bit Windows 10/11. Everything included, nothing to install. |
| [NIsland-win-x86.zip](https://github.com/Neizvestnyi22/N-Island/releases/latest) | Old 32-bit Windows 10 laptops and netbooks. |
| [NIsland-win-x64-lite-net10.exe](https://github.com/Neizvestnyi22/N-Island/releases/latest) | Small download. Needs the free [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (Windows offers to install it on first launch). |

1. Download, unzip anywhere, run `NIsland.exe` — no installer, no admin rights needed.
2. If SmartScreen says *“Windows protected your PC”* → **More info → Run anyway** (the app isn't code-signed; the source is right here).
3. Hover the notch to expand it, right-click for settings, **Ctrl+Alt+L** for the Laptop Control Center.

Checksums are in `SHA256SUMS.txt` in every release.

## ✨ Features

### The island
- **Music from any app or website** — Spotify, YouTube / YouTube Music, Yandex Music, VK, Apple Music, AIMP, browsers, Telegram… (Windows media controls).
  Cover, progress in the notch, shuffle / repeat / ±10 s / speed, a waveform seek bar, listening history, favorites, song info, BPM and summaries for a day, week, month or year.
  Works even with apps that don't report track time (Firefox, some players): N-Island counts the time itself and takes the length from a catalog (marked “≈”).
- **Synced lyrics with karaoke** — several sources are asked at once (LRCLIB, lrc.red, NetEase, Kugou) and the closest match by title, artist and length wins; **word-by-word highlighting**, title cleanup for YouTube, SoundCloud, VK and other sites, a timing offset remembered per song and per site (click the line being sung to line it up), line translation, focus mode, offline cache.
- **VPN in the island** — Cloudflare WARP, NordVPN, Mullvad, Windscribe, Tailscale, PIA, OpenVPN, WireGuard and Windows VPN connections switch on and off right in the island; any other VPN shows its status. External IP and country, a pop-up when a VPN drops.
- **System-wide equalizer** — a draggable 10-band curve over a live spectrum, 17 presets and a separate profile for every output device (headphones, speakers, Bluetooth), powered by the free Equalizer APO engine (one-click install).
- **Living island** — a small 3D character in the collapsed island (25 of them, from cat and fox to octopus, bee and little dragon) with 60+ moods, habits of its own, coat colors, plush / gloss / glass materials and a wardrobe of hats, glasses and neckwear; it has its own page with mini-games, daily quests, badges and a diary, where you can turn, feed, play with and talk to it, and it reacts to almost everything: music and beats, notifications, calls, timers, agents, battery, network, weather, Telegram commands, a poke with the mouse (double-click, tickle with the wheel, pet it with the cursor); real liquid glass with lens refraction, a cursor glint and a rim that pulses with the music.
- **31 themes with a living background** — flowing folds, silk, dunes, aurora, glass facets, your wallpaper, the sky outside or the colors of the current cover; spring animations; a shade behind text so it stays readable. Everything can be calmed down or switched off.
- **Your day** — tasks with due dates and repeats written in plain words (“tomorrow at 9 report”), habits with streaks, calendar, water, a day summary, background sounds for focus.
- **103 music visualizers** drawn by a Rust engine — 3D (cube in a cube, sound torus, warp jump, icosahedron, sound surface…), 2D (mandala, fireworks, piano roll, radar, constellation…), Nostalgia (bars and wave, fire, starfield, plasma, VU meters, Lissajous, light music, matrix, CRT, 8-bit…), Modern (orb, galaxy, aurora, ridges, synthwave, DNA, lightning, lava, kaleidoscope…) and New (neon capsules, pulse ring, particle sphere, wireframe terrain, starburst, gradient clouds, smoke, 3D equalizer, dot matrix, spiral, laser show, comets, sound fabric, glitch, beat grid, orbits, line streams), 12+ palettes and your own colours, favourites and fine-tuning; every style is benchmarked for how strongly it reacts to the music. In the player, as live bars in the island and full screen with lyrics on top. They react to the real sound (WASAPI loopback, beat and BPM detection).
- **Lyrics styles, animations and desktop lyrics** — Apple, classic, neon, minimal, bounce; 11 line entrance animations (rise, drop, slide, zoom, flip, blur, flash, wipe, typewriter…) with speed, cascade, line size, spacing, uppercase and shadow; a romanized line for Cyrillic, Greek and Korean; save as .lrc; the current line on top of all windows with a karaoke fill.
- **AI chat with an agent mode** — a separate window with search, branches, attachments, model comparison and export. With any connected provider the agent can search the web, work with files, windows, music, the browser and the screen; every step is visible, commands, sending and deleting always ask first.
- **Slipstream** (Ctrl+Alt+S) — a voice assistant for the whole PC. Simple commands run while you are still speaking, offline; the model you chose handles the rest by looking at the open window. “Show me” mode only points and explains.
- **Drawings in answers** — the model draws with shapes right in the chat, and the picture grows as the answer arrives; six styles (clean, pencil, ink, chalk, blueprint, watercolour), saved as PNG or SVG. Pictures from a description, 12 chat themes plus your own.
- **Your own offline model** — an optional built-in neural network (about 3 GB) that runs on ordinary laptops with integrated graphics: no internet, keys or payment.
- **Calls and reading aloud** — talk to the assistant in a small call window, interrupt it any time; any answer can be read out by an offline voice in English, Russian or Ukrainian.
- **Know-how** — the assistant remembers the menu path that worked in an app and takes it at once next time; only button names are stored, only on this PC.
- **Agent's computer** — an optional tiny Linux in N-Island's own emulator (Rust) for calculations, code and charts; it can't see your files or home network.
- **Offline speech recognition** — download a language once (from 41 MB) and dictate into the chat without sending audio anywhere.
- **Songs inside compilations, saved links** — N-Island finds which song of a long mix is playing, tells music, music videos and videos apart, and keeps saved items with their links.
- **Separate windows** — weather, notes and tasks, PC monitor, security, player with layouts, vinyl, clock and a song map.
- **47 integrations + your own** — Telegram bot as a full PC remote with the island's AI inside (music, sound, screen, windows, keyboard and mouse, files, camera, power, network, agents — dangerous parts are off by default and can only be enabled on the PC) with smart commands in plain words (`/do`), a self-updating live panel and live screen, scheduled commands and scenes; 170+ commands, macros and rules (`/macro`, `/every`, `/when`), **94 kinds of live cards in the chat** with tables and buttons inside the message (or widgets when Telegram allows them — `/style` switches), and the same PC remote from Discord, Slack and Matrix, ntfy, Pushover, Pushbullet, Gotify, Discord, Slack, Matrix, webhooks, Home Assistant, Philips Hue, Todoist, Notion, Trello, Linear, Jira, GitHub, GitLab, Toggl Track, WakaTime, email over IMAP, calendars, RSS, Hacker News, Mastodon, Bluesky, Twitch, Steam, free games, game deals, stocks, rates and crypto, Nova Poshta, earthquakes, geomagnetic storms, NASA picture of the day, GitHub releases, “On this day”, website monitoring — plus **custom integrations** without code (any JSON API, a number with thresholds, page changes, uptime).
- **AI agents and MCP** — see and launch Claude Code, Codex, Gemini CLI and other agents, get “waiting for confirmation / finished” in the island and in Telegram, and connect agents to the built-in **MCP server** (~30 tools: island pop-ups and progress, Telegram messages, music, notes, reminders, screenshots, island settings; three access levels, local and token-protected), strict checks of every agent call.
- **Windows security** — an audit of security settings (firewall, UAC, SmartScreen, updates, startup) and a warning when a program adds itself to startup. Files are checked by Windows Defender; N-Island has no antivirus of its own.
- **Wi-Fi and network tools** — live signal graph, nearby networks, devices on your network, a full network check with advice, free channels, speed test; mobile hotspot, stability test (jitter, loss), fastest DNS, traceroute, quick repair, Wake-on-LAN, signal map by room, nearby network security (evil twins, WPS), latency to world regions, strong password generator. Guest Wi‑Fi as a QR code, a journal of connection drops, known devices with an alert about new ones, 6 GHz and channel airtime. Works over Ethernet too.
- **OSINT and checks** — phishing link check, WHOIS/RDAP, DNS, certificates, subdomains, Wayback, site technologies and robots.txt, IP info, open ports of your own devices, MAC vendor, password leak check via HIBP k-anonymity, photo metadata/GPS with a clean copy, file check (real type, double extension, Authenticode signature, where it was downloaded from, VirusTotal), email header analysis (SPF/DKIM/DMARC, route, spoofed reply-to), email address check, invisible characters and look-alike letters in text, a look inside files (hidden macros and programs), lookalike domains, QR codes drawn locally.
- **Deep Windows integration** — Explorer context menu (check a file, strip photo metadata), `nisland://` links for scripts and Stream Deck, Windows “Do not disturb” and accent color follow-up.
- **No duplicates** — turn off what the island already shows: Windows notification banners (they stay in the notification center), the AutoPlay window, the volume OSD. Everything comes back when N-Island closes.
- **Calls** from apps *and* websites (Telegram, WhatsApp, Discord, Teams, Zoom, Meet in the browser…) with a timer and a “back to call” button.
- **Notifications** from all apps: a queue, full text, “remind me in 10 minutes”, “quiet for an hour”, quiet hours, a sound for each app (29 built-in sound themes or your own file), reading aloud, 2FA codes with a copy button, important keywords that break through Do Not Disturb, block list, privacy mode.
- **AI chat** right in the island: two free providers without a key, Claude, OpenAI, Gemini, Groq, DeepSeek, Mistral, Cerebras, Perplexity, GitHub Models, OpenRouter, Ollama, LM Studio and your own OpenAI-compatible providers; a searchable model list from the server, a backup provider, the same conversation in Telegram. Keys are encrypted with Windows DPAPI.
- Timer, stopwatch, Pomodoro, to-dos, calendar with reminders, weather with your own units, world clocks, translator, clipboard history, notes, file shelf, launcher, prayer times, water tracker, sound mixer per app, 30+ API tools (speed test, IP, DNS, QR, currency, units…).
- **24 styles** (a real glass lens, liquid glass, frosted, iPhone, neon, **AMOLED** pure black…), 7 modes (Do Not Disturb, Focus, Game, Presentation…), deep customization and transparency.
- **Proper sounds** — chimes, marimba, bell, alarm; synthesized on the fly, per event, with volume.

### Quick search (Ctrl+Alt+Space)
A Spotlight/Raycast-style window: programs and Store apps (by first letters or even in the wrong keyboard layout), Windows settings, calculator, currency and unit conversion, translation, island commands (“timer 25”, “note …”, “task …”), recent files, clipboard, web search — and an **AI answer right in the window** (Tab).

### Laptop Control Center (Ctrl+Alt+L)
<p align="center">
  <img src="docs/screenshots/center-overview.png" width="49%" alt="Overview"/>
  <img src="docs/screenshots/center-optimize.png" width="49%" alt="Optimization"/>
</p>

| Section | What it does |
|---|---|
| **Overview** | Laptop health score 0–100 with tips, live CPU/RAM/disk/battery, one-click optimize, restore point, scenarios (Work, Movie, Games, Battery saver, Presentation). |
| **Deep cleanup** | Temp files, browser caches (cache only — never passwords, history or cookies), Discord/Telegram/Spotify/Teams/VS Code/Steam caches, crash dumps, update leftovers, activity traces. A “Don't touch” list explains myths (Prefetch, WinSxS, Installer…). |
| **Optimization** | 20 real Windows settings (light UI, Game Bar recording, mouse acceleration, network throttling, GPU scheduling, background apps, widgets, Edge/Chrome in background, SysMain, search indexing, hibernation, Fast Startup, Delivery Optimization, AutoPlay…), ready profiles (Weak laptop, Games, Battery) and **per-app tuning**: GPU preference, permanent CPU priority, compatibility flags. |
| **Anti-tracking** | 25 items: telemetry, advertising ID, activity history, Copilot, Recall, Bing in Start, DiagTrack, data-collection tasks, Edge data… plus a tracker-blocking hosts list. |
| **Activity journal** | Who used the camera, microphone and location — when and for how long; what websites are allowed in your browsers; which programs ran and when; who sent notifications; what was installed; which USB drives were connected. |
| **Windows security** | Security settings audit, startup watch, files left in the old quarantine. |
| **PC health** | Score 0–100, crashes and blue screens, devices with errors, winget updates, CPU throttling, Turbo mode, disk usage, large files, duplicates, memory test, TRIM. |
| **Speed, Power, Files, Internet, Programs, Fix** | Power mode, battery health and 80 % charge alert, sleep timer, duplicate/large/old files, DNS switcher (Cloudflare, AdGuard…), “who is online now”, startup advisor, uninstaller, 14 official fixes (SFC, DISM, chkdsk, audio, network, printer, time, Store, icons…). |

Next to every option there is a **✨ button** — the AI explains in plain words what it does, who should enable it, the risks and how to undo it.

### Safety first
- Only **documented Windows settings and policies** — no patched system files, no “magic registry packs”.
- Before every change the original value is saved (`%APPDATA%\NIsland\backup`) — **flip the switch back and it's restored**.
- Admin rights are requested **only for a specific action** through the standard Windows prompt; the exact script is kept in `%APPDATA%\NIsland\admin` so you can read it.
- Cleanup deletes only inside a whitelist of cache folders, never follows links/junctions, skips system, locked and fresh files, and cleans an app's cache only when the app is closed. Your files always go to the Recycle Bin.
- System files are repaired only by Windows' own tools (SFC, DISM).

### For weak PCs
**Lite mode** switches off glass blur, the equalizer and shadows and is enabled automatically on laptops with ≤4 GB RAM, 2 threads or no GPU acceleration. Pages are created only when opened; memory when collapsed is about 65–75 MB.

### Languages
Русский, English, Українська — built in, works offline (Settings → Language).

## 📸 Screenshots
<p align="center">
  <img src="docs/screenshots/center-privacy.png" width="49%" alt="Anti-tracking"/>
  <img src="docs/screenshots/center-clean.png" width="49%" alt="Deep cleanup"/>
</p>
<p align="center">
  <img src="docs/screenshots/settings-styles.png" width="49%" alt="Modes and styles"/>
  <img src="docs/screenshots/settings-sounds.png" width="49%" alt="Sounds"/>
</p>

## ⌨️ Hotkeys

| Keys | Action |
|---|---|
| Ctrl+Alt+N | open the island |
| Ctrl+Alt+Space | quick search |
| Ctrl+Alt+L | Laptop Control Center |
| Ctrl+Alt+A | AI chat |
| Ctrl+Alt+H / D | hide the island / Do Not Disturb |
| Ctrl+Alt+C / V / T | color picker / clipboard / translator |

## 🖥 Requirements
Windows 10 version 2004 (build 19041) or newer, or Windows 11. x64 or x86. 4 GB RAM is enough.

## ❓ FAQ
**Is it safe? Will it break Windows?** Everything is reversible and labelled *Safe / Caution / Not recommended*. Items marked “Not recommended” are explanations only — they can't be applied. Create a restore point on the Overview page before big changes if you like.

**Antivirus complains.** Some antiviruses flag unsigned apps that change system settings. The full source code is here — build it yourself if you prefer (see below).

**Where is my data?** `%APPDATA%\NIsland` — settings, notes, backups. Nothing is sent anywhere. Network is used only for features you use: lyrics (only the title and artist go to LRCLIB, lrc.red, NetEase, Kugou — each can be switched off), song info (Deezer), weather (Open-Meteo), translation, the AI provider you choose, API tools and a manual update check on GitHub.

**How to uninstall?** Turn off “Start with Windows” in Settings, exit from the tray menu, delete the folder and `%APPDATA%\NIsland`.

## 🛠 Build from source
```powershell
git clone https://github.com/Neizvestnyi22/N-Island.git
cd N-Island
dotnet build -c Release          # .NET 10 SDK; with Rust (rustup.rs) the fast core is built too
.\build.ps1                      # release zips and exe into dist\
```
UI strings are written in Russian; translations live in `Assets/i18n/*.json` and are generated by `tools/I18nGen`
(`dotnet run --project tools/I18nGen -- . en uk`). Fixes to translations are welcome — just edit the JSON.

Project layout: `IslandWindow` (the notch), `Pages/` (notch pages), `SettingsWindow*.cs` (settings and Control Center), `Services/` (media, lyrics, calls, cleanup, privacy, optimization, activity, AI…), `Core/` (settings, sounds, i18n, presets), `native/` (the fast core in Rust: glass, visualizer, 3D character, audio spectrum, screen recording, folder sizes, file scanning; no third-party crates).
All packages — x64, x86 and lite — include the core. Without Rust the same work is done by the C# code, only slower and with a flat character instead of the 3D one; `build.ps1` requires Rust.

## 📜 License
[MIT](LICENSE) © 2026 [@Ne1zvestny1i](https://t.me/Ne1zvestny1i). Built together with Claude (Anthropic). Version history — [CHANGELOG.md](CHANGELOG.md).
