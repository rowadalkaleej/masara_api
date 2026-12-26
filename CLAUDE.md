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
- **Running tests:** `tests/Integration.Tests` is slow as a whole. Filter by class while working
  (`--filter "FullyQualifiedName~<Class>"`), and run all of it once at the end.
- **Reviewing:** `CODING_STANDARDS.md`.

## Agent skills

- Issue tracker: `../masara_docs/docs/agents/issue-tracker.md`. Pass `--repo rowadalkaleej/masara_docs` to `gh issue`, and
  write issue references in commits and pull requests as `rowadalkaleej/masara_docs#<n>`.
- Domain docs: `../masara_docs/docs/agents/domain.md`.
