# L'ÉDITION — MagizineBackend
## Project Scope & Latest Changes (Build Brief for Cursor)

| | |
|---|---|
| **Generated** | 2026-10-11 |
| **Base commit** | `ceeeaaa` (DOC v2 for Approval) |
| **Previous known state** | `525ddf0` (DataBase Change to Local MSSQL and Every ID for Used ULID) |
| **Purpose** | Complete reference of the current system + the changes in the latest pull, so an AI build assistant (Cursor) can extend the codebase without re-reading everything |
| **Solution** | `MagizineBackend.slnx` — .NET 10 / C# 13 |

---

## 1. Project Scope

**L'ÉDITION** is an enterprise digital magazine / journalistic publishing platform. Three specialized API gateways share one data and domain layer.

| Project | Role | HTTP / HTTPS | Description |
|---|---|---|---|
| `MagizinePublic.Api` | Reader Gateway | `5080` / `7080` | Published article feed, slug lookup, categories. All endpoints anonymous. |
| `MagizineAuthor.Api` | Author Gateway | `5267` / `7137` | Author article staging workspace (draft, edit, photos, submit, delete). |
| `MagizineAdmin.Api` | Admin Gateway | `5024` / `7036` | Editorial governance: article review/publishing, categories, authors, request-article review queue, photo purge. |
| `Magizine.DataBase` | Command layer | — | EF Core 10, `MagizineDbContext`, global soft-delete query filters, ULID paging helpers. |
| `Magizine.Shared` | Query & domain | — | Dapper 2.1 `DapperService` (stored procedures), `Result<T>` monad, JWT, BCrypt `PasswordHasher`, file storage, DTOs, enums, exceptions. |
| `Magizine.Tests` | Test suite | — | xUnit + Moq + FluentAssertions (security, paging, enums, error mapping, categories, media storage). |

### 1.1 Architecture highlights

- **CQRS read/write split** — Writes via EF Core (`MagizineDbContext`); reads via Dapper stored procedures (`fn_get_*`) with `TotalCount` as the first result column and a `splitOn` name.
- **ULID identity** — All PKs/FKs are 26-char Crockford Base32 ULIDs (`VARCHAR(26)`), generated app-side via `Ulid.NewUlid().ToString()`.
- **Soft delete everywhere** — `IsDeleted` / `DeletedAt` / `DeletedByAdminId`; `MagizineDbContext` applies `HasQueryFilter(e => !e.IsDeleted)`; use `.IgnoreQueryFilters()` to bypass.
- **Transport standard** — `Result<T>` monad (`RespType`/`RespCode`/`RespDesp`/`Data`), PascalCase JSON, enums serialized as strings, `ErrorEnvelope` for non-200 responses.
- **Scalar OpenAPI** — Each API exposes `/scalar/v1` (dev) and `/openapi/v1.json`.

### 1.2 Data model (11 tables)

`Tbl_AboutAndAppData`, `Tbl_Ad`, `Tbl_Admin`, `Tbl_Article`, `Tbl_ArticleCategory`, **`Tbl_ArticlePhoto` (NEW)**, `Tbl_Author`, `Tbl_ContactMessage`, `Tbl_Newsletter`, `Tbl_Notification`, `Tbl_RequestArticle` (rebuilt).

---

## 2. What Changed in the Latest Pull

Six commits on top of `525ddf0`:

| Commit | Summary |
|---|---|
| `5f48bfe` | Photo store and photo features (new `IFileStorageService`, `Tbl_ArticlePhoto`) |
| `cf424b9` | Production hardening |
| `9b99538` | Scalar API testing usage (launchSettings → `scalar/v1`) |
| `5deb326` | Article workflow fix v1 (request-article staging rework) |
| `249f22d` | Article documentation update |
| `ceeeaaa` | Docs v2 for approval |

### 2.1 NEW: Shared photo/media storage (`Magizine.Shared/Services`)

- **`IFileStorageService`** — provider-agnostic contract: `SavePhotoAsync(IFormFile file, string folder, ct) → Result<string>` (returns relative URL), `DeletePhotoAsync(url)`, `DeletePhotosAsync(urls)`. Designed so local storage can be swapped for S3/R2/Azure Blob without touching controllers.
- **`LocalFileStorageService`** — production-hardened local implementation:
  - Extension allowlist: `.jpg`, `.jpeg`, `.png`, `.webp`
  - Size limit: 5 MB per photo (`FileStorageOptions.MaxFileSizeBytes`)
  - Folder allowlist: `articles`, `authors`, `ads`
  - **Magic-byte validation** (prevents renamed executables/SVGs): JPEG `FF D8 FF`, PNG `89 50 4E 47 0D 0A 1A 0A`, WebP `RIFF…WEBP`
  - Server-generated ULID filenames (`{ulid}{ext}`) — no collisions, no client-supplied names
  - Delete guards against directory traversal; external URLs (e.g. Unsplash) are skipped
- **`FileStorageOptions`** — bound from `"FileStorage"` config section: `UploadPath` (defaults to `<solution root>/SharedUploads`, shared by all 3 APIs), `RequestPath` (`/uploads`), `MaxFileSizeBytes` (5 MB), `MaxGalleryPhotosPerRequest` (10).
- **`FileStorageExtensions`** — `AddMagizineFileStorage(configuration)` (options + `FormOptions.MultipartBodyLengthLimit` = 60 MB + singleton `IFileStorageService`) and `UseMagizineStaticFiles()` (serves `/uploads` with `Cache-Control: public, max-age=31536000, immutable` — safe because filenames are unique ULIDs).
- **Wiring** — every API: `FeatureManager.AddFeatureServices()` calls `builder.Services.AddMagizineFileStorage(builder.Configuration);` and `Program.cs` calls `app.UseMagizineStaticFiles();`.
- `Magizine.Shared.csproj` gained `<FrameworkReference Include="Microsoft.AspNetCore.App" />` (for `IFormFile`/HTTP abstractions).
- Tests: `Magizine.Tests/Features/Media/LocalFileStorageServiceTests.cs`.

### 2.2 NEW table: `Tbl_ArticlePhoto` (article galleries)

| Column | Type | Notes |
|---|---|---|
| `ArticlePhotoId` | VARCHAR(26) PK | ULID |
| `ArticleId` | VARCHAR(26) NULL | FK to `Tbl_Article` (set once published) |
| `RequestArticleId` | VARCHAR(26) NULL | FK to `Tbl_RequestArticle` (while staged) |
| `PhotoUrl` | NVARCHAR(300) | relative `/uploads/articles/{ulid}.webp` or external URL |
| `Caption`, `Credit` | NVARCHAR NULL | |
| `SortOrder` | INT | display order |
| audit | | `CreatedAt`, `UpdatedAt`, `IsDeleted`, `DeletedAt`, `DeletedByAdminId` |

A photo row is linked to a **staged request** first; on admin approval the rows are re-pointed to the new **published article** (`ArticleId`). Both FKs are nullable by design.

### 2.3 BREAKING: Article staging & approval workflow rework

The old flow (author writes straight to `Tbl_Article`; anonymous public pitch submission) was replaced with a **staging-table workflow**:

```
Author Portal  (/api/author/article/*)
  Create/Update in Tbl_RequestArticle  →  Status = "Draft" (PRIVATE, hidden from Admin)
                                          Status = "Submitted" (in Admin review queue)
  Author can edit / upload photos / delete while Status != "Approved"
        │  SubmitForReview: Draft/Rejected → Submitted
        ▼
Admin Portal  (/api/admin/requestarticle/*)
  List/Detail: Draft rows strictly hidden (p_exclude_draft = true)
  Review: "Rejected" → Status=Rejected + AdminNotes (author can edit & resubmit)
          "Approved" → ATOMIC publish:
               1. slug uniqueness in Tbl_Article (append -xxxxx if taken)
               2. INSERT Tbl_Article  Status="Published", PublishedAt=now
               3. re-link all active Tbl_ArticlePhoto rows to the new ArticleId
               4. request.Status="Approved" (LOCKED), PublishedArticleId, ReviewedAt, ReviewedByAdminId
        ▼
Public Website  (/api/public/article/*)
  GET /list and /{slug} — Published only, now include Photos[] gallery
```

**`Tbl_RequestArticle` was rebuilt** (drop & recreate, migration `04`): `RequestArticleId`, `Title`, `SubTitle`, `Slug`, `Body`, `PhotoUrl`, `PhotoCaption`, `PhotoCredit`, `ArticleCategoryId`, `AuthorId`, `Status`, `SubmittedAt`, `ReviewedAt`, `ReviewedByAdminId`, `AdminNotes`, `PublishedArticleId`, `CreatedAt`, `UpdatedAt`, `IsDeleted`, `DeletedAt`, `DeletedByAdminId`.

**Status enums** (member name = stored value, no mapping layer):
- `EnumRequestArticleStatus`: `Draft`, `Submitted`, `Approved`, `Rejected`
- `EnumArticleStatus`: `Draft`, `InReview`, `Published`, `Archived`

**Author API (`MagizineAuthor.Api`) — now stages in `Tbl_RequestArticle`:**
- `POST /api/author/article/Create` — **`multipart/form-data`** (60 MB limit): `Title` (req), `SubTitle`, `Body`, `ArticleCategoryId` (req), `Status` (`"Draft"` default, accepts `"Submit"`/`"Submitted"`), `CoverPhoto` (file, optional), `PhotoUrl` (external fallback), `PhotoCaption`, `PhotoCredit`, `GalleryItems[]` (each: `File`, `Caption`, `Credit`, `SortOrder`; max 10). AuthorId forced server-side.
- `POST /api/author/article/Update` — **`multipart/form-data`**: same + `NewGalleryItems[]`, `RemoveArticlePhotoIds[]` (soft-deletes). **Locked when `Status === "Approved"`**.
- `POST /api/author/article/SubmitForReview` — JSON `{ RequestArticleId }`; rejects if already Approved.
- `POST /api/author/article/Delete` — **NEW**; soft-deletes the request and its gallery photos; locked when Approved.
- `POST /api/author/article/Detail` — returns `Photos[]` (via `fn_get_article_photos_by_request_id`).
- `POST /api/author/article/List` — strict `AuthorId` ownership filter, `p_exclude_draft=false`.

**Admin API review queue (`/api/admin/requestarticle/*`):**
- `List` — hides Drafts; filters `SearchKeyword` (Title/SubTitle), `ArticleCategoryId`, `AuthorId`, `Status`.
- `Detail` — full fields + `Photos[]`.
- `Review` — `{ RequestArticleId, Status ("Approved"/"Rejected"), AdminNotes, IsFeatured, IsSpotlight }`; only `Submitted` rows are reviewable; re-review of an Approved row is rejected.

**Public API:**
- **REMOVED**: `POST /api/public/requestarticle/submit` (controller, service, and DI registration deleted). Only authors can create content now.
- `GET /api/public/article/list` — Published only, filters keyword/category/author/featured/spotlight.
- `GET /api/public/article/{slug}` — Published only, now returns `Photos[]`.

### 2.4 Admin live-article management (`/api/admin/article/*`)

- `Create` / `Update` — **`multipart/form-data`** with `CoverPhoto`, `GalleryItems[]` / `NewGalleryItems[]`, `RemoveArticlePhotoIds[]`; validates category **and author** exist; `PublishedAt` set when `Status = "Published"`.
- `ChangeStatus` — manages `Status`, `IsFeatured`, `IsSpotlight`, and `PublishedAt` (set on publish, cleared otherwise).
- `Delete` — soft-deletes article + gallery photos (records `DeletedByAdminId`).
- **NEW** `PurgeExpiredPhotos` — `{ RetentionDays = 30 }`: permanently deletes soft-deleted `Tbl_ArticlePhoto` rows older than the window **and their physical files** (uses `.IgnoreQueryFilters()`).
- `Detail` — now includes `Photos[]`.

### 2.5 DTO changes (`Magizine.Shared/Models`)

- `Article/ArticleModels.cs` — new `ArticlePhotoUploadItem` (atomic `File`+`Caption`+`Credit`+`SortOrder`, bound via `GalleryItems[0].File` form keys — eliminates parallel-array index bugs), `ArticlePhotoResModel`, `ArticleResModel.Photos`, `CreateArticleReqModel.CoverPhoto/GalleryItems`, `UpdateArticleReqModel.CoverPhoto/NewGalleryItems/RemoveArticlePhotoIds`, `PurgeExpiredPhotosReqModel`.
- `RequestArticle/RequestArticleModels.cs` — `RequestArticleResModel` now carries full article fields + `Photos` + `PublishedArticleId`; `CreateRequestArticleReqModel` / `UpdateRequestArticleReqModel` (multipart + photos); `ReviewRequestArticleReqModel` (+`IsFeatured`, `IsSpotlight`); `RequestArticleListReqModel` (+`ArticleCategoryId`, `AuthorId`).

### 2.6 Database migrations (run in order)

- `Database_Scripts/03_Migration_ArticlePhoto_And_TableFixes_SqlServer.sql` — `PhotoUrl`/`ImageUrl` columns widened to `NVARCHAR(300)`; creates `Tbl_ArticlePhoto`.
- `Database_Scripts/04_Migration_RequestArticle_Workflow_Fix_SqlServer.sql` — drops dependent FKs, drops & recreates `Tbl_RequestArticle` (new schema), recreates `Tbl_ArticlePhoto` with both nullable FKs and indexes.
- `Database_Scripts/Full_Database_Script_SqlServer.sql` — full fresh-install script, updated (+239 lines).

> For an existing database at `525ddf0`: apply `03` then `04`. For a fresh install: run `Full_Database_Script_SqlServer.sql` only.

### 2.7 Docs & tooling added

- `Doc/Frontend_Article_Approval_Workflow_Guide.md` (+ PDF) — frontend contract for the staging/review/publish workflow, UI permission matrix per status.
- `Doc/Frontend_Photo_Upload_And_Display_Guide.md` (+ PDF) — photo system (cover vs gallery), validation rules, complete endpoint matrix, FormData examples.
- `Production_Photo_Storage_And_Config_Guide.md` (+ `.xlsx`) — production photo storage configuration.
- `Doc/MagizineBackend.postman_collection.json` — updated with new endpoints (+453 lines).
- `launchSettings.json` (all 3 APIs) — launch to `scalar/v1`; Docker profiles (Author: HTTP `8082`, HTTPS `8083`).
- `MagizineAuthor.Api` — added `Scalar.AspNetCore` 2.17.10.
- `.gitignore` updated.

---

## 3. Complete Endpoint Catalog (current)

### 3.1 Public API (`MagizinePublic.Api` — 5080) — all anonymous
| Method | Route | Notes |
|---|---|---|
| GET | `/api/public/article/list` | Published only; query params: `SearchKeyword`, `ArticleCategoryId`, `AuthorId`, `Status`(ignored—Published), `IsFeatured`, `IsSpotlight`, `Page`, `PageSize` |
| GET | `/api/public/article/{slug}` | Published only; returns `Photos[]` |
| GET | `/api/public/article-category/list` | Active categories |
| GET | `/api/public/article-category/{slug}` | Category by slug |

### 3.2 Author API (`MagizineAuthor.Api` — 5267)
| Method | Route | Content-Type | Notes |
|---|---|---|---|
| POST | `/api/author/article/List` | JSON | Own articles (Draft/Submitted/Rejected visible to author) |
| POST | `/api/author/article/Detail` | JSON | Includes `Photos[]` |
| POST | `/api/author/article/Create` | **multipart/form-data** | Draft or Submitted; cover + up to 10 gallery photos |
| POST | `/api/author/article/Update` | **multipart/form-data** | Locked when Approved |
| POST | `/api/author/article/SubmitForReview` | JSON | Draft/Rejected → Submitted |
| POST | `/api/author/article/Delete` | JSON | **NEW**; locked when Approved |
| GET | `/api/author/article-category/list` | — | Category dropdown for writing |

### 3.3 Admin API (`MagizineAdmin.Api` — 5024)
| Method | Route | Content-Type | Notes |
|---|---|---|---|
| POST | `/api/admin/article/List` | JSON | All articles, paged + filters |
| POST | `/api/admin/article/Detail` | JSON | Includes `Photos[]` |
| POST | `/api/admin/article/Create` | **multipart/form-data** | Validates author + category |
| POST | `/api/admin/article/Update` | **multipart/form-data** | Cover replace, gallery add/remove |
| POST | `/api/admin/article/ChangeStatus` | JSON | Publish/archive/feature/spotlight |
| POST | `/api/admin/article/Delete` | JSON | Soft-delete + photos |
| POST | `/api/admin/article/PurgeExpiredPhotos` | JSON | **NEW**; permanent purge of soft-deleted photos |
| POST | `/api/admin/requestarticle/List` | JSON | Review queue — **Drafts hidden** |
| POST | `/api/admin/requestarticle/Detail` | JSON | Includes `Photos[]` |
| POST | `/api/admin/requestarticle/Review` | JSON | Approve (auto-publish) or Reject |
| POST | `/api/admin/article-category/{List,Detail,Create,Update,Delete}` | JSON | Category CRUD |
| POST | `/api/admin/author/{List,Detail,Create,Update,ChangeStatus,Delete}` | JSON | Author CRUD (Create auto-approves) |

---

## 4. Status & Permission Matrix (frontend contract)

| `Tbl_RequestArticle.Status` | Author edit? | Author delete? | Author submit? | Visible to Admin? |
|---|---|---|---|---|
| `Draft` | ✅ | ✅ | ✅ | ❌ (private) |
| `Submitted` | ✅ | ✅ | ✅ (resubmit) | ✅ |
| `Rejected` | ✅ (fix + resubmit) | ✅ | ✅ | ✅ (shows `AdminNotes`) |
| `Approved` | ❌ locked | ❌ locked | ❌ locked | ✅ (live via `PublishedArticleId`) |

Photo limits: `.jpg/.jpeg/.png/.webp` only · 5 MB per photo · max 10 gallery photos per request · 60 MB total multipart body · magic-byte validation enforced.

---

## 5. Authentication Status (known gaps — unchanged by this pull)

- **No login/signup endpoints exist anywhere** (no admin, author, or reader login). The JWT stack is built and tested (`JwtTokenGenerator`, `JwtOptions`, BCrypt `PasswordHasher`, `MagizineClaims` with `sub`/`username`/`role`) and Bearer middleware is registered in Admin/Author APIs, but no controller issues or consumes tokens.
- `[Authorize]` attributes are **commented out** on every controller ("temporarily for testing").
- Identity is **hardcoded**: `AuthorizedAdminId = "01JADMIN000000000000000001"`, `AuthorizedAuthorId = "01JAUTHOR00000000000000001"` (seeded rows), each marked `// TODO: Extract from HttpContext when Auth is fully active`.
- `MagizinePublic.Api` has **no JWT wiring** (deliberately anonymous today).
- CORS: `Cors:AllowedOrigins` is empty in all `appsettings.json` — same-origin only until a frontend is added (wildcards rejected at startup by `CorsOptions.Validate`).

---

## 6. Build & Run

1. **Database (SQL Server)** — fresh: run `Database_Scripts/Full_Database_Script_SqlServer.sql`. Existing `525ddf0` DB: run `03_` then `04_` migration scripts. (PostgreSQL/Supabase equivalents exist in `Database_Scripts/Full_Database_Script.sql` and `Doc/Supabase_Schema.sql`, but `DapperService` is `SqlClient`-only today.)
2. **Secrets** (per API project):
   ```bash
   dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<your SQL Server connection string>" --project MagizineAdmin.Api
   dotnet user-secrets set "Jwt:Key" "<32+ char key>" --project MagizineAdmin.Api
   # same for MagizineAuthor.Api (Jwt:Key) and MagizinePublic.Api (connection string only)
   ```
   `appsettings.json` already carries `Jwt:Issuer`/`Jwt:Audience`/`AccessTokenExpiryMinutes` (120).
3. **Build & run**:
   ```bash
   ./skill.sh build
   ./skill.sh run-admin    # http://localhost:5024/scalar/v1
   ./skill.sh run-author   # http://localhost:5267/scalar/v1
   ./skill.sh run-public   # http://localhost:5080/scalar/v1
   ```
4. **Uploads** — `SharedUploads/` is auto-created at the solution root and served at `/uploads` on all three APIs. Set `FileStorage:UploadPath` to a shared/UNC path for multi-server deployments.
5. **Tests**: `./skill.sh test`.

---

## 7. Build Backlog for Cursor (proposed — not yet implemented)

1. **Auth endpoints** — first login flow in the solution. Recommended order: admin login → author login → reader register/login (`POST /api/public/reader-auth/register|login|me` per `Doc/Feature_Spec_Reader_Bookmarks_Author_Subscriptions.md`), issuing JWTs with `role` claims (`SuperAdmin`/`Admin`/`Editor`, author role, `Reader`). Then re-enable the commented-out `[Authorize]` attributes and replace the hardcoded `AuthorizedAdminId`/`AuthorizedAuthorId` with `User.FindFirst(MagizineClaims.Subject)`.
2. **Reader identity + bookmarks + author subscriptions** — full spec ready in `Doc/Feature_Spec_Reader_Bookmarks_Author_Subscriptions.md` (tables `Tbl_Reader`, `Tbl_Bookmark`, `Tbl_AuthorSubscription`; 6 Dapper SPs; endpoints; ~5–6 dev-days). Consolidated flow doc: `Doc/Flow_Signup_Author_Role_Reader_Features.md`.
3. **Link pitches to accounts** — currently no way for a "pending author" to log in; consider admin creating author with `IsApproved=false` until first login.
4. **Rate limiting** on auth endpoints (none exists — required before public launch).
5. **Notifications** — `Tbl_Notification` is modeled but nothing writes to it (e.g., notify author on pitch/request rejection or new subscriber).
6. **Refresh tokens / revocation** — JWTs are stateless today.
7. **`DapperService` provider awareness** — currently hardcoded `Microsoft.Data.SqlClient`, blocking the PostgreSQL read path.

---

## 8. Conventions to Follow When Building

- Vertical slices: `Features/<Feature>/<Feature>Controller.cs` + `<Feature>Service.cs`, `sealed class`, route `api/{portal}/{feature}`.
- Services return `Result<T>`; controllers return `Ok(result)`; never raw entities.
- Writes via EF Core + `SaveChangesAsync`; reads via `DapperService.GetPagedListAsync<T>(sp, params, splitOn, pageReq)` / `GetFirstOrDefaultAsync<T>` / `GetListAsync<T>`.
- Catch unique violations with the `IsUniqueViolation` helper (SQL 2601/2627 + message sniffing).
- ULIDs for all keys; soft-delete audit fields on every table.
- Multipart endpoints need `[RequestSizeLimit]` + `[RequestFormLimits]` (see `FileStorageExtensions.MaxMultipartRequestSizeBytes`).
- Keep JSON PascalCase + string enums (both `AddJsonOptions` **and** `ConfigureHttpJsonOptions` are configured — the latter is required because `GlobalExceptionHandler` writes via `HttpResponse.WriteAsJsonAsync`).
