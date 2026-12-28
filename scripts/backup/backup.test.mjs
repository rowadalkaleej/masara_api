import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import {
  chmodSync,
  existsSync,
  mkdirSync,
  mkdtempSync,
  readFileSync,
  readdirSync,
  rmSync,
  writeFileSync,
} from 'node:fs';
import { tmpdir } from 'node:os';
import { delimiter, join } from 'node:path';
import { afterEach, beforeEach, test } from 'node:test';
import { fileURLToPath } from 'node:url';

const here = (path) => fileURLToPath(new URL(path, import.meta.url));

let root, files, backups, tools;

beforeEach(() => {
  root = mkdtempSync(join(tmpdir(), 'masara-backup-'));
  [files, backups, tools] = ['files', 'backups', 'tools'].map((name) => join(root, name));
  for (const folder of [files, backups, tools]) mkdirSync(folder);
  // In place of the PostgreSQL tools: a "database" is a file, and none is needed for what is tested here.
  tool('pg_dump', 'for a in "$@"; do case "$a" in --file=*) printf dumped > "${a#--file=}" ;; esac; done');
  tool('pg_restore', 'cp "${@: -1}" "$FAKE_DATABASE"');
  tool('psql', 'if [[ -e "$FAKE_DATABASE" ]]; then echo 7; else echo 0; fi');
});

afterEach(() => rmSync(root, { recursive: true, force: true }));

function tool(name, body) {
  writeFileSync(join(tools, name), `#!/usr/bin/env bash\nset -euo pipefail\n${body}\n`);
  chmodSync(join(tools, name), 0o755);
}

const database = () => join(root, 'database');

function run(script, ...args) {
  const { status, stdout, stderr } = spawnSync('bash', [here(script), ...args], {
    encoding: 'utf8',
    env: {
      ...process.env,
      PATH: tools + delimiter + process.env.PATH,
      PGDATABASE: 'masara',
      PGPASSWORD: 'a-secret',
      FAKE_DATABASE: database(),
    },
  });
  assert.doesNotMatch(stdout + stderr, /a-secret/);
  return { status, said: stdout + stderr };
}

const backUp = () => run('backup.sh', files, backups);

/** The name of a backup that was made so long ago, to the second. */
const madeAgo = (days, minutes = 0) => {
  const at = new Date(Date.now() - (days * 1440 + minutes) * 60_000).toISOString();
  return `masara-${at.slice(0, 19).replace(/[-:]/g, '')}Z`;
};

function oldBackup(name) {
  mkdirSync(join(backups, name));
  for (const file of ['database.dump', 'files.tar']) writeFileSync(join(backups, name, file), 'old');
  return name;
}

const made = (before = []) => readdirSync(backups).filter((name) => !before.includes(name));

test('each run deletes the backups that would reach 90 days before the next one, and nothing else', () => {
  const kept = [oldBackup(madeAgo(89, -5)), oldBackup(madeAgo(1)), oldBackup('of-somebody-else-20200101')];
  oldBackup(madeAgo(89, 1));
  oldBackup(madeAgo(400));
  // What a run left that was killed holds data too, and nobody can use it.
  oldBackup(`${madeAgo(1, 1)}.partial`);

  assert.equal(backUp().status, 0);

  assert.equal(made(kept).length, 1);
  for (const name of kept) assert.ok(existsSync(join(backups, name)), name);
});

test('the scripts and the API count the same days', () => {
  const days = (path, pattern) => Number(pattern.exec(readFileSync(here(path), 'utf8'))?.[1]);
  assert.equal(days('common.sh', /^readonly BACKUP_DAYS=(\d+)$/m), 90);
  assert.equal(
    days('../../src/Modules/Students/Students.Domain/Erasure/KeptUntil.cs', /const int BackupDays = (\d+);/),
    90,
  );
});

test('a dump that fails leaves no half backup, and the old ones go all the same', () => {
  tool('pg_dump', 'echo "no connection" >&2; exit 1');
  oldBackup(madeAgo(90));

  assert.notEqual(backUp().status, 0);

  assert.deepEqual(made(), []);
});

test('a backup holds the database and the files, but none that came after the dump', () => {
  mkdirSync(join(files, '2026', '12'), { recursive: true });
  writeFileSync(join(files, '2026', '12', 'a photo.png'), 'photo');
  // Nothing in the dump leads to this one, so nothing could delete it after a restore.
  tool('pg_dump', `sleep 0.05; printf late > "${files}/late.png"; for a in "$@"; do case "$a" in --file=*) printf dumped > "\${a#--file=}" ;; esac; done`);

  assert.equal(backUp().status, 0);
  const [name] = made();
  assert.match(name, /^masara-\d{8}T\d{6}Z$/);
  assert.deepEqual(readdirSync(join(backups, name)).sort(), ['database.dump', 'files.tar']);

  const restored = join(root, 'restored');
  const { status, said } = run('restore.sh', join(backups, name), restored);
  assert.equal(status, 0, said);
  assert.equal(readFileSync(database(), 'utf8'), 'dumped');
  assert.equal(readFileSync(join(restored, '2026', '12', 'a photo.png'), 'utf8'), 'photo');
  assert.ok(!existsSync(join(restored, 'late.png')));
});

test('a daily run at any hour leaves no backup that is 90 days old', () => {
  // The run of a day ago kept the first one, by a minute. This run is its last chance.
  const almost = madeAgo(90, -1);
  oldBackup(almost);
  assert.equal(backUp().status, 0);
  assert.ok(!existsSync(join(backups, almost)));
});

test('a file or a folder that cannot be read fails the run, and no backup is made', () => {
  const real = spawnSync('bash', ['-c', 'command -v find'], { encoding: 'utf8' }).stdout.trim();
  const whileListing = (then) =>
    tool('find', `"${real}" "$@"; for a in "$@"; do if [[ "$a" == -printf ]]; then ${then}; fi; done`);

  // It was there when the files were listed.
  whileListing("printf 'gone.png\\0'");
  assert.notEqual(backUp().status, 0);
  whileListing('exit 1');
  assert.notEqual(backUp().status, 0);

  assert.deepEqual(made(), []);
});

test('two runs at once do not take each other for a run that was killed', () => {
  tool('pg_dump', `bash "${here('backup.sh')}" "${files}" "${backups}" 2>&1 || true; for a in "$@"; do case "$a" in --file=*) printf dumped > "\${a#--file=}" ;; esac; done`);
  const { status, said } = backUp();
  assert.equal(status, 0, said);
  assert.match(said, /Another backup/);
  assert.equal(made().length, 1);
});

test('the erasure ledger is never part of a backup', () => {
  mkdirSync(join(files, 'data', 'erasure-ledger'), { recursive: true });

  const { status, said } = backUp();

  assert.notEqual(status, 0);
  assert.match(said, /erasure ledger/);
  assert.deepEqual(made(), []);
});

test('a backup that should be gone is not restored', () => {
  const { status, said } = run('restore.sh', join(backups, oldBackup(madeAgo(89, 1))), join(root, 'restored'));

  assert.notEqual(status, 0);
  assert.match(said, /89 days old or older/);
  assert.ok(!existsSync(database()));
});

test('a restore overwrites neither a database nor files', () => {
  assert.equal(backUp().status, 0);
  const backup = join(backups, made()[0]);

  writeFileSync(join(files, 'here.png'), 'x');
  assert.match(run('restore.sh', backup, files).said, /not empty/);
  assert.ok(!existsSync(database()));

  writeFileSync(database(), 'in use');
  const { status, said } = run('restore.sh', backup, join(root, 'restored'));
  assert.notEqual(status, 0);
  assert.match(said, /not empty/);
  assert.equal(readFileSync(database(), 'utf8'), 'in use');
});

test('a restore that fails leaves no files without their database', () => {
  writeFileSync(join(files, 'a.png'), 'x');
  assert.equal(backUp().status, 0);
  tool('pg_restore', 'exit 1');
  const restored = join(root, 'restored');

  assert.notEqual(run('restore.sh', join(backups, made()[0]), restored).status, 0);

  assert.deepEqual(readdirSync(restored), []);
});
