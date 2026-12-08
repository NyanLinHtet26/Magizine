# AGENTS.md — MagizineBackend (.NET 10 / C# 13)

Backend solution (`MagizineBackend.slnx`) for **L'ÉDITION**. Follow these instructions strictly when reading, editing, testing, or scaffolding backend code.

## Solution Layout

| Project | Purpose |
| :--- | :--- |
| `MagizinePublic.Api` | Reader & public gateway (`:5080` / `:7080`): Articles, Categories, Reader Auth, Bookmarks, Anonymous Pitches |
| `MagizineAuthor.Api` | Author staging portal (`:5267` / `:7137`): Author Auth (requires Admin approval), Staged Article CRUD (`Tbl_RequestArticle`), Categories |
| `MagizineAdmin.Api` | Editorial back-office (`:5024` / `:7036`): Admin Auth, Live Articles (`Tbl_Article`), Review Queue (`Tbl_RequestArticle`), Categories, Authors |
| `Magizine.DataBase` | Command persistence: EF Core 10 (`EFContext/AppDbContext.cs` scaffolded + `MagizineDbContext.cs` soft-delete filters) |
| `Magizine.Shared` | Domain core: `Result<T>`, `ErrorEnvelope`, `ErrorMapper`, `DapperService`, JWT/BCrypt/CORS security, `IFileStorageService`, DTOs, Enums |
| `Magizine.Tests` | xUnit + Moq + FluentAssertions test suite |

## Build, Test & Tooling Commands

```powershell
# Build entire solution
dotnet build MagizineBackend.slnx

# Run tests (set VSTEST timeouts if running from bash via ./skill.sh test)
dotnet test Magizine.Tests/Magizine.Tests.csproj --no-restore

# Run individual APIs (Dev Scalar UI at /scalar/v1, OpenAPI JSON at /openapi/v1.json)
dotnet run --project MagizineAdmin.Api --launch-profile http
dotnet run --project MagizineAuthor.Api --launch-profile http
dotnet run --project MagizinePublic.Api --launch-profile http

# Re-scaffold EF entities after SQL Server schema changes (ONLY touches Magizine.DataBase/EFContext/)
powershell -ExecutionPolicy Bypass -File .\Doc\Rescaffold.ps1
```

Git Bash helper: `./skill.sh help` (`build`, `test`, `clean`, `format`, `check-ulid`, `run-admin`, `run-author`, `run-public`, `scaffold`).

## Architecture & Coding Standards

1. **Vertical Slices**: Organize features under `Features/<Feature>/<Feature>Controller.cs` + `<Feature>Service.cs`. Mark controllers, services, and DTOs `sealed`. Route pattern: `[Route("api/{portal}/{feature}")]`.
2. **CQRS Read/Write Split**:
   - **Writes / Commands**: EF Core via `MagizineDbContext` + `SaveChangesAsync(ct)`. Generate keys app-side with `Ulid.NewUlid().ToString()`.
   - **Reads / Queries**: Dapper via `DapperService` executing SQL Server stored procedures (`fn_get_*`). Paged SPs **must** return `TotalCount` as the first column and pass the entity PK name as `splitOn`.
3. **Database-First Rescaffolding Safety**:
   - Never hand-edit files inside `Magizine.DataBase/EFContext/` without keeping SQL migrations in sync — `Doc/Rescaffold.ps1` overwrites them.
   - Put hand-written EF behavior (like `HasQueryFilter(e => !e.IsDeleted)`) strictly in `Magizine.DataBase/MagizineDbContext.cs`.
   - 13 tables exist (`Tbl_AboutAndAppData` and `Tbl_ReaderBookmark` have no `IsDeleted` column; all other 11 tables use soft delete).
4. **Result Monad & Error Envelope Discipline**:
   - Services return `Result<T>`; controllers return `Ok(result)`. Never expose raw `Tbl*` entities.
   - **CRITICAL**: Never call the 1-argument `Result<T>.Error("Human message")` — that overload assigns `RespCode` and leaves `RespDesp = null`. Always pass both code and message: `Result<T>.Error(JsonResource.NotExist, "Article not found.")`.
   - Unexpected exceptions caught in services use `Result<T>.Error(ex, JsonResource.Fail, e => _logger.LogError(e, "..."))` so raw exception details never leak.
   - Do not throw `UnauthorizedAccessException` inside a `try { ... } catch (Exception)` block; either validate claims and return `Result<T>.Error(JsonResource.Unauthorized, ...)` or let `UnauthorizedAccessException` bubble to `GlobalExceptionHandler`.
5. **Serialization Parity**: Every API `Program.cs` must configure **both** `AddControllers().AddJsonOptions(...)` **and** `ConfigureHttpJsonOptions(...)` with `PropertyNamingPolicy = null` and `JsonStringEnumConverter` (required so `GlobalExceptionHandler` and `WriteAuthEnvelopeAsync` match controller responses).
6. **Composition Root (`FeatureManager.cs`)**: Register all DI services inside `FeatureManager.cs`, keeping `Program.cs` minimal. When logging inside `JwtBearerEvents`, resolve `ILoggerFactory` from `context.HttpContext.RequestServices` — never capture a disposed `using var startupLoggerFactory`.
7. **Editorial Staging Workflow**:
   - Authors write/edit/delete in `Tbl_RequestArticle` (`Draft`, `Submitted`, `Rejected`, `Approved`).
   - Admin review queue strictly hides `Draft` rows (`p_exclude_draft = true`).
   - `Approved` requests are locked from author edits/deletes; Admin approval atomically creates a `Published` `Tbl_Article` and links `Tbl_ArticlePhoto.ArticleId`.
   - Anonymous public pitches (`POST /api/public/requestarticle/submit`) land in `Tbl_RequestArticle` as `Submitted` under the system `letters-desk` author.
8. **Media Uploads**: Multipart endpoints require `[RequestSizeLimit(FileStorageExtensions.MaxMultipartRequestSizeBytes)]` and `[RequestFormLimits(MultipartBodyLengthLimit = FileStorageExtensions.MaxMultipartRequestSizeBytes)]`. Upload via `IFileStorageService`, track `newlySavedFiles`, and delete them in `catch` blocks if `SaveChangesAsync` fails.
9. **Security & Secrets**:
   - Passwords use `PasswordHasher` (**BCrypt** work factor 12, max 72 UTF-8 bytes). Never log or project `PasswordHash`.
   - Store `ConnectionStrings:DefaultConnection` and per-API `Jwt:Key` (32+ bytes) in `dotnet user-secrets` or environment variables — never commit credentials to `appsettings*.json`.
   - Preserve `MapInboundClaims = false` and `MagizineClaims` constants (`sub`, `jti`, `role`, `username`, `typ`).

## Known Caveats in Current Repo State

- `DapperService` currently uses `Microsoft.Data.SqlClient` only (PostgreSQL scripts exist in `Database_Scripts/` and `Doc/` but are not wired to Dapper).
- `PROJECT_DOCUMENTATION.md`, `README.md`, `skill.sh`, `structure.sh`, and `Doc/Project_Scope_And_Recent_Changes.md` lag behind recent Auth/Bookmark/Pitch commits; trust the C# source code as the source of truth.
- `MagizineAuthor.Api/Program.cs` and `MagizinePublic.Api/Program.cs` do not yet declare `public partial class Program { }` for `WebApplicationFactory` tests.
- When writing integration tests that replace `MagizineDbContext` with EF InMemory, also mock/replace `DapperService` so read endpoints do not hit live SQL Server.
