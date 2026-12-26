import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { once } from 'node:events';
import { totalmem } from 'node:os';
import { test } from 'node:test';
import { setTimeout as sleep } from 'node:timers/promises';
import { acquireLock, readFreeMemory, takeTurn } from './lock.mjs';

const newName = () => `masara-lock-test-${randomBytes(4).toString('hex')}`;

test('a second holder says once that it waits, and gets the lock when the first releases it', async () => {
  const name = newName();
  const release = await acquireLock(name);
  let waits = 0;
  let held = false;
  const second = acquireLock(name, { onWait: () => waits++ }).then((releaseSecond) => {
    held = true;
    return releaseSecond;
  });

  await sleep(1200);
  assert.equal(held, false);
  assert.equal(waits, 1);

  await release();
  const releaseSecond = await second;
  await releaseSecond();
});

test('a free lock is held at once, without a word about waiting', async () => {
  const release = await acquireLock(newName(), { onWait: () => assert.fail('It waited.') });
  await release();
});

test('the lock is free after the process that held it was killed', async () => {
  const name = newName();
  const holder = spawn(
    process.execPath,
    [
      ...['--input-type=module', '--eval'],
      `const { acquireLock } = await import(process.argv[1]);
       await acquireLock(process.argv[2]);
       console.log('held');`,
      ...[new URL('./lock.mjs', import.meta.url).href, name],
    ],
    { stdio: ['ignore', 'pipe', 'inherit'] },
  );
  await once(holder.stdout, 'data');
  await assert.rejects(acquireLock(name, { patienceMs: 0 }));

  holder.kill('SIGKILL');
  await once(holder, 'exit');
  const release = await acquireLock(name, { patienceMs: 5000 });
  await release();
});

test('the wait ends with an error when the holder does not let go', async () => {
  const name = newName();
  const release = await acquireLock(name);
  await assert.rejects(acquireLock(name, { patienceMs: 600 }), /still holds the lock/);
  await release();
});

/** A process that takes the turn `name`, tells what it says, and keeps the turn until it is killed, at the latest after `t`. */
function startRun(t, name, env = {}) {
  const child = spawn(
    process.execPath,
    [
      ...['--input-type=module', '--eval'],
      `const { takeTurn } = await import(process.argv[1]);
       await takeTurn({ name: process.argv[2], say: console.log, enough: 0 });
       console.log('started');
       setInterval(() => {}, 1000);`,
      ...[new URL('./lock.mjs', import.meta.url).href, name],
    ],
    { stdio: ['ignore', 'pipe', 'inherit'], env: { ...process.env, ...env } },
  );
  t.after(() => child.kill('SIGKILL'));
  child.printed = '';
  child.stdout.setEncoding('utf8').on('data', (chunk) => (child.printed += chunk));
  return child;
}

async function until(holds) {
  for (let i = 0; !holds(); i++) {
    assert.ok(i < 100, 'It did not happen within 10 seconds.');
    await sleep(100);
  }
}

test('two heavy runs take turns, and the second says that it waits', async (t) => {
  const name = newName();
  const first = startRun(t, name);
  await until(() => first.printed === 'started\n');
  const second = startRun(t, name);
  await until(() => second.printed.startsWith('Waiting for another heavy run'));
  await sleep(1200);
  assert.doesNotMatch(second.printed, /started/);

  first.kill('SIGKILL');
  await until(() => second.printed.endsWith('started\n'));
});

test('a run waits until enough memory is free, and says so once', async () => {
  const free = [1, 2, 3, 4].map((gigabytes) => gigabytes * 1024 ** 3);
  const said = [];
  const endTurn = await takeTurn({
    name: newName(),
    say: (text) => said.push(text),
    freeMemory: () => free.shift(),
    lookAgainMs: 1,
  });
  await endTurn();
  assert.deepEqual(said, ['Waiting until 3.0 GB of memory is free. Now it is 1.0 GB.']);
  assert.equal(free.length, 1);
});

test('a run that the holder of the turn starts does not wait for it', async (t) => {
  const name = newName();
  const endTurn = await takeTurn({ name, say: assert.fail, enough: 0 });
  const inner = startRun(t, name);
  await until(() => inner.printed === 'started\n');
  await endTurn();
});

test('a run waits when the holder that started it is gone', async (t) => {
  const name = newName();
  const gone = spawn(process.execPath, ['--version'], { stdio: 'ignore' });
  await once(gone, 'exit');
  const endTurn = await takeTurn({ name, say: assert.fail, enough: 0 });
  const other = startRun(t, name, { MASARA_TURN_HOLDER: String(gone.pid) });
  await until(() => other.printed.startsWith('Waiting for another heavy run'));
  await endTurn();
});

test('the free memory of this computer is more than nothing and less than all of it', () => {
  const free = readFreeMemory();
  assert.ok(free > 0 && free < totalmem(), `${free} bytes`);
});
