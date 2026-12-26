// The work is done by a script in masara_docs, which all three repositories share. A clone without it needs nothing.
import { existsSync } from 'node:fs';
import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const docs = resolve(import.meta.dirname, '../../../masara_docs');
const script = resolve(docs, 'scripts/session-start.mjs');
if (existsSync(script)) {
  await import(pathToFileURL(script).href);
} else if (existsSync(docs)) {
  console.log(
    `${docs} is too old to keep itself current. Pull it, or read the docs with \`git -C "${docs}" show origin/main:<path>\` after a fetch.`,
  );
}
