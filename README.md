# masara_api

Backend for the Special Education School Management Platform: a .NET 11 modular monolith (ASP.NET Core
minimal APIs, EF Core on PostgreSQL), one deployable host with one module per business area.

## Layout

```
src/
  Api/                      composition root: discovers modules, auth, OpenAPI, middleware
  SharedKernel/             Entity, Result/Error, domain event contracts
  BuildingBlocks/           CQRS pipeline, domain events, outbox/inbox, audit, jobs (no ASP.NET Core)
  BuildingBlocks.Web/       IModule, IEndpoint, module discovery, permission authorization
  Modules/<Module>/
    <Module>.Contracts      the only public surface other modules may use
    <Module>.Domain         entities and domain events (depends on SharedKernel only)
    <Module>.Application    commands, queries, handlers, validators
    <Module>.Infrastructure IModule registration, DbContext, endpoints
tests/
  Architecture.Tests        module boundary and layering rules
  Integration.Tests         boots the real host
  Modules/<Module>.{UnitTests,Application.Tests,Infrastructure.Tests}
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
dotnet build Masara.slnx
dotnet test Masara.slnx
dotnet user-secrets set "JwtSettings:Key" "<a long random value>" --project src/Api
dotnet run --project src/Api
```
