// The work is done by a script in masara_docs, which all three repositories share. A clone without it needs nothing.
// This file is the same in masara_api and masara_web. The tests are in masara_web.
import { execFileSync } from 'node:child_process';
import { existsSync } from 'node:fs';
import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

/** The docs beside the main folder of this repository, wherever the worktree of this session is. */
function findDocs() {
  try {
    const common = execFileSync(
      'git',
      ['rev-parse', '--path-format=absolute', '--git-common-dir'],
      { cwd: import.meta.dirname, encoding: 'utf8', stdio: 'pipe', windowsHide: true },
    );
    return resolve(common.trim(), '../../masara_docs');
  } catch {
    return undefined;
  }
}

const docs = findDocs();
const script = docs && resolve(docs, 'scripts/session-start.mjs');
if (script && existsSync(script)) {
  await import(pathToFileURL(script).href);
} else if (docs && existsSync(docs)) {
  console.log(
    `${docs} is too old to keep itself current. Pull it, or read the docs with \`git -C "${docs}" show origin/main:<path>\` after a fetch.`,
  );
}
