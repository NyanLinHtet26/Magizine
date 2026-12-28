# Rule.md — L'ÉDITION (`MagizineBackend`) Architecture, Security & Code Style Rules

> **Authoritative Engineering Rulebook** for `MagizineBackend` (`.NET 10` / `C# 13` / `EF Core 10.0.15` / `Dapper 2.1` / `SQL Server`).
> Every backend feature, bug fix, migration, refactor, and test MUST strictly obey these rules.

---

## 1. Solution Topology & Project Boundaries (2-API Architecture)

`MagizineBackend.slnx` is a **5-project solution** using a **2-API + Role-Separated Architecture**. Do **not** re-introduce a 3rd standalone `MagizineAuthor.Api` — Author Desk belongs inside `MagizinePublic.Api`.

| Project | Role | Dev Ports (HTTP / HTTPS) | Scalar UI (Dev) | Allowed Dependencies |
| :--- | :--- | :--- | :--- | :--- |
| **`MagizinePublic.Api`** | Public reading + **Unified Reader & AuthorDesk** gateway | `5080` / `7080` (Docker: `8084` / `8085`) | `http://localhost:5080/scalar/v1` | `Magizine.DataBase`, `Magizine.Shared` |
| **`MagizineAdmin.Api`** | Editorial back-office (**`Admin` & `Editor`** staff roles) | `5024` / `7036` (Docker: `8080` / `8081`) | `http://localhost:5024/scalar/v1` | `Magizine.DataBase`, `Magizine.Shared` |
| **`Magizine.DataBase`** | EF Core 10 write layer (`EFContext/` + `MagizineDbContext.cs` + `Paging/`) | — | — | `Magizine.Shared` |
| **`Magizine.Shared`** | Transport-agnostic domain core (`Result<T>`, `ErrorEnvelope`, `ErrorMapper`, `JsonResource`, `DapperService`, JWT/BCrypt/CORS, `IFileStorageService`, `IStoryHtmlSanitizer`, DTOs, Enums) | — | — | Framework (`AspNetCore.App`) + NuGet only |
| **`Magizine.Tests`** | xUnit + Moq + FluentAssertions unit & integration suite | — | — | All 4 projects (`MagizinePublic.Api` via `<Aliases>PublicApi</Aliases>`) |

### Strict Placement Rules
- **Shared Contracts & Cross-Cutting Helpers:** `Magizine.Shared/{Enums,Exceptions,JsonResources,Models/<Feature>,Security,Services}/`.
- **Database Entities & Query Filters:** Scaffolded entities ONLY in `Magizine.DataBase/EFContext/`; hand-written `HasQueryFilter` & concurrency tokens ONLY in `Magizine.DataBase/MagizineDbContext.cs`; DB DI registration ONLY in `Magizine.DataBase/DependencyInjection.cs`.
- **SQL Migrations & Stored Procedures:** `Database_Scripts/NN_Migration_<Topic>_SqlServer.sql` + synchronized in `Database_Scripts/Full_Database_Script_SqlServer.sql`.
- **API Features (Vertical Slices):** `<Api>/Features/<Feature>/<Feature>Controller.cs` + `<Feature>Service.cs` (plus feature-local request/response models only if strictly private to that single API).
- **Never** reference `MagizineAdmin.Api` from `MagizinePublic.Api` or vice versa.
- **Git Boundary:** `MagizineBackend/` is its own independent Git repository — always run `git` inside `MagizineBackend/`, never from the parent workspace root.

---

## 2. Core Architectural Rules

### 2.1 Vertical-Slice Features & Composition Root (`FeatureManager.cs`)
- Organize every endpoint group as a self-contained vertical slice under `Features/<Feature>/`:
  - `public sealed class <Feature>Controller : ControllerBase` with `[ApiController]` and `[Route("api/{portal}/{feature}")]`.
  - `public sealed class <Feature>Service` containing business validation, EF Core writes, Dapper reads, and DTO mapping.
- Keep `Program.cs` minimal and declarative. Register **all** DI services in `FeatureManager.cs` via the fluent chain:
  1. `AddDatabaseServices()`
  2. `AddCorsServices()`
  3. `AddJwtServices()`
  4. `AddRateLimiterServices()`
  5. `AddSecurityServices()`
  6. `AddFeatureServices()`
- Both API `Program.cs` files MUST end with `public partial class Program { }` so `WebApplicationFactory<T>` integration tests work.

### 2.2 Mandatory HTTP Middleware Pipeline Order (`Program.cs`)
Maintain this exact middleware order in **both** `MagizineAdmin.Api/Program.cs` and `MagizinePublic.Api/Program.cs`:
1. `app.UseForwardedHeaders();` *(restores `Request.IsHttps` and client IP behind reverse proxies before cookies, CORS, and rate limiting)*
2. Development-only OpenAPI & Scalar (`app.MapOpenApi(); app.MapScalarApiReference(...);`)
3. `app.UseExceptionHandler(_ => { });` *(routes unhandled exceptions to `GlobalExceptionHandler`)*
4. `app.UseCors();` *(runs BEFORE HttpsRedirection, RateLimiter, and Auth so preflights and 401/403/429 responses carry CORS headers)*
5. `app.UseHttpsRedirection();`
6. `app.UseMagizineStaticFiles();` *(serves `/uploads/*` with `nosniff` and image-only MIME allowlist)*
7. `app.UseRateLimiter();`
8. `app.UseAuthentication();`
9. `app.UseAuthorization();`
10. `app.MapControllers();`

### 2.3 CQRS Read/Write Split
- **Writes / Commands → EF Core (`MagizineDbContext`):**
  - Generate primary keys app-side using `Ulid.NewUlid().ToString()`.
  - Persist via `await _db.SaveChangesAsync(ct)`.
  - Use explicit transactions for multi-table atomic mutations (e.g., publishing a manuscript + linking photos), guarded for InMemory tests:
    ```csharp
    var useTransaction = _db.Database.IsRelational()
        && !string.Equals(_db.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.Ordinal);
    ```
- **Reads / Queries → Dapper (`DapperService`) Stored Procedures (`fn_get_*`):**
  - Paged SPs MUST return `TotalCount` as **column 1**, pass the entity PK name as `splitOn` (e.g., `"ArticleId"`), filter `IsDeleted = 0` on **every** soft-deletable table and `JOIN`ed table, and match `COUNT(1)` filters identically to the `SELECT` query.
  - Always normalize paging via `PageRequest.Create(req.Page, req.PageSize)` (`DefaultPage = 1`, `DefaultPageSize = 10`, `MaxPageSize = 100`, `MaxPage = 10_000` to prevent SQL `OFFSET` integer overflow).
  - Return paged data via `PagedResult<T>.Create(items, totalCount, pageReq)` (or `QueryablePagingExtensions.ToPagedResultAsync` for EF queries).
  - For lightweight EF Core reads (Auth, Bookmarks, Pitches), always use `.AsNoTracking()` and `.AsSplitQuery()` whenever multiple collection `Include`s are present.

### 2.4 HTTP Verb Conventions
- **`MagizinePublic.Api`:**
  - Public read-only feeds (`article/list`, `article/{slug}`, `article-category/*`, `bookmark/check/{id}`, `bookmark/my-bookmarks`, `requestarticle/mine`, `auth/Me`) → **`GET`** (enables browser/CDN/Next.js caching).
  - State mutations (`auth/*`, `bookmark/{toggle,add,remove}`, `requestarticle/submit`) and Author Desk (`/api/public/author/article/{List,Detail,Create,Update,SubmitForReview,Delete}`) → **`POST`**.
- **`MagizineAdmin.Api`:**
  - RPC-style **`POST`** with JSON (or `multipart/form-data` for photo uploads) for all staff operations (`List`, `Detail`, `Create`, `Update`, `Delete`, `ChangeStatus`, `Review`, `LinkReader`, `Pitches`, `OpenWriting`, `PurgeExpiredPhotos`). `auth/Me` accepts both `GET` and `POST`.

### 2.5 Inbound Request Context vs Outbound HTTP (`note.md`)
- Prefer passing `userId` / `authorId` explicitly from the Controller to the Service (see `AuthorArticleController` passing `_currentAuthor.AuthorId`) instead of adding new `IHttpContextAccessor` dependencies.
- Never capture `HttpContext` in constructors or pass it into background/parallel tasks (`HttpContext` is not thread-safe).
- When the backend calls external HTTP APIs (Email, Payment, Cloud Storage, webhooks), register typed clients via `IHttpClientFactory` (`AddHttpClient<TService>()`). Never instantiate `new HttpClient()` per request.

---

## 3. Database-First Schema & Rescaffolding Rules

### 3.1 Universal 26-Char ULID Identities
- Every Primary Key and Foreign Key MUST be a **26-character Crockford Base32 ULID string**:
  - SQL Server: `VARCHAR(26)` (non-Unicode)
  - C#: `string` generated via `Ulid.NewUlid().ToString()`
- **NEVER** introduce `long`, `BIGINT`, `int IDENTITY`, or `GUID` entity IDs.

### 3.2 SQL Migration & Rescaffolding Discipline
1. Author every schema or SP change as a numbered, idempotent migration script: `Database_Scripts/NN_Migration_<Topic>_SqlServer.sql`.
2. Start every SQL Server migration with:
   ```sql
   USE MagizineDB;
   SET QUOTED_IDENTIFIER ON;
   SET ANSI_NULLS ON;
   ```
   *(Required for `sqlcmd`/ADO.NET creation of filtered unique indexes.)*
3. Mirror every schema/SP/seed change into `Database_Scripts/Full_Database_Script_SqlServer.sql`, keeping `DROP TABLE` order reverse-dependency-safe (`Tbl_Reader` drops AFTER `Tbl_ReaderBookmark`, `Tbl_RequestArticle`, `Tbl_Author`).
4. Every unique index on a soft-deletable table MUST include `WHERE ... AND IsDeleted = 0` (e.g., `UX_Tbl_Author_ReaderId` uses `WHERE ReaderId IS NOT NULL AND IsDeleted = 0`).
5. After applying migrations to SQL Server, regenerate entities strictly via:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Doc\Rescaffold.ps1
   ```
6. **NEVER** hand-edit files inside `Magizine.DataBase/EFContext/` and **NEVER** add temporary partial entity classes outside `EFContext/` that duplicate columns once scaffolded (causes CS0102 on next rescaffold).
7. Keep all global soft-delete query filters and concurrency tokens exclusively in `Magizine.DataBase/MagizineDbContext.cs`:
   - 11 soft-delete tables (`IsDeleted` filter)
   - `TblReaderBookmark` matching filter (`!e.Article.IsDeleted && !e.Reader.IsDeleted`) to prevent EF Core warning `10622` and stale counts
   - `TblAboutAndAppDatum` (no soft-delete columns)
   - `RefreshTokenHash` marked `.IsConcurrencyToken()` on `TblAdmin`, `TblReader`, and `TblAuthor`.

---

## 4. Wire Contracts, Serialization & Error Handling

### 4.1 Serialization Parity (Non-Negotiable)
Configure **BOTH** MVC JSON and Minimal/HTTP JSON in every API's `Program.cs` so `Result<T>` (200) and `ErrorEnvelope` (400/401/403/413/429/500) share one exact wire format:
```csharp
options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
options.JsonSerializerOptions.PropertyNamingPolicy = null; // PascalCase on the wire
```
- Also configure `ConfigureApiBehaviorOptions` (`InvalidModelStateResponseFactory`) to return HTTP `400` with a PascalCase `ErrorEnvelope` (`RespCode = JsonResource.Validation`, `Errors = fieldDictionary`) instead of ASP.NET Core's default `ValidationProblemDetails`.

### 4.2 `Result<T>` Monad & Two-Argument Error Rule
Services return `Result<T>` and Controllers return `Ok(result)`. **Never** return raw `Tbl*` EF entities.

```csharp
// ❌ FORBIDDEN — 1-arg overload writes text into RespCode and leaves RespDesp = null!
return Result<ArticleResModel>.Error("Article not found.");

// ❌ FORBIDDEN — hardcoded magic error code string
return Result<ArticleResModel>.Error("ME#400", "Invalid status.");

// ✅ REQUIRED — always pass JsonResource.* + human-readable message
return Result<ArticleResModel>.Error(JsonResource.NotExist, "Article not found.");

// ✅ REQUIRED — wrap unexpected exceptions without leaking ex.Message
catch (Exception ex)
{
    return Result<ArticleResModel>.Error(
        ex,
        JsonResource.Fail,
        e => _logger.LogError(e, "Error retrieving article '{ArticleId}'", req.ArticleId));
}
```

### 4.3 Standard `JsonResource` Catalogue
Always reference `Magizine.Shared.JsonResources.JsonResource` constants — never scatter string literals:

| Constant | Code | Usage |
| :--- | :--- | :--- |
| `JsonResource.Success` | `"MS#000"` | Successful operation |
| `JsonResource.NotExist` | `"ME#000"` | Entity not found / inaccessible (HTTP 200 domain result) |
| `JsonResource.Validation` | `"ME#400"` | Input/business validation failure (HTTP 400 ModelState or HTTP 200 domain result) |
| `JsonResource.Unauthorized` | `"ME#401"` | Missing/invalid/revoked credentials (HTTP 401 + `WWW-Authenticate: Bearer`) |
| `JsonResource.Forbidden` | `"ME#403"` | Valid auth, insufficient role/policy/lock (HTTP 403 or HTTP 200 lock result) |
| `JsonResource.Conflict` | `"ME#409"` | Concurrency mismatch (`ExpectedUpdatedAt`) or unique link conflict |
| `JsonResource.TooManyRequests` | `"ME#429"` | Rate limit exceeded (HTTP 429 + `Retry-After`) |
| `JsonResource.Fail` | `"ME#999"` | Unexpected system error (generic message only; full exception logged) |

### 4.4 Exception Handling (`ErrorMapper` & `GlobalExceptionHandler`)
- Centralize all exception-to-HTTP mapping in `Magizine.Shared/Exceptions/ErrorMapper.cs` (`ValidationException` → 400, `AuthorizationException` → 403, `UnauthorizedAccessException` → 401, `BadHttpRequestException` 413 → 413 / 4xx → 4xx, unknown → 500).
- `GlobalExceptionHandler` MUST check `if (httpContext.Response.HasStarted) return false;` before writing and MUST set `WWW-Authenticate: Bearer` when returning `401`.
- **Never** throw `UnauthorizedAccessException` inside a `try { ... } catch (Exception)` block that converts it into `ME#999`; either return `Result<T>.Error(JsonResource.Unauthorized, ...)` or let it bubble cleanly.

---

## 5. Authentication, RBAC & Security Rules

### 5.1 Isolated Portal Auth & RBAC Matrix

| Portal | Identities & Roles | Policies (`MagizineClaims`) | Refresh Cookie | `OnTokenValidated` DB Check |
| :--- | :--- | :--- | :--- | :--- |
| **`MagizineAdmin.Api`** | `Tbl_Admin` (`EnumAdminRole`: **`Admin`**, **`Editor`** only — no `SuperAdmin`) | `StaffPolicy` (`Admin`, `Editor`), `AdminOnlyPolicy` (`Admin` only) | `admin_refresh_token` (`HttpOnly`, `SameSite=Strict`, `Path=/api/admin/auth`) | `typ == "access"`, `IsActive`, `RefreshTokenHash != null`, `ActiveSessionId == jti`, **`admin.Role == jwtRole`** |
| **`MagizinePublic.Api`** | `Tbl_Reader` + derived **`EnumPublicRole`** (`Reader`, `Author` from linked `Tbl_Author.ReaderId`) | `ReaderPolicy` (`Reader`, `Author`), `AuthorDeskPolicy` (`Reader`/`Author` + `AuthorDeskRequirement`) | `reader_refresh_token` (`HttpOnly`, `SameSite=Strict`, `Path=/api/public/auth`) | `typ == "access"`, `EnumPublicRole.Reader`, `IsActive`, `RefreshTokenHash != null`, `ActiveSessionId == jti` |

#### Non-Negotiable Auth Rules
- **AuthorDesk Identity Rule:** `AuthorDeskAuthorizationHandler` resolves `Tbl_Author.AuthorId` via `a.ReaderId == sub && a.IsApproved && a.IsActive` into scoped `ICurrentAuthor` **without overwriting `sub` (`ReaderId`)**. When the desk is closed/paused, authorization fails with **HTTP `403 ME#403`** (never `401`, which would cause frontend refresh loops).
- **Explicit Policy Attributes:** Every authenticated endpoint MUST specify an explicit policy (`[Authorize(Policy = MagizineClaims.StaffPolicy)]`, `AdminOnlyPolicy`, `ReaderPolicy`, or `AuthorDeskPolicy`) — never rely on bare `[Authorize]`.
- **Token Security:**
  - Pin HS256 (`JwtOptions.ToValidationParameters()`), `MapInboundClaims = false`, `ClockSkew = TimeSpan.Zero`, and 32+ byte per-API signing keys (`Jwt:Key`).
  - Refresh tokens are 64-byte CSPRNG opaque tokens; persist **only** the SHA-256 hex digest (`RefreshTokenHash`) with a 30-second concurrent grace period (`PreviousRefreshTokenHash`) and `DbUpdateConcurrencyException` retry loops.
  - Clear `ActiveSessionId` and all refresh token hash columns immediately on Logout, Password Change, Deactivation, or Deletion.
- **Passwords:**
  - Use `PasswordHasher` (BCrypt work factor 12; bounds `10..20`) exclusively.
  - Always check `Encoding.UTF8.GetByteCount(password) <= PasswordHasher.MaxPasswordBytes` (72 bytes) **before** calling `_passwordHasher.Hash(...)`, returning `JsonResource.Validation`.
  - **Never** log, return, or project `PasswordHash` or refresh token hashes.

### 5.2 Rate Limiting, CORS, HTML Sanitization & Secrets
- **Rate Limiting (`AddRateLimiter`):**
  - Per-IP fixed-window behind `UseForwardedHeaders`: `"auth-strict"` (`10/min` on Login/Register/ChangePassword), `"auth-refresh"` (`30/min` on Refresh), `"pitch-submit"` (`5/min` on Public pitch submit).
  - Read permit limits lazily from `httpContext.RequestServices.GetRequiredService<IConfiguration>()` inside the policy callback so both production config and test overrides apply cleanly.
  - `OnRejected` MUST return HTTP `429` + `Retry-After` header + PascalCase `ErrorEnvelope` (`JsonResource.TooManyRequests`).
- **CORS (`CorsOptions.Validate`):**
  - Empty allowlist by default (blocks cross-origin browser calls until configured).
  - Rejects `*`, blank entries, trailing slashes, paths, query strings, fragments, and `UserInfo` at startup.
- **Server-Side XSS Defense (`IStoryHtmlSanitizer`):**
  - Sanitize all HTML article/manuscript bodies on `Create`, `Update`, `SubmitForReview`, and `Review` publish via `StoryHtmlSanitizer` (`Ganss.Xss.HtmlSanitizer` / AngleSharp DOM).
  - Strict allowlist: `p, br, h2, h3, h4, strong, em, i, u, a` (`href` restricted to `https`/`http`/`mailto` only), `blockquote, ul, ol, li, hr`; converts `<b>` → `<strong>`; strips `<script>`, `<style>`, `<iframe>`, inline styles, classes, and all `on*` handlers.
- **Secrets Hygiene:**
  - **NEVER** commit connection strings, SQL passwords, or `Jwt:Key` to `appsettings*.json`, `AppDbContext.cs`, `Dockerfile`, or Markdown docs. Use `dotnet user-secrets` (local dev) and environment variables / secret managers (production).
  - Always resolve `ILoggerFactory` from `context.HttpContext.RequestServices` inside `JwtBearerEvents` — never capture a disposed startup `LoggerFactory`.

---

## 6. Editorial Domain & Media Upload Rules

### 6.1 Enum Integrity
- Validate every persisted enum string via `EnumExtensions.TryToEnum<TEnum>(out var parsed)` / `.ToDbString()`.
- `EnumExtensions` rejects raw numeric strings (`"999"`, `"-1"`, `"0"`, `"+1"`) and enforces `Enum.IsDefined(parsed)` — never persist unvalidated status/role strings.

### 6.2 Editorial Workflow & Role Boundaries
- **`Tbl_RequestArticle` States:** `Draft`, `Submitted`, `Approved`, `Rejected`, `Pitched`, `Kept`, `Declined`.
  - Admin review queue (`GetRequestArticleList` & `GetRequestArticleById`) MUST exclude `Draft`, `Pitched`, `Kept`, and `Declined`.
  - `ListWritingAccountsAsync` MUST set `Body = null` whenever `Status != Pitched` (prevents leaking unpublished Author drafts).
  - Once `Status == Approved`, the manuscript is permanently locked (`JsonResource.Forbidden` on Author edit/submit/delete).
  - On `ReviewRequestArticle`: `Editor` curation flags (`IsFeatured`, `IsSpotlight`) MUST be ignored (`false`); only `Admin` can set them. Respect optional `ExpectedUpdatedAt` (`JsonResource.Conflict` on mismatch).
  - On `ResolveWritingAsync`: `Decline` sets `Declined` (never `Rejected`); `Open` clears `SubTitle = null`, preserves paragraph breaks, refuses silently reactivating a paused (`!IsActive`) linked author (`JsonResource.Validation`), and never claims an unlinked author profile by email (`JsonResource.Conflict`).
- **`Tbl_Article` States:** `Draft`, `InReview`, `Published`, `Archived`.
  - `ChangeArticleStatus` accepts nullable `bool? IsFeatured` / `IsSpotlight` (preserving omitted values) and preserves original `PublishedAt` (`article.PublishedAt ??= now`).
  - Public article queries strictly filter `Status = 'Published'`.

### 6.3 Media Upload & Serving Rules (`IFileStorageService`)
- All multipart upload actions MUST declare:
  ```csharp
  [RequestSizeLimit(FileStorageExtensions.MaxMultipartRequestSizeBytes)]
  [RequestFormLimits(MultipartBodyLengthLimit = FileStorageExtensions.MaxMultipartRequestSizeBytes)]
  ```
- Allowed image signatures (magic-byte validated): `.jpg`, `.jpeg`, `.png`, `.webp` only, max **5 MB** per file, stored under `SharedUploads/{articles,authors,ads}/{ULID}.{ext}` and served at `/uploads/*` with `X-Content-Type-Options: nosniff`, `Cache-Control: public, max-age=31536000, immutable`, and an explicit image-only `FileExtensionContentTypeProvider`.
- **Article Media Invariants:**
  - Cover photo is required before adding gallery photos.
  - Total active gallery photos per article/manuscript MUST NOT exceed **10** (`kept + new <= 10`).
  - `RemoveCover = true` MUST be rejected if any active gallery photos remain.
  - Cover `PhotoUrl` fallback MUST only accept `/uploads/...` (without `..`) or `http://`/`https://` URIs (blocks `javascript:` / `data:`).
  - Append gallery `SortOrder` starting after `keptPhotos.Max(SortOrder)`.
  - Track every uploaded file in `newlySavedFiles` and call `await _fileStorage.DeletePhotosAsync(newlySavedFiles, CancellationToken.None)` inside `catch` blocks on failure.
  - In `PurgeExpiredPhotosAsync`, commit `_db.SaveChangesAsync(ct)` **before** deleting physical files from disk.
- **Dockerfiles:** Copy all referenced `.csproj` files (`Magizine.DataBase`, `Magizine.Shared`, target API) before `dotnet restore`, create `/app/SharedUploads` owned by `$APP_UID`, and set `ENV FileStorage__UploadPath=/app/SharedUploads`.

---

## 7. C# 13 Code Style, Naming & Dependency Conventions

### 7.1 Language & Style Standards
- Target `net10.0` with `<Nullable>enable</Nullable>` and `<ImplicitUsings>enable</ImplicitUsings>`.
- Use **file-scoped namespaces** (`namespace MagizinePublic.Api.Features.AuthorArticle;`).
- Mark Controllers, Services, DTOs, Options, and Helpers **`sealed`** by default (leave non-sealed only when inheritance or Moq proxying is required, such as `MagizineDbContext` and `DapperService`).
- Use `DateTimeOffset` with injected **`TimeProvider`** (`_timeProvider.GetUtcNow()`) — avoid direct `DateTime.UtcNow` in services.
- Always accept and propagate `CancellationToken ct` on all controller actions and EF Core async calls.
- Normalize strings consistently: `.Trim()`, `.ToLowerInvariant()` for emails/usernames/slugs (sargable SQL equality instead of `a.Email.ToLower()` in LINQ), and explicit `StringComparison.Ordinal` / `StringComparison.OrdinalIgnoreCase`.
- Annotate every Request DTO with `[Required]`, `[StringLength]`, `[EmailAddress]` bounds matching exact SQL Server column lengths (`AppDbContext.cs`).

### 7.2 Naming Conventions
| Element | Convention | Example |
| :--- | :--- | :--- |
| Controller | `<Feature>Controller` | `AuthorArticleController` |
| Service | `<Feature>Service` | `AuthorArticleService` |
| Request DTO | `<Verb><Entity>ReqModel` | `CreateArticleReqModel`, `LinkAuthorReaderReqModel` |
| Response DTO | `<Entity>ResModel` | `ArticleResModel`, `ReaderProfileResModel` |
| Enum | `Enum<DomainName>` | `EnumAdminRole`, `EnumArticleStatus` |
| Scaffolded Entity | `Tbl<TableName>` | `TblRequestArticle`, `TblReaderBookmark` |
| Stored Procedure | `fn_get_<entity>_<op>` | `fn_get_article_list`, `fn_get_article_by_slug` |
| SQL Migration | `NN_Migration_<Topic>_SqlServer.sql` | `11_Migration_TwoApi_Roles_And_Session_SqlServer.sql` |

### 7.3 NuGet Package Alignment
- Keep EF Core (`Microsoft.EntityFrameworkCore*`), `JwtBearer`, and `System.Security.Cryptography.Pkcs` aligned on the same patch train (currently **`10.0.15`**), `Microsoft.Data.SqlClient` on **`6.1.7`**, `HtmlSanitizer` on **`9.2.1039`**, and `Scalar.AspNetCore` on **`2.17.11`**.
- Never introduce unapproved third-party NuGet packages without explicit architectural approval.

---

## 8. Testing & Verification Gate Rules (`Magizine.Tests`)

### 8.1 Test Design Standards
- Stack: **xUnit + Moq + FluentAssertions + `Microsoft.AspNetCore.Mvc.Testing` + `Microsoft.EntityFrameworkCore.InMemory`**.
- Always isolate each test/fixture with a unique InMemory DB name (`$"TestDb_{Guid.NewGuid():N}"`) and replace `DapperService` with an in-memory/mock implementation so integration tests never touch live SQL Server.
- For `MagizinePublic.Api` integration tests, declare `extern alias PublicApi;` and use `WebApplicationFactory<PublicApi::Program>` to avoid `Program` collision with `MagizineAdmin.Api`.
- When using a fake `AuthenticationHandler` in integration tests, set `RoleClaimType` explicitly:
  ```csharp
  new ClaimsIdentity(claims, "Test", MagizineClaims.Subject, MagizineClaims.Role)
  ```
- Inject test `Jwt:*`, `ConnectionStrings:DefaultConnection`, and `RateLimiting:*` via `ConfigureAppConfiguration` so tests run cleanly without developer `user-secrets`.
- Every feature or security change MUST cover: success path, validation/duplicate/conflict errors, role/policy & ownership checks (`401`/`403`/`ME#000`), and media rollback or sanitization rules where applicable.

### 8.2 Mandatory Pre-Commit Verification Gate
Run inside `MagizineBackend/` after every final edit (zero failures, zero warnings):
```powershell
dotnet clean MagizineBackend.slnx
dotnet build MagizineBackend.slnx
dotnet test Magizine.Tests/Magizine.Tests.csproj --no-restore
```
*(In offline environments, run `dotnet restore MagizineBackend.slnx --source "$env:USERPROFILE\.nuget\packages" --ignore-failed-sources` before `dotnet build --no-restore`.)*

Verify zero legacy `long` entity IDs and zero leaked credentials:
```powershell
Get-ChildItem -Recurse -Filter "*.cs" |
  Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' } |
  Select-String -Pattern '\blong\??\s+\w*Id\b'
```

---

## 9. Quick Pre-PR / Code Review Checklist

- [ ] Vertical slice placed in the right API (`MagizinePublic.Api` or `MagizineAdmin.Api`) and registered in `FeatureManager.cs`.
- [ ] Explicit authorization policy attribute (`StaffPolicy`, `AdminOnlyPolicy`, `ReaderPolicy`, `AuthorDeskPolicy`, or `[AllowAnonymous]`) + rate limiting on sensitive endpoints.
- [ ] Writes via EF Core (`Ulid.NewUlid().ToString()`, `SaveChangesAsync(ct)`, `TimeProvider`); reads via Dapper SP (`TotalCount` col 1, `IsDeleted = 0`) or `.AsNoTracking()`.
- [ ] All SQL changes mirrored in `NN_Migration_*_SqlServer.sql` + `Full_Database_Script_SqlServer.sql`, rescaffolded with `.\Doc\Rescaffold.ps1`, zero hand-edits in `EFContext/`.
- [ ] Every business error uses 2-arg `Result<T>.Error(JsonResource.*, "Message")`; zero raw `ex.Message` or `PasswordHash` exposure.
- [ ] DTOs have `[Required]`/`[StringLength]` bounds matching SQL columns; PascalCase JSON + string enums preserved.
- [ ] HTML bodies sanitized via `IStoryHtmlSanitizer`; uploads enforce 5 MB / 10 gallery / cover-first / `newlySavedFiles` catch rollback.
- [ ] `dotnet clean` → `dotnet build` (**0 Warnings, 0 Errors**) → `dotnet test` (**100% Pass**) verified; zero secrets in tracked files.
