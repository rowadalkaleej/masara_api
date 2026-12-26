# masara_api

The docs, glossaries and issues of this API live in the sibling repository `../masara_docs` (GitHub:
`rowadalkaleej/masara_docs`).

- **Starting a ticket or a fix, or merging:** "Starting work" and "Merging" in `../masara_docs/docs/agents/issue-tracker.md`.
- **In a new worktree:** run `dotnet build Masara.slnx` before the tests. A run that prints neither "Passed!" nor "Failed!"
  has tested nothing.
- **Changing a module:** read `../masara_docs/api/modules/<module>.md` and the glossary that
  `../masara_docs/GLOSSARY-MAP.md` names for it. Names in code use the glossary's words.
- **Adding an endpoint, error code, permission, migration or module:** `../masara_docs/api/README.md` has the rules on one
  page and says which doc covers what.
- **A change in behaviour** also updates the module's doc, on a branch of `masara_docs`.
- **Running tests:** in `tests/Integration.Tests`, run the classes that the change can affect
  (`--filter "FullyQualifiedName~<Class>"`). CI runs all of it on the pull request, in about 10 minutes. Run all of it
  here only for a change in `scripts/test-parts/` or `TestDatabases.cs`, because CI does not show how they work on your own
  computer: `node scripts/test-parts/run.mjs`, which waits for its turn. On a computer that other sessions use too, a plain
  `dotnet test` of the whole project has taken hours and has brought Docker down.
- **For every change**, also run the tests that a change in any module can break: they keep a list that it may have to
  extend, such as the routes and the catalog columns, or read the whole database. They take about half a minute after the build:
  `dotnet test tests/Integration.Tests --filter "Category=Lists"`.
- **Reviewing:** `CODING_STANDARDS.md`.

## Agent skills

- Issue tracker: `../masara_docs/docs/agents/issue-tracker.md`. Pass `--repo rowadalkaleej/masara_docs` to `gh issue`, and
  write issue references in commits and pull requests as `rowadalkaleej/masara_docs#<n>`.
- Domain docs: `../masara_docs/docs/agents/domain.md`.
