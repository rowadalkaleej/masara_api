# masara_api

Backend for the Special Education School Management Platform: a .NET 11 modular monolith (ASP.NET Core
minimal APIs, EF Core on PostgreSQL), one deployable host with one module per business area.

## Layout

```
src/
  Api/                      composition root: discovers modules, auth, OpenAPI, middleware
  SharedKernel/             Entity, Result/Error, domain event contracts
  BuildingBlocks/           CQRS pipeline, branch scope checks, domain events, outbox/inbox, audit, jobs,
                            email, file storage (no ASP.NET Core)
  BuildingBlocks.Web/       IModule, IEndpoint, module discovery, scoped permission authorization
  Modules/<Module>/
    <Module>.Contracts      the only public surface other modules may use
    <Module>.Domain         entities and domain events (depends on SharedKernel only)
    <Module>.Application    commands, queries, handlers, validators
    <Module>.Infrastructure IModule registration, DbContext, endpoints
tests/
  Architecture.Tests        module boundary and layering rules
  BuildingBlocks.UnitTests  decorators, authorization handlers, problem details, file storage
  Integration.Tests         boots the real host; handlers are tested here
  Modules/                  unit tests per module, for the modules that have any
```

Modules: **Identity** (`identity` schema), **Organization** (`organization`), **Configuration**
(`configuration`). The `shared` schema holds the outbox, inbox and audit log.

## Rules

- One DbContext and one schema per module, one database. Handlers use their module's DbContext directly.
- Cross-module reads go through `<Module>.Contracts`; cross-module writes go through integration events on the outbox.
- Only `*.Contracts` types are public. `Architecture.Tests` enforces the boundaries.
- New module: add its four projects, reference them from `Api.csproj` and `Architecture.Tests.csproj`,
  load it in `Program.cs`, and add its schema to `ModuleDependencyOrder`.

## Commands

```
docker compose up -d                  # PostgreSQL on :5432, Mailpit on :1025 (UI :8025)
dotnet tool restore                   # dotnet-ef
dotnet build Masara.slnx
dotnet test Masara.slnx               # needs Docker (Testcontainers), or MASARA_TEST_CONNECTION
node scripts/test-parts/run.mjs       # the integration tests in parallel parts; waits for its turn
dotnet user-secrets set "JwtSettings:Key" "<a long random value>" --project src/Api
dotnet user-secrets set "MASARA_SEED_ADMIN_EMAIL" "admin@masara.local" --project src/Api
dotnet user-secrets set "MASARA_SEED_ADMIN_PASSWORD" "<8+ chars, upper, lower, digit, symbol>" --project src/Api
dotnet user-secrets set "MASARA_SEED_DEMO_PASSWORD" "<8+ chars, upper, lower, digit, symbol>" --project src/Api  # optional
dotnet run --project src/Api          # migrates and seeds the platform administrator on start-up in Development
```

In Development the company, three demo branches (RUH, JED, DMM) and, when `MASARA_SEED_DEMO_PASSWORD` is set,
the BRD demo users (`ahmed@`, `sara@`, `mohamed@demo.masara.local`) and a special education Supervisor of RUH who is
not from the BRD (`hessa@demo.masara.local`) are seeded too.

The administrator is created once (an existing account with that email is left alone). Production refuses to
start without both `MASARA_SEED_ADMIN_*` values; elsewhere seeding is skipped with a warning.
