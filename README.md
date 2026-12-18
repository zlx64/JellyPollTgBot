# JellyPollTgBot

A Telegram bot for [JellyPoll](https://github.com/zlx64/JellyPoll), the Jellyfin plugin for group movie polls. Add it to a group chat with friends and ask it for the poll's top 3 or top 10.

```
/top3
Top 3 of Friday movie night
open · voters: 4

🥇 Arrival (2016) · 14 pts
🥈 Inception (2010) · 11 pts
🥉 Heat (1995) · 9 pts
```

The bot runs as its own small container. It reads results from the plugin's read-only integration API with a JellyPoll API key, and talks to Telegram with long polling, so neither Jellyfin nor the bot needs a public URL.

## Requirements

- Jellyfin with a JellyPoll version that has the integration API and API key.
- A Telegram bot token from [@BotFather](https://t.me/BotFather).
- A JellyPoll API key: in Jellyfin open **Dashboard → Plugins → Jelly Polls → API key** press **Generate key**, then **Copy**. You can copy it again later from the same page. There is one key; generating a new one replaces the old one. The key can only read poll titles and standings, nothing else in Jellyfin.

## Run with Docker

```sh
docker run -d --name jellypoll-tg-bot --restart unless-stopped \
  -e TELEGRAM_BOT_TOKEN=123456:ABC... \
  -e JELLYFIN_URL=http://jellyfin:8096 \
  -e JELLYPOLL_API_KEY=jp_... \
  ghcr.io/zlx64/jellypolltgbot:latest
```

Or use [docker-compose.yml](docker-compose.yml) with a `.env` file next to it:

```env
JELLY_POLL_TG_BOT=123456:ABC...
JELLY_POLL_API_KEY=jp_...
JELLYFIN_URL=http://jellyfin:8096
JELLYFIN_PUBLIC_URL=https://jelly.example.com
```

The compose file passes these to the bot as `TELEGRAM_BOT_TOKEN`, `JELLYPOLL_API_KEY` and `JELLYFIN_URL`, and refuses to start if the token or key is missing. It joins the existing Docker network Jellyfin is on (`JELLYFIN_NETWORK`, default `caddy_gateway`), so `http://jellyfin:8096` reaches the Jellyfin container by name. If Jellyfin runs in Docker too, put both on the same network and use its container name in `JELLYFIN_URL`.

## Settings

All settings are environment variables.

| Variable | Required | Meaning |
|---|---|---|
| `TELEGRAM_BOT_TOKEN` | yes | token from @BotFather |
| `JELLYFIN_URL` | yes | Jellyfin's base URL as the bot sees it, e.g. `http://jellyfin:8096` |
| `JELLYFIN_PUBLIC_URL` | no | the address people open Jellyfin at, e.g. `https://jelly.example.com`. Each movie in `/top3` and `/top10` then links to its page there. Needs a JellyPoll version newer than 1.0.3 (older ones send no item ids, so titles stay plain). |
| `JELLYPOLL_API_KEY` | yes | JellyPoll API key from the plugin's settings page |
| `ALLOWED_CHAT_IDS` | no | chats that may use the bot, separated by commas. Empty = any chat. Send `/chatid` in a chat to get its id. |
| `POLL_ID` | no | poll to report on by default. Empty = the newest open poll, or the most recently closed one when none is open. |
| `BOT_LANGUAGE` | no | `en` or `uk`. Empty = each person's Telegram language when supported, otherwise English. |

Setting `ALLOWED_CHAT_IDS` is recommended: without it, anyone who finds the bot can read your poll titles and standings.

## Commands

| Command | Reply |
|---|---|
| `/top3` | top 3 of the poll, with medals and points |
| `/top10` | top 10 |
| `/top N` | top N, up to 25 |
| `/polls` | open polls first, then closed ones, with voter counts; the default poll is marked |
| `/chatid` | this chat's id (answers in every chat) |
| `/help` | the list of commands |

Add part of a poll's name to ask about another poll: `/top3 friday`, `/top 5 kids`.

When someone talks to the bot without a known command, it answers with the list of commands. That covers a private chat, a mention of `@YourBotName`, a reply to one of its messages, an unknown `/command@YourBotName`, and the bot being added to a group. Other group chatter is ignored.

In groups, Telegram's privacy mode (on by default) always delivers commands picked from the bot's menu or typed as `/top3@YourBotName`. A bare `/top3` may not reach the bot when several bots are in the group; turn privacy mode off with BotFather's `/setprivacy` if that matters to you.

## What the bot shows

- If **Show live standings while polls are open** is off in the plugin, the bot doesn't show an open poll's standings until it closes. The plugin enforces this, not the bot.
- Titles whose media was removed from the library are left out.
- The API returns no user names or ballots, only titles, points and counts.

## Development

```sh
dotnet test JellyPollTgBot.slnx
TELEGRAM_BOT_TOKEN=... JELLYFIN_URL=http://localhost:8096 JELLYPOLL_API_KEY=jp_... dotnet run --project src/JellyPollTgBot
```

GitHub Actions builds and tests every push and pull request (`ci.yml`). Pushes to `main` publish `ghcr.io/<owner>/jellypolltgbot:edge`, and `v*` tags publish versioned images plus `latest` (`docker.yml`).

## Troubleshooting

- `JELLYFIN_URL must be an http(s) URL` and similar at startup: a required variable is missing.
- `JellyPoll refused the API key`: the key was revoked or mistyped. Generate a new one on the plugin's settings page.
- `The poll list was not found`: the JellyPoll plugin is missing or too old to have the integration API.
- `Telegram API error 401`: the bot token is wrong or was revoked.
- `Telegram API error 409`: something else is reading this bot's updates, or a webhook is set. Give this app a bot of its own.
