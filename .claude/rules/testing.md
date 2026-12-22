---
paths:
  - "backend/Tests/**/*.cs"
---

# Testing rules

- Integration tests host the real Api with `TimeOpsApiFactory` (`WebApplicationFactory<Program>`) over a real
  database and go through HTTP. The provider is configuration only, so the same tests run on both (CI matrix).
  Sources, last one wins:
  1. `appsettings.test.json` (committed): `Test:Database:Provider` = `sqlite` (default) | `postgres`;
     `Test:Database:PostgresServer` = server connection string, only read for `postgres`.
  2. `appsettings.test.local.json` (optional, gitignored): personal overrides, e.g. `{ "Test": { "Database":
     { "Provider": "postgres" } } }`. Delete it to go back to the committed defaults.
  3. Environment variables `TIMEOPS_TEST_DB_PROVIDER` / `TIMEOPS_TEST_POSTGRES` (CI matrix).
  SQLite: a temp file per factory. Postgres: a unique `timeops_test_<guid>` database per factory, dropped on dispose.
- The test Api reads **no** `appsettings*.json` of the Api (a developer's git-ignored `appsettings.json` would make a test
  pass only on that machine): every setting a test needs is set by the factory (`UseSetting`) or by the test's own factory
  (MCP: `McpTests.ConfiguredMcpApiFactory`). Guarded by `Conventions/TestSettingsTests`.
- Run: `cd backend && dotnet test --solution TimeOps.slnx` (xunit v3 on Microsoft.Testing.Platform, enabled in
  `global.json`). Postgres: prefix with `TIMEOPS_TEST_DB_PROVIDER=postgres`. Before a change is done: SQLite, and
  Postgres too when the schema or queries change (`verify-change`); a release runs both, and so does CI on every pull request.
- Code coverage: Microsoft.Testing.Extensions.CodeCoverage in every test project, settings in
  `backend/coverage.settings.xml`; commands in `AGENTS.md` "Commands".
- Assert responses with `ApiAssert.Success<T>` / `ApiAssert.Error(response, status, XxxErrors.Codes.Y)`: they also
  check the envelope and the W3C `traceId`. Compare error codes with the catalog constants, never string literals.
- **Unit or integration:** a test that calls one entity, function or options class of Domains / Application directly, with no
  Api, repository or database, goes to `Tests/TimeOps.UnitTests` (references Application only, never Infra or the Api), in
  `Features/{Feature}/` named like `TimeOps.Application/Features/{Feature}`. Entity guards behind a validator are tested
  there, because no request can reach them. Everything through the Api stays an integration test; engine logic stays in
  its engine's test project (`TimeOps.Provisioning.Tests`, ...).
- **Own tenant per test**: feature tests start with
  `var ws = await TestWorkspace.CreateAsync(api);` and scope every call to it (`ws.Url(ServerEndpoints.Group)`).
  Never rely on the Default workspace or on data created by another test. This is what lets tests share a factory
  and a database safely.
- **Fixtures:** a feature's tests share one factory (`IClassFixture<TimeOpsApiFactory>` or a feature subclass).
  When startup time starts to dominate, move a feature to one xunit collection with one factory
  (`[CollectionDefinition] … ICollectionFixture<XxxApiFactory>`): tests inside a collection run sequentially and
  share the host; different collections still run in parallel, each with its own database. Never disable
  parallelization for the whole assembly.
- **Signed in by default:** the Api requires a session. Feature tests get a client with
  `await api.CreateSignedInClientAsync()` (the first call completes first-run setup as `TimeOpsApiFactory.AdminEmail`;
  `TestWorkspace.CreateAsync` uses it). Tests of setup itself ("no user exists yet") use a factory of their own and
  never call the helper. Anonymous behaviour is tested with a plain `api.CreateClient()`.
- **Known global state** (e.g. "delete the last workspace") needs a factory of its own:
  `await using var api = new TimeOpsApiFactory();`.
- **Fakes for external systems:** a feature factory overrides `ConfigureTestServices` (runs after the Api's
  registrations, so `services.Replace(...)` wins), or one test uses
  `await using var api = TimeOpsApiFactory.WithServices(s => s.Replace(ServiceDescriptor.Scoped<IX, FakeX>()));`.
  Fakes live in `Infrastructure/Fakes/`.
- Do not: set process-wide environment variables in a factory, call `services.BuildServiceProvider()` while
  configuring, drop or seed the database inside `ConfigureServices`, or keep static mutable configuration.
- `Conventions/ErrorCatalogTests` guards the error contract (UPPER_SNAKE_CASE, feature prefix, unique codes).
- One folder per feature under `backend/Tests/TimeOps.IntegrationTests/FeatureTests/{Feature}Test/`.
- **Security tests carry `[Trait(TestTraits.Category, TestTraits.Security)]`**, engine tests included: on the class when all of
  it is about security, otherwise on the single test. What counts: signing in, rights and workspace isolation, secrets
  that must not be stored, returned or logged, host keys, hostile input (injection, paths, links, size limits). Run them alone
  with `dotnet test --solution TimeOps.slnx --filter-trait "Category=Security"`.
- **Where they go:** what protects the whole installation (security rules, two-factor, origin check, workspace access, master
  key) in `FeatureTests/SecurityTest/{Area}/`; the security of one feature next to that feature's other tests. An engine test
  project links `TimeOps.Security.Tests/TestTraits.cs`. **What to try:** `secure-coding.md` "Tests: think like the attacker".
- Test names: `Action_Condition_ExpectedResult` (e.g. `Create_WithTakenSlug_ReturnsConflict`).
- Cover the success path and every error result a service or endpoint can return.
- External systems are faked behind their ports (`IRemoteShell`, `IImageBuilder`, `IGitSourceProvider`, ...) or a
  local stub HTTP server. Tests never call real servers, GitHub or registries.
- Control time with a fake `TimeProvider`, never `Thread.Sleep`/`Task.Delay` for timing assertions.
