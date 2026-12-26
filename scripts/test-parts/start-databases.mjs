// Stands between run.mjs and the program that keeps the databases, and ends at once. See `openDatabases`.
import { start } from './processes.mjs';

start('dotnet', process.argv.slice(2), {
  detached: true,
  stdio: [3, 4, 'ignore'],
}).unref();
