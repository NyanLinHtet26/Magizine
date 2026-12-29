# Staff desk CORS and LAN access — 29 December 2026

This note records the backend changes made on 29 December 2026, and why they were needed. The matching frontend work lives in the magazine frontend repo. No database schema, stored procedure, or API contract changed.

## What changed

| File | Change |
| :--- | :--- |
| `MagizineAdmin.Api/appsettings.Development.json` | Admin API CORS origins moved from the magazine ports `3000` to the staff desk ports `3001`. |
| `MagizineAdmin.Api/Properties/launchSettings.json` | Same CORS origin change on the `https` profile. Both Admin API profiles now listen on `0.0.0.0` instead of `localhost`. |
| `MagizinePublic.Api/Properties/launchSettings.json` | Public API stays limited to magazine origin `3000`. Both Public API profiles now listen on `0.0.0.0`. |
| `MagizineAdmin.Api/FeatureManager.cs` | Development CORS origins are passed through `DevelopmentCorsOrigins.Expand`. |
| `MagizinePublic.Api/FeatureManager.cs` | Same expansion for the Public API. |
| `Magizine.Shared/Security/DevelopmentCorsOrigins.cs` | New helper. In Development only, a loopback origin is also allowed from this machine's private IPv4 addresses. |
| `Magizine.Tests/Security/DevelopmentCorsOriginsTests.cs` | Confirms production keeps the exact configured origins, development adds the loopback alias, and a real public hostname is left unchanged. |

Public API development CORS in `appsettings.Development.json` was already `https://localhost:3000` and `http://localhost:3000`. That file was left as the magazine origin.

Production `appsettings.json` CORS lists were not opened. They stay empty until real frontend origins exist.

## Why the Admin API origin moved to port 3001

Admin and Editor previously signed in through `/admin` on the same host as the public magazine. That put the staff desk on the reader site.

The agreed split is:

- Magazine: `https://localhost:3000`
- Staff desk: `https://localhost:3001`
- One Next.js codebase, two local dev servers
- `/admin/...` paths stay on the desk for this first pass

The Admin API refresh cookie is `HttpOnly`, `Secure`, and `SameSite=Strict`. A browser will send that cookie only to an allowed staff origin. If the Admin API still allowed `https://localhost:3000`, a page on the public magazine host could call the staff API. CORS was narrowed so the Admin API accepts the desk origin and rejects the magazine origin.

The Public API stays on the magazine origin because readers and the author desk use that host. The staff desk does not call the Public API for Admin or Editor sign-in.

## Why Development expands loopback origins to LAN addresses

A phone or another PC on the same Wi-Fi cannot open `https://localhost:3001`. `localhost` on that device is the device itself. The other device has to use this PC's LAN address, for example `https://192.168.99.76:3001`.

The browser then sends `Origin: https://192.168.99.76:3001`. CORS compares that exact origin with the allow list. A list that contains only `https://localhost:3001` rejects the LAN request, even though the API is the same process.

`DevelopmentCorsOrigins.Expand` runs only when `IsDevelopment()` is true. For each configured loopback origin it adds the same scheme and port on:

- `localhost`, `127.0.0.1`, and `[::1]`
- each up, non-loopback IPv4 address on this machine
- excluding link-local `169.254.*` addresses

A configured public hostname such as `https://desk.room252.com` is not rewritten. Production passes `isDevelopment: false`, so the helper returns the configured list unchanged. That keeps the production rule: exact origins only, no wildcards.

## Why the APIs listen on `0.0.0.0`

`applicationUrl` was `https://localhost:7036` and `http://localhost:5024` for Admin, and the matching Public ports. Kestrel bound only to loopback, so a LAN device could not connect even if Windows Firewall allowed the port.

Binding `0.0.0.0` makes the development listeners reachable on the LAN. It does not publish the APIs to the internet by itself. Another network still cannot reach this PC unless a tunnel or a hosted server is added later.

## What did not change

- No change to JWT claims, cookie names, cookie flags, or the refresh path `/api/admin/auth`.
- No change to `Result<T>`, PascalCase JSON, or endpoint routes.
- No change to SQL Server, `MagizineDB`, or EF entities.
- Production CORS remains empty until the real magazine and desk hosts are known.
- The temporary Cloudflare demo links used later the same day did not require a backend CORS change. In local development the browser calls the Next.js host, and Next.js proxies `/api/admin` and `/api/public` to these APIs. The API therefore sees a server-side request, not a browser Origin from `trycloudflare.com`.

## How to run the local pair

```powershell
dotnet run --project MagizineAdmin.Api --launch-profile https
dotnet run --project MagizinePublic.Api --launch-profile https
```

Admin API: `https://localhost:7036` and `http://localhost:5024`  
Public API: `https://localhost:7080` and `http://localhost:5080`

Staff sign-in belongs on the desk host, port `3001`. Reader traffic belongs on the magazine host, port `3000`.
