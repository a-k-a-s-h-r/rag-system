# Orbit API Guide

Orbit is the Lumora Labs public API for managing projects and tasks.

## Authentication

Send your API key in the `Authorization` header as a bearer token. Keys are created in the dashboard under Settings.

```bash
# List your projects
curl -H "Authorization: Bearer $ORBIT_KEY" https://api.lumora.example/v2/projects
```

Never put an API key in client-side code.

## Rate limits

Each key may send 100 requests per minute. When you go over the limit, the API returns status 429 and the header `Retry-After` tells you how many seconds to wait.

## Errors

Every error response has a JSON body with a `code` and a `message`.

| Code | Meaning |
|---|---|
| ERR-4010 | The API key is missing or invalid |
| ERR-4291 | Rate limit exceeded |
| ERR-4042 | The project or task was not found |
| ERR-5031 | The service is temporarily unavailable, try again |

## Pagination

List endpoints return at most 50 items. Use the `cursor` value from the response to get the next page. Do not build cursors yourself, because their format can change.

## Webhooks

Orbit can call your server when a task changes. Webhook requests are signed with the header `X-Orbit-Signature`. Always check the signature before you trust the request.
