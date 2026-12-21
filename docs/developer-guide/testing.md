# Testing

A bug fix or a new behaviour starts with a test that fails; then write the code that makes it pass. A test that passes at
once proves nothing yet: break the code on purpose and watch it fail.

## Run the tests

Backend:

```bash
cd backend
dotnet test --solution TimeOps.slnx                                       # SQLite
TIMEOPS_TEST_DB_PROVIDER=postgres dotnet test --solution TimeOps.slnx     # the same tests on PostgreSQL
dotnet test --solution TimeOps.slnx --filter-trait "Category=Security"    # only the security tests
```

Run PostgreSQL too when the schema or a query changes. It needs a PostgreSQL server: set its connection string in
`TIMEOPS_TEST_POSTGRES`, for example `Host=localhost;Port=5432;Username=postgres;Password=postgres`. Tests create their own
databases and drop them. They use their own master key and do not read your local settings.

Frontend:

```bash
cd frontend
pnpm lint && pnpm typecheck && pnpm test && pnpm build
```

## Where a test goes

| Tests | Project |
|---|---|
| Anything through the Api, a repository or the database | `Tests/TimeOps.IntegrationTests`, one folder per feature in `FeatureTests/` |
| One entity, function or options class, without Api or database | `Tests/TimeOps.UnitTests` |
| An engine or a `Core/` library | Its own project, such as `Tests/TimeOps.Docker.Tests` |
| Frontend | Next to the file: `two-factor.ts` → `two-factor.test.ts`; in `src/routes/` the name starts with `-` |

## Backend tests

- Integration tests run the real Api over HTTP with `TimeOpsApiFactory`. Get a signed-in client from
  `api.CreateSignedInClientAsync()`.
- Every test creates its own workspace with `TestWorkspace.CreateAsync(api)` and never relies on data of another test.
- Check answers with `ApiAssert.Success<T>` and `ApiAssert.Error`, and error codes with the constants of the catalog.
- Cover the success and every error the endpoint can return.
- Servers, clusters, Git hosts and registries are replaced by fakes; tests never call real ones.
- Control time with a fake `TimeProvider`, never with `Task.Delay`.
- Names say what happens: `Create_WithTakenSlug_ReturnsConflict`.
- Security tests carry `[Trait(TestTraits.Category, TestTraits.Security)]`. What to try:
  [Secure coding](secure-coding.md#test-like-an-attacker).

## Frontend tests

Vitest and Testing Library. Fake the service method (`vi.spyOn(authService, "login")`), not the hook or the component. Find
elements as a user does: by label, role or text.

## Code coverage

An HTML report in `backend/coverage-report/index.html` (EF Core migrations and test projects are not counted):

```bash
cd backend
dotnet tool restore && rm -rf TestResults
dotnet test --solution TimeOps.slnx -- --coverage --coverage-output-format cobertura --coverage-settings "$PWD/coverage.settings.xml"
dotnet reportgenerator -reports:"TestResults/*.cobertura.xml" -targetdir:coverage-report -reporttypes:"Html;TextSummary"
```
