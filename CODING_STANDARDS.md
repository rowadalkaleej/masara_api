# Coding standards

For reviewing a change. The rules live in `../masara_docs/api/`; `tests/Architecture.Tests` already enforces those in
`architecture-rules.md`.

Every change:

- `README.md`, "The rules, on one page"
- `../masara_docs/reviewing.md`, "Claims"
- `modules/<module>.md` of each module it touches: the doc and the code must agree
- the glossary of that module, named by `../masara_docs/GLOSSARY-MAP.md`, with the words it says to avoid

When the change has:

| It has | Read |
| --- | --- |
| an endpoint, an error code or a list | `api-conventions.md` |
| a permission, a branch-scoped request or sign-in | `security-and-authorization.md` |
| an entity, a query, a constraint or a migration | `data-and-persistence.md`, `auditing.md` |
| a handler, an event or a background job | `building-blocks.md` |
| a call to another module, or a new project | `module-anatomy.md`, `solution-structure.md` |
| tests, or behaviour without one | `testing.md` |
| a lock | `data-and-persistence.md`, "Refusing overlapping periods"; `../masara_docs/reviewing.md`, "Locks" |
| sign-in, sign-out, a session or a token | `../masara_docs/reviewing.md` |
