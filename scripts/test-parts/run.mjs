// Runs tests/Integration.Tests in parts at the same time, each in a process and a database of its own.
import { randomBytes } from 'node:crypto';
import { once } from 'node:events';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { availableParallelism, constants, tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { createInterface } from 'node:readline';
import { USAGE, UsageError, readArguments } from './args.mjs';
import { openDatabases } from './databases.mjs';
import { readFreeMemory, takeTurn } from './lock.mjs';
import { output, start } from './processes.mjs';
import { countListed, problemsOf, readTrx } from './results.mjs';
import { runSettings, split } from './split.mjs';

const ROOT = resolve(import.meta.dirname, '../..');
const PROJECT = join(ROOT, 'tests', 'Integration.Tests');
const TIMES = join(import.meta.dirname, 'times.json');
const GB = 1024 ** 3;

const options = readOptions();
const run = randomBytes(4).toString('hex');
const temp = join(tmpdir(), `masara-test-parts-${run}`);

let databases;
let ending;

function readOptions() {
  try {
    return readArguments(process.argv.slice(2));
  } catch (error) {
    if (!(error instanceof UsageError)) throw error;
    console.error(`${error.message}\n\n${USAGE}`);
    process.exit(2);
  }
}

const say = (text) => console.log(text);
const complain = (text) => console.error(text);
const inMinutes = (milliseconds) => (milliseconds / 60_000).toFixed(1);

/** Each part takes about 1 GB with its share of the database, and more than one core for most of the time. */
function partsThatFit() {
  const byMemory = Math.floor((readFreeMemory() - GB) / GB);
  const byCores = Math.floor(availableParallelism() / 2);
  return Math.max(1, Math.min(4, byMemory, byCores));
}

async function build() {
  if (options.build) {
    say('Building the tests.');
    await output(
      'dotnet',
      ['build', PROJECT, '--configuration', options.configuration, '-nodeReuse:false'],
      { cwd: ROOT },
    );
  }
  const path = await output(
    'dotnet',
    [
      'msbuild',
      PROJECT,
      '-getProperty:TargetPath',
      `-property:Configuration=${options.configuration}`,
    ],
    { cwd: ROOT },
  );
  const program = path.trim();
  if (!existsSync(program)) throw new Error(`${program} is not there. Run it without --no-build.`);
  return program;
}

/** All tests of the project, and not only those of a part: what the parts ran is compared with it. */
async function listTests(program) {
  const file = join(temp, 'methods.txt');
  await output(
    'dotnet',
    ['vstest', program, '--ListFullyQualifiedTests', `--ListTestsTargetPath:${file}`],
    { cwd: ROOT },
  );
  const methods = readFileSync(file, 'utf8')
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter(Boolean);
  const count = countListed(
    await output('dotnet', ['test', program, '--list-tests'], { cwd: ROOT }),
  );
  return { methods: [...new Set(methods)].sort(), count };
}

async function runPart({ part, parts, classes, connection, program, listed }) {
  const folder = join(temp, `part-${part}`);
  const own = join(folder, 'tmp');
  mkdirSync(own, { recursive: true });
  const settings = join(folder, 'part.runsettings');
  writeFileSync(settings, runSettings(classes));

  const startedAt = Date.now();
  const child = start(
    'dotnet',
    [
      ...['test', program, '--settings', settings, '--results-directory', folder],
      ...['--logger', 'console;verbosity=minimal', '--logger', 'trx;LogFileName=results.trx'],
    ],
    {
      cwd: ROOT,
      stdio: ['ignore', 'pipe', 'pipe'],
      env: {
        ...process.env,
        MASARA_TEST_CONNECTION: connection,
        // Without this, it warns that it uses the temp folder of the user.
        VSTEST_ARTIFACTS_DIRECTORY: folder,
        TEMP: own,
        TMP: own,
        TMPDIR: own,
      },
    },
  );
  databases.watch(child);
  for (const [stream, print] of [
    [child.stdout, say],
    [child.stderr, complain],
  ]) {
    createInterface({ input: stream }).on('line', (line) => {
      // The file with the results goes with the folder of the run.
      if (!ending && line && !line.startsWith('Results File:')) print(`[part ${part}] ${line}`);
    });
  }
  const [code] = await once(child, 'close');
  if (ending) return undefined;

  const trx = join(folder, 'results.trx');
  const { seconds, ...ran } = readTrx(existsSync(trx) ? readFileSync(trx, 'utf8') : '');
  const minutes = inMinutes(Date.now() - startedAt);
  const passed = code === 0 && ran.passed > 0;
  say(
    `Part ${part} of ${parts} ${passed ? 'passed' : 'FAILED'} after ${minutes} minutes: ` +
      `${ran.passed} passed, ${ran.failed} failed, ${ran.skipped} skipped.`,
  );
  return { report: { part, parts, listed, exitCode: code ?? 1, minutes, ...ran }, seconds };
}

function writeTimes(results) {
  const seconds = Object.assign({}, ...results.map((result) => result.seconds));
  const sorted = Object.keys(seconds)
    .sort()
    .map((name) => [name, Number(seconds[name].toFixed(1))]);
  writeFileSync(TIMES, `${JSON.stringify(Object.fromEntries(sorted), null, 2)}\n`);
  say(`Wrote the times of ${sorted.length} classes to ${TIMES}.`);
}

async function runAll() {
  await takeTurn({ say });
  // Only now, because another run that has just ended has given back its memory.
  const parts = options.parts ?? partsThatFit();
  const program = await build();
  mkdirSync(temp, { recursive: true, mode: 0o700 });
  databases = openDatabases({
    program,
    count: options.only ? 1 : parts,
    name: `masara_test_${run}`,
    folder: temp,
    lost: (error) => {
      if (ending) return;
      complain(error.message);
      end(1);
    },
  });
  const listed = await listTests(program);
  const spread = split(listed.methods, JSON.parse(readFileSync(TIMES, 'utf8')), parts);
  if (spread.some(({ classes }) => !classes.length)) {
    throw new Error(`The project has not enough test classes for ${parts} parts.`);
  }
  say(`${listed.count} tests in ${parts} parts, by the times in times.json:`);
  for (const [index, { classes, seconds }] of spread.entries()) {
    say(
      `  part ${index + 1}: ${classes.length} classes, about ${inMinutes(seconds * 1000)} minutes`,
    );
  }

  const connections = await databases.opened;
  const chosen = spread
    .map(({ classes }, index) => ({ part: index + 1, classes }))
    .filter(({ part }) => !options.only || part === options.only);
  const results = await Promise.all(
    chosen.map(({ part, classes }, index) =>
      runPart({ part, parts, classes, connection: connections[index], program, listed }),
    ),
  );
  if (ending) return 1;

  const reports = results.map(({ report }) => report);
  if (options.report) {
    mkdirSync(options.report, { recursive: true });
    for (const report of reports) {
      writeFileSync(join(options.report, `part-${report.part}.json`), JSON.stringify(report));
    }
  }
  if (options.only) return reports[0].exitCode || (Object.keys(reports[0].tests).length ? 0 : 1);

  const problems = problemsOf(reports, parts);
  problems.forEach(complain);
  if (problems.length) return 1;
  say(`All ${listed.count} tests ran, each in one part.`);
  if (options.record) writeTimes(results);
  return 0;
}

/** Removes what the run made and ends it. The first call decides the exit code. */
function end(code) {
  return (ending ??= (async () => {
    const problems = (await databases?.close()) ?? [];
    problems.forEach(complain);
    for (const stream of [process.stdout, process.stderr]) {
      await new Promise((resolve) => stream.write('', resolve));
    }
    process.exit(code);
  })());
}

// A closed terminal must not end the runner before it has removed everything.
for (const stream of [process.stdout, process.stderr]) stream.on('error', () => {});

for (const signal of ['SIGINT', 'SIGTERM', 'SIGHUP', 'SIGBREAK']) {
  process.on(signal, () => {
    if (ending) return complain('Still removing what the run made.');
    say('Stopping. Removing what the run made.');
    end(128 + constants.signals[signal]);
  });
}

const startedAt = Date.now();
try {
  const code = await runAll();
  if (!ending) say(`The run took ${inMinutes(Date.now() - startedAt)} minutes.`);
  await end(code);
} catch (error) {
  if (!ending) complain(error.message);
  await end(1);
}
