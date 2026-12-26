// Locks between processes. This file is the same in masara_api (scripts/test-parts/) and masara_web (scripts/e2e-stack/),
// so that the heavy runs of both take turns: change both.
import { readFileSync, statSync, unlinkSync } from 'node:fs';
import { connect, createServer } from 'node:net';
import { freemem } from 'node:os';
import { setTimeout as sleep } from 'node:timers/promises';

const WINDOWS = process.platform === 'win32';
const GB = 1024 ** 3;

/** The one lock for all heavy runs on the computer. */
const TURN = 'masara-heavy-run';
/** In the environment of what a run starts: the id of the process that has the turn. */
const TURN_HOLDER = 'MASARA_TURN_HOLDER';

/**
 * Waits until no other heavy run is going on this computer, in any session, and until `enough` bytes of memory are free.
 * It says what it waits for, and does not give up. Answers with a function that ends the turn, which also ends with the
 * process. A run that is started by the holder of the turn, as by a test of the runs, is part of that turn.
 */
export async function takeTurn({
  say,
  name = TURN,
  enough = 3 * GB,
  freeMemory = readFreeMemory,
  lookAgainMs = 5000,
}) {
  if (isPartOfATurn()) return async () => {};

  const release = await acquireLock(name, {
    patienceMs: Infinity,
    onWait: () =>
      say('Waiting for another heavy run on this computer: the tests of masara_api or masara_web.'),
  });
  let free = freeMemory();
  if (free < enough) {
    say(`Waiting until ${inGB(enough)} of memory is free. Now it is ${inGB(free)}.`);
    while (free < enough) {
      await sleep(lookAgainMs);
      free = freeMemory();
    }
  }
  process.env[TURN_HOLDER] = String(process.pid);
  return async () => {
    delete process.env[TURN_HOLDER];
    await release();
  };
}

function isPartOfATurn() {
  const holder = Number(process.env[TURN_HOLDER]);
  if (!holder || holder === process.pid) return false;
  try {
    return process.kill(holder, 0);
  } catch {
    return false;
  }
}

const inGB = (bytes) => `${(bytes / GB).toFixed(1)} GB`;

/** On Linux, `MemAvailable` counts what the system gives back when a program needs it. */
export function readFreeMemory() {
  if (process.platform !== 'linux') return freemem();
  return (
    1024 * Number(/^MemAvailable:\s+(\d+) kB$/m.exec(readFileSync('/proc/meminfo', 'utf8'))[1])
  );
}

/**
 * Waits until no other process holds the lock `name`, and answers with a function that releases it. The holder listens on
 * a named pipe or a socket, which the system closes when the holder ends, however it ends. The socket
 * is not in `tmpdir()`, which can differ between sessions.
 */
export async function acquireLock(name, { patienceMs = 15 * 60_000, onWait = () => {} } = {}) {
  const deadline = Date.now() + patienceMs;
  let waiting = false;
  for (;;) {
    const release = await tryLock(name);
    if (release) return release;
    if (Date.now() >= deadline) {
      const minutes = patienceMs / 60_000;
      throw new Error(
        `Another run still holds the lock ${name} after ${minutes} minutes. End it first.`,
      );
    }
    if (!waiting) onWait();
    waiting = true;
    await sleep(500);
  }
}

/** Takes the lock only if it is free now, and otherwise answers with nothing. */
export async function tryLock(name) {
  const path = WINDOWS ? `\\\\.\\pipe\\${name}` : `/tmp/${name}.sock`;
  for (;;) {
    const release = await listen(path);
    if (release || WINDOWS || !(await removeStale(path))) return release;
  }
}

/** Answers with nothing when another process listens there, or left its socket. */
function listen(path) {
  const server = createServer((socket) => socket.destroy());
  return new Promise((resolve, reject) => {
    server.on('error', (error) => (error.code === 'EADDRINUSE' ? resolve() : reject(error)));
    server.listen(path, () => resolve(() => new Promise((closed) => server.close(closed))));
  });
}

/** The file of a Unix socket outlives a holder that was killed. Then nobody accepts a connection. */
async function removeStale(path) {
  const before = identity(path);
  const refused = await new Promise((resolve) => {
    const socket = connect(path, () => {
      socket.destroy();
      resolve(false);
    });
    socket.on('error', (error) => resolve(error.code === 'ECONNREFUSED'));
  });
  // Another waiting process may have replaced the file by its own socket in the meantime.
  if (!refused || before === undefined || identity(path) !== before) return false;
  unlinkSync(path);
  return true;
}

function identity(path) {
  const file = statSync(path, { bigint: true, throwIfNoEntry: false });
  return file && `${file.ino} ${file.ctimeNs}`;
}
