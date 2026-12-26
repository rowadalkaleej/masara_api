import { once } from 'node:events';
import { join } from 'node:path';
import { createInterface } from 'node:readline';
import { start } from './processes.mjs';

/**
 * Starts tests/Integration.Tests/TestDatabases.cs, which makes `count` databases called `name`_1 and so on, and removes them
 * once this process ends, however it ends. It also ends the processes it was told of, and removes `folder`. `lost` is called
 * when it ends before its time.
 */
export function openDatabases({ program, count, name, folder, lost }) {
  // The starter ends at once, so that a tool which ends this process with all its descendants does not reach the program.
  // Node closes the standard input of a child that ended, so the pipes are the starter's descriptors 3 and 4.
  const starter = start(
    process.execPath,
    [join(import.meta.dirname, 'start-databases.mjs'), program, String(count), name, folder],
    { detached: true, stdio: ['ignore', 'ignore', 'ignore', 'pipe', 'pipe'] },
  );
  const [, , , input, output] = starter.stdio;
  // It may be gone, which `lost` tells.
  input.on('error', () => {});

  const messages = [];
  let ready;
  let closing = false;
  const opened = new Promise((resolve, reject) => {
    ready = { resolve, reject };
  });
  opened.catch(() => {});
  createInterface({ input: output }).on('line', (line) => {
    // Its libraries may print lines of their own.
    if (!line.startsWith('{')) return;
    const message = JSON.parse(line);
    messages.push(message);
    if (message.connections) ready.resolve(message.connections);
    else ready.reject(new Error(message.problems.join('\n')));
  });
  const closed = once(output, 'close').then(() => {
    const error = new Error('The process that keeps the databases ended.');
    ready.reject(error);
    if (!closing) lost(error);
  });
  starter.on('error', (error) => ready.reject(error));

  return {
    /** The connection string of each database, once they are there. */
    opened,

    /** Tells of a process of a part right after its start. */
    watch(child) {
      if (!child.pid) return;
      input.write(`started ${child.pid}\n`);
      child.on('exit', () => input.write(`ended ${child.pid}\n`));
    },

    /** Ends the parts, removes everything, and answers with what could not be removed. */
    async close() {
      closing = true;
      input.end();
      await closed;
      return messages.at(-1)?.problems ?? ['The databases may still be there.'];
    },
  };
}
