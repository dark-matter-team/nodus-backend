# 0001. Clients poll for the generation status

- **Status:** accepted, 2 Dec 2026 (KNU-89)
- **Endpoints:** `GET /api/v1/generations/{id}`, `GET /api/v1/generations?active=true`

## Context

A roadmap generation is one call to the AI service. It usually takes 30–90 s and can take a few minutes. The backend queues it in the `Generations` table, and a background worker runs it. The client has to learn when the tree is ready or why the generation failed.

What the client needs:
- **The result after the app was closed or restarted.** Closing the app does not cancel a generation, so the client must be able to read its status at any time later, by its id or as "my active one".
- **Only the final result.** The backend makes one request to the AI service, so there are no intermediate stages to report.
- **Clients:** the KMP app (Android, iOS, desktop) and the web, both already use plain HTTP with JSON.

## Options

| Option | For | Against |
|---|---|---|
| **Short polling** (`GET` every 3–5 s) | Plain HTTP that the clients already have. Stateless: survives a deploy or a restart of the backend, and the same `GET` serves the "app was closed" case. | Up to 3–5 s delay after the generation finishes; about 10–30 small requests per generation. |
| Long polling | Fewer requests, less delay. | The server holds a request open and must wake it when the status changes, which with more than one instance needs a shared signal (DB notifications or a message bus). The client still needs a plain `GET` for the "app was closed" case. |
| Server-Sent Events | Push without polling; Ktor and browsers support it. | A long-lived connection that ends on each deploy (a new Container Apps revision) and when a phone puts the app in the background, so the client still needs reconnect logic and the plain `GET`. With one final event there is little to stream. |
| WebSockets / SignalR | Two-way, good for live updates. | Two-way is not needed here. No official SignalR client for Kotlin Multiplatform, so the shared KMP code would need a third-party or a per-platform client. Same reconnect problems as SSE. |
| Push notifications (FCM / APNs) | The only option that reaches a closed app. | A separate feature with its own setup per platform; not needed for the demo. |

## Decision

Short polling. The client polls `GET /api/v1/generations/{id}` every 3–5 s until the status is final (`Completed`, `Failed`, `Cancelled`). After a restart it reads `GET /api/v1/generations?active=true` and the last known id.

These `GET`s are not rate-limited: each is one indexed read (by the id, or by the user for `active=true`), and there is at most one active generation per user (a unique index), so the load is small. Only creating a generation is rate-limited, because it costs AI quota.

## Revisit when

- the AI service reports progress stages that are worth showing live → Server-Sent Events on top of the same `GET`;
- the polling load becomes noticeable (many users generating at once) → SSE or long polling;
- the user should learn about a finished generation while the app is closed → push notifications.

In each case the polling `GET` stays as the fallback.
