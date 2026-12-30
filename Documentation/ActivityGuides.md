# Guides in the Discord activity

A guide is a web app of its own that the Club Dashboard Activity shows as a tab. It lives in its own container,
which only the bot can reach. The bot knows nothing of its content: it adds the tab, checks who may read the
guide and forwards the requests. That way a guide can stay private although this repository is public.

## Configuration

```jsonc
"DiscordActivity": {
  "Guides": [
    {
      "Key": "example",                        // in addresses: a-z, 0-9, single hyphens; unique
      "Name": "Example guide",                 // the tab's title
      "BaseUrl": "http://example-guide:8080",  // how the bot reaches the container
      "RoleIds": [ 123456789012345678 ]        // who may read it; empty: administrators only
    }
  ]
}
```

The order is the order of the tabs. Discord administrators may read every guide. Nobody else learns that a guide
exists: there is no tab, and its addresses answer 404 as if it were not configured. A mistake in the list stops
the start-up with a message. Changes need a restart of the bot.

**Do not publish the container's port.** The guide trusts the header that says who is reading, so only the bot
may reach it.

## How a request travels

1. `GET /api/v1/activity/me` lists the guides the viewer may read.
2. Opening the tab calls `POST /api/v1/activity/guides/{key}/session`. The bot checks the access and the guide's
   `/health` and answers with the address of the page, `/guides/{key}/s/{ticket}/`.
3. An iframe shows that address. Everything below it is forwarded to the guide.

The ticket is there because pages, scripts and pictures in an iframe cannot send the activity's bearer token. It
is encrypted (Data Protection), names one member and one guide and is valid for 12 hours. It gives no access by
itself: the roles are checked at **every** request, so a member who loses the role is out at once. Traces show `-`
instead of the ticket. Log scopes of a failing request can still contain it, so treat the logs as private.

## What a guide has to do

- Answer `GET /health` with a success when it is ready.
- Use **relative** addresses only (`api/list`, not `/api/list`): it is served below a path it does not know. Its
  start page is `/`.
- Bring along everything it loads. Discord blocks other hosts, unless they have a URL mapping in the Developer
  Portal (`/.proxy/<prefix>/…`).
- Read the reader's Discord user id from the `X-Guide-User-Id` header. The bot sets it and removes any
  `X-Guide-*` header the browser sent, as well as the member's token and cookies.
- Not rely on cookies: the bot removes them from its answers.

`Cache-Control` is passed on, but always as `private`: Discord's proxy runs on a CDN, which must not keep
pictures for everyone. An answer without the header is not stored at all.

The page may send two messages to the dashboard, with
`parent.postMessage({ type: … }, location.origin)`:

| Message | Effect |
| --- | --- |
| `{ type: 'guide:open-link', url }` | Opens an `https` link outside the activity. Discord blocks plain links. |
| `{ type: 'guide:expired' }` | Opens the guide again with a new ticket, at the same `#…` address. Send it when a request is answered with 401. |

## Code

`GeoClubBot.API/Guides/` (`GuideAccess`, `GuideTickets`, `GuideEndpoints`, `GuideTransformer`), forwarding by
YARP's `IHttpForwarder`; `GuideView.vue` in the activity. `ActivityGuidesE2ETests` runs all of it against a small
guide.
