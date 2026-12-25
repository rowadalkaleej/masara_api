# Coding standards

For reviewing a change. The rules live in `../masara_docs/api/`; `tests/Architecture.Tests` already enforces those in
`architecture-rules.md`.

Every change:

- `README.md`, "The rules, on one page"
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

## Sign-in, sign-out, sessions and tokens

Follow the change through the whole request, starting with the middleware in `src/Api`: it runs before the endpoint, also for
an anonymous one, and can refuse the request first. Then follow it into `masara_web`. Each of these has an answer:

- the access token has expired, as after a laptop wakes from sleep
- the user has lost the branch that `X-Branch-Id` names
- a second tab is open: the tabs share the refresh cookie
- somebody else signs in next on the same browser, while an answer to the first person is still on its way

## Claims

Where the issue or the pull request says that something is not affected, it also says how that was checked. Without that,
check it or report it.
