// What `dotnet test` lists and what it ran, and whether the parts together ran all of it.
import { classOf } from './split.mjs';

/** The number of tests in the output of `dotnet test --list-tests`: one on each indented line. */
export const countListed = (output) =>
  output.split(/\r?\n/).filter((line) => /^ {4}\S/.test(line)).length;

/**
 * Reads a .trx file. `tests` holds, for each method, how many of its tests have a result, which may be that it was skipped.
 * A theory whose cases cannot be listed is one test with several results there, as in the list. `skipped` holds the method
 * of each skipped result. `seconds` holds the time of each class, with the preparation of its tests, which `duration` in the
 * file leaves out.
 */
export function readTrx(trx) {
  const methods = new Map();
  for (const [, definition] of trx.matchAll(/<UnitTest ([\s\S]*?)<\/UnitTest>/g)) {
    // The id of the test comes before the one of its execution.
    const id = attribute(definition, 'id');
    const [method] = /<TestMethod [^>]*>/.exec(definition);
    methods.set(id, `${attribute(method, 'className')}.${attribute(method, 'name')}`);
  }

  const read = { tests: {}, seconds: {}, passed: 0, failed: 0, skipped: [] };
  const seen = new Set();
  for (const [result] of trx.matchAll(/<UnitTestResult [^>]*>/g)) {
    const id = attribute(result, 'testId');
    const method = methods.get(id);
    if (!seen.has(id)) read.tests[method] = (read.tests[method] ?? 0) + 1;
    seen.add(id);

    const outcome = attribute(result, 'outcome');
    if (outcome === 'Passed') read.passed++;
    else if (outcome === 'NotExecuted') read.skipped.push(method);
    else read.failed++;

    const name = classOf(method);
    const took =
      Date.parse(attribute(result, 'endTime')) - Date.parse(attribute(result, 'startTime'));
    read.seconds[name] = (read.seconds[name] ?? 0) + took / 1000;
  }
  return read;
}

const attribute = (element, name) =>
  new RegExp(`(?:^|\\s)${name}="([^"]*)"`)
    .exec(element)?.[1]
    .replaceAll('&lt;', '<')
    .replaceAll('&gt;', '>')
    .replaceAll('&quot;', '"')
    .replaceAll('&amp;', '&');

/** What is wrong with one part by itself; nothing when it passed. Only this decides whether a part passed. */
export function problemsOfPart({ part, exitCode, tests, skipped }) {
  const problems = [];
  if (exitCode !== 0) problems.push(`Part ${part} failed.`);
  if (!Object.keys(tests).length) problems.push(`Part ${part} ran no tests.`);
  for (const method of new Set(skipped)) problems.push(`Skipped in part ${part}: ${method}`);
  return problems;
}

/**
 * What is wrong with the parts of one run; nothing when each test of the project ran in exactly one part, and passed. A
 * report is `{ part, parts, listed: { methods, count }, exitCode, tests, skipped }`.
 */
export function problemsOf(reports, parts) {
  const problems = [];
  for (let part = 1; part <= parts; part++) {
    const found = reports.filter((report) => report.part === part);
    if (found.length !== 1)
      problems.push(`Part ${part} of ${parts} has ${found.length} reports and not 1.`);
  }
  const partsOf = new Map();
  let ran = 0;
  for (const report of reports) {
    const { part, tests } = report;
    if (report.parts !== parts)
      problems.push(`Part ${part} is one of ${report.parts} parts and not of ${parts}.`);
    problems.push(...problemsOfPart(report));
    if (JSON.stringify(report.listed) !== JSON.stringify(reports[0].listed)) {
      problems.push(`Part ${part} found other tests in the project than part ${reports[0].part}.`);
    }
    for (const [method, count] of Object.entries(tests)) {
      partsOf.set(method, [...(partsOf.get(method) ?? []), part]);
      ran += count;
    }
  }

  const listed = reports[0]?.listed ?? { methods: [], count: 0 };
  if (!listed.count) problems.push('No test was found in the project.');
  const known = new Set(listed.methods);
  for (const method of listed.methods) {
    if (!partsOf.has(method)) problems.push(`Not run in any part: ${method}`);
  }
  for (const [method, where] of partsOf) {
    if (where.length > 1) problems.push(`Run in parts ${where.join(' and ')}: ${method}`);
    if (!known.has(method)) problems.push(`Run, but not in the list of the project: ${method}`);
  }
  if (ran !== listed.count) {
    problems.push(`The parts together ran ${ran} tests, and the project has ${listed.count}.`);
  }
  return problems;
}
