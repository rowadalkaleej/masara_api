import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { countListed, problemsOf, problemsOfPart, readTrx } from './results.mjs';

test('the list has one test on each indented line', () => {
  const output = [
    'VSTest version 18.12.0 (x64)',
    '',
    'The following Tests are available:',
    '    T.Home.HomeTests.Opens',
    '    T.Home.HomeTests.Adds(a: "x (y)", b: 2)',
    '    a name of its own',
    '',
  ];
  assert.equal(countListed(output.join('\r\n')), 3);
});

const definition = (id, className, name) => `
    <UnitTest name="T.Any(o: &quot;&lt;a&gt;&quot;)" storage="tests.dll" id="${id}">
      <Execution id="e-${id}" />
      <TestMethod codeBase="Tests.dll" className="${className}" name="${name}" />
    </UnitTest>`;
const result = (id, outcome, from, to) => `
    <UnitTestResult executionId="e" testId="${id}" testName="any id=&quot;9&quot;" duration="00:00:00.0010000" startTime="2026-12-26T10:00:${from}+00:00" endTime="2026-12-26T10:00:${to}+00:00" outcome="${outcome}">
    </UnitTestResult>`;
const TRX = `<TestRun><Results>
  ${result('1', 'Passed', '00.0000000', '02.5000000')}
  ${result('2', 'Passed', '03.0000000', '03.5000000')}
  ${result('3', 'Passed', '04.0000000', '04.0000000')}
  ${result('3', 'Failed', '04.0000000', '04.0000000')}
  ${result('4', 'NotExecuted', '04.0000000', '04.0000000')}
</Results><TestDefinitions>
  ${definition('1', 'T.Home', 'Adds')}
  ${definition('2', 'T.Home', 'Adds')}
  ${definition('3', 'T.Home+Late', 'Lists')}
  ${definition('4', 'T.Home+Late', 'Waits')}
</TestDefinitions></TestRun>`;

test('the results are counted by test: a theory whose cases are not listed one by one is one test', () => {
  const { tests, passed, failed, skipped } = readTrx(TRX);
  assert.deepEqual(tests, { 'T.Home.Adds': 2, 'T.Home+Late.Lists': 1, 'T.Home+Late.Waits': 1 });
  assert.deepEqual([passed, failed, skipped], [3, 1, ['T.Home+Late.Waits']]);
});

test('the time of a class is from the start to the end of its tests, with their preparation', () => {
  assert.deepEqual(readTrx(TRX).seconds, { 'T.Home': 3, 'T.Home+Late': 0 });
});

test('a part that wrote no results ran no tests', () => {
  assert.deepEqual(readTrx('').tests, {});
});

const listed = { methods: ['T.A.One', 'T.A.Two', 'T.B.One'], count: 4 };
const report = (part, tests, more) => ({
  ...{ part, parts: 2, listed, exitCode: 0, tests, skipped: [] },
  ...more,
});
const first = report(1, { 'T.A.One': 2, 'T.A.Two': 1 });
const second = report(2, { 'T.B.One': 1 });

test('nothing is wrong when each test ran in one part', () => {
  assert.deepEqual(problemsOf([first, second], 2), []);
});

/** Each is wrong in one way, which the message names. */
const WRONG = {
  'a part failed': [[first, { ...second, exitCode: 1 }], /Part 2 failed/],
  'a part ran no tests': [[first, { ...second, tests: {} }], /Part 2 ran no tests/],
  'a test was skipped': [
    [first, { ...second, skipped: ['T.B.One'] }],
    /^Skipped in part 2: T\.B\.One$/,
  ],
  'one case of a theory was skipped': [
    [{ ...first, skipped: ['T.A.One'] }, second],
    /^Skipped in part 1: T\.A\.One$/,
  ],
  'a part has no report': [[first], /Part 2 of 2 has 0 reports/],
  'a part has two reports': [[first, second, second], /Part 2 of 2 has 2 reports/],
  'a test ran in no part': [
    [report(1, { 'T.A.One': 2 }), second],
    /Not run in any part: T\.A\.Two/,
  ],
  'a test ran in two parts': [
    [first, report(2, { 'T.B.One': 1, 'T.A.Two': 1 })],
    /Run in parts 1 and 2: T\.A\.Two/,
  ],
  'a case of a theory did not run': [
    [report(1, { 'T.A.One': 1, 'T.A.Two': 1 }), second],
    /together ran 3 tests, and the project has 4/,
  ],
  'a test ran that is not in the list': [
    [first, report(2, { 'T.B.One': 1, 'T.New.One': 1 })],
    /not in the list of the project: T\.New\.One/,
  ],
  'the parts found different tests': [
    [first, { ...second, listed: { ...listed, count: 5 } }],
    /Part 2 found other tests/,
  ],
  'the parts are not of the same split': [[first, { ...second, parts: 3 }], /one of 3 parts/],
  'the project has no tests': [
    [first, second].map((each) => ({ ...each, listed: { methods: [], count: 0 }, tests: {} })),
    /No test was found/,
  ],
};
for (const [what, [reports, message]] of Object.entries(WRONG)) {
  test(`it is wrong when ${what}`, () => {
    assert.match(problemsOf(reports, 2).join('\n'), message);
  });
}

test('a part passed when all of its tests did, whatever the other parts say', () => {
  assert.deepEqual(problemsOfPart(second), []);
  assert.deepEqual(problemsOfPart({ ...second, exitCode: 1 }), ['Part 2 failed.']);
  assert.deepEqual(problemsOfPart({ ...second, tests: {} }), ['Part 2 ran no tests.']);
});

test('a skipped test is named once, however many of its cases were skipped', () => {
  assert.deepEqual(problemsOfPart({ ...first, skipped: ['T.A.One', 'T.A.One', 'T.A.Two'] }), [
    'Skipped in part 1: T.A.One',
    'Skipped in part 1: T.A.Two',
  ]);
});

function check(reports) {
  const folder = mkdtempSync(join(tmpdir(), 'masara-check-test-'));
  try {
    for (const [index, each] of reports.entries()) {
      writeFileSync(join(folder, `${index}.json`), JSON.stringify(each));
    }
    return spawnSync(process.execPath, [join(import.meta.dirname, 'check.mjs'), folder], {
      encoding: 'utf8',
    });
  } finally {
    rmSync(folder, { recursive: true });
  }
}

test('the last job of CI passes only with all parts', () => {
  const all = check([second, first]);
  assert.equal(all.status, 0, all.stderr);
  assert.match(all.stdout, /All 4 tests ran, each in one part/);
  const skipped = check([first, { ...second, skipped: ['T.B.One'] }]);
  assert.equal(skipped.status, 1);
  assert.match(skipped.stderr, /Skipped in part 2: T\.B\.One/);
  assert.doesNotMatch(skipped.stdout, /All 4 tests ran/);
  assert.equal(check([first]).status, 1);
  assert.equal(check([]).status, 1);
});
