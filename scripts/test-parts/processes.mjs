import { spawn } from 'node:child_process';

const WINDOWS = process.platform === 'win32';

/**
 * Starts a process with a console (Windows) or session of its own, so that Ctrl+C reaches only the runner, which ends the
 * others in order.
 */
export const start = (command, args, options) =>
  spawn(command, args, { windowsHide: true, detached: !WINDOWS, ...options });

/** Runs a command to its end, and answers with what it printed. Fails with that when the command fails. */
export function output(command, args, options) {
  return new Promise((resolve, reject) => {
    const child = spawn(command, args, {
      stdio: ['ignore', 'pipe', 'pipe'],
      windowsHide: true,
      ...options,
    });
    let out = '';
    let err = '';
    child.stdout.setEncoding('utf8').on('data', (chunk) => (out += chunk));
    child.stderr.setEncoding('utf8').on('data', (chunk) => (err += chunk));
    child.on('error', reject);
    child.on('close', (code) => {
      if (code === 0) resolve(out);
      else
        reject(new Error(`${command} ${args.slice(0, 2).join(' ')} failed.\n${out}${err}`.trim()));
    });
  });
}
