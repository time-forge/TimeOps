# Contributing to TimeOps

Thank you for helping. TimeOps is in development, so bug reports and feedback are as useful as code. Please use
English in issues, pull requests, code and documentation. Everyone who takes part follows the
[code of conduct](CODE_OF_CONDUCT.md); who decides what is in [GOVERNANCE.md](GOVERNANCE.md).

## Security problems

**Do not open a public issue or pull request for a security problem.** Report it privately as described in
[SECURITY.md](SECURITY.md).

## Report a bug or suggest a feature

Open an [issue](https://github.com/time-forge/TimeOps/issues). Search the existing ones first.

For a bug, include:

- the TimeOps version or commit, and how it runs (container image, Kubernetes, from source);
- the steps to reproduce it, what you expected and what happened;
- the error message or the log lines that matter.

For a feature, describe the problem you want to solve before the solution. The [roadmap](docs/roadmap.md) shows what
is already planned.

Remove passwords, keys, tokens and server addresses from logs and screenshots before you post them.

## Contribute code

1. **Open an issue first** for a new feature, a database change, a new dependency or a change to existing behaviour,
   so we can agree on the approach. Small fixes and documentation can go straight to a pull request.
2. Fork the repository and create a branch from `main`.
3. Set up your machine: [developer guide, "Setup"](docs/developer-guide/setup.md).
4. Make the change, with tests.
5. Run the checks below.
6. Open a pull request against `main`. Say what changes and why, link the issue, and add screenshots for UI changes.

A maintainer reviews every pull request. CI runs on every pull request (tests, lint, secret scan, dependency audit); a
pull request that changes only docs starts no run.

## Requirements for a change

- **One topic per pull request**, with as little impact on existing code as possible.
- **Tests first.** A bug fix or a new behaviour comes with an automated test that fails without the change. Not needed
  for documentation, configuration or purely visual changes.
- **Coding standard.** Follow the [conventions](docs/developer-guide/conventions.md) and keep to the
  [architecture](docs/developer-guide/architecture.md).
- **Security.** Read [Secure coding](docs/developer-guide/secure-coding.md) before writing code that takes a value from
  outside. Never log or commit secrets.
- **Database changes** need a migration for both SQLite and PostgreSQL: [Database](docs/developer-guide/conventions.md#database).
- **Documentation.** Update the [user guide](docs/user-guide/README.md) when something changes for users.
- **Commit messages** are short and start with a type: `feat:`, `fix:`, `docs:`, `refactor:`, `test:`, `style:`.

You may use AI tools. You are responsible for what you submit: understand it, and test it yourself.

## Checks

Backend:

```bash
cd backend
dotnet test --solution TimeOps.slnx                                       # SQLite
TIMEOPS_TEST_DB_PROVIDER=postgres dotnet test --solution TimeOps.slnx     # PostgreSQL: when the schema or queries change
```

Frontend:

```bash
cd frontend
pnpm lint && pnpm typecheck && pnpm test && pnpm build
```

More: [Testing](docs/developer-guide/testing.md).

## License

TimeOps is licensed under the [Apache License 2.0](LICENSE). Unless you state otherwise, a contribution you submit is
licensed under the same terms (section 5 of the license).
